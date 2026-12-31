using System.Collections.Concurrent;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System.Net.Mail;
using ValorantTournament.Application.DTOs.ProfileDTOs;
using ValorantTournament.Application.Validation;
using ValorantTournament.Application.Interfaces.AuthenticationInterfaces;
using ValorantTournament.Application.Interfaces.EmailVerficaionInterfaces;
using ValorantTournament.Domain.Entites;
using ValorantTournament.Infrastructure.Persistence;
using ValorantTournament.Infrastructure.Services.EmailVerficationServices;

namespace ValorantTournament.Infrastructure.Services.AuthenticationServices
{
    public class ProfileService : IProfileService
    {
        private readonly UserManager<AppUser> _userManager;
        private readonly AppDbContext _context;
        private readonly IOTPService _otpService;
        private readonly IEmailService _emailService;
        private readonly ILogger<ProfileService> _logger;

        // Email-change codes across ALL target addresses for one account:
        // the OTP budget is per address, so rotating addresses otherwise
        // resets it and one account can mail-bomb strangers / drain the
        // provider quota that password resets depend on.
        private static readonly ConcurrentDictionary<string, List<DateTimeOffset>> EmailChangeSends = new();
        private const int MaxEmailChangeSendsPerHour = 5;

        // Wrong current-password guesses from a stolen session get the same
        // progressive delay login uses, shared across both endpoints that
        // check it, instead of the bare 30/minute rate limit. The state
        // mirrors AuthService's login attempts: a per-account gate plus a
        // cooldown, because a delay served after the check alone does not
        // slow parallel guesses down at all — sixty of them fired at once
        // all checked immediately and merely answered late together. The
        // cooldown is waited out holding nothing (no gate, and in
        // ChangePasswordAsync no transaction either: the delay used to run
        // inside an open SQL transaction, so thirty wrong guesses pinned
        // thirty pooled connections for up to eight seconds).
        private sealed class CurrentPasswordAttemptState
        {
            public readonly SemaphoreSlim Gate = new(1, 1);
            public int Failures;
            public DateTime CooldownUntilUtc;
            public DateTime LastFailureUtc;
        }

        private static readonly ConcurrentDictionary<string, CurrentPasswordAttemptState>
            CurrentPasswordAttempts = new();

        private static TimeSpan WrongCurrentPasswordDelay(int failures) =>
            TimeSpan.FromSeconds(Math.Min(8, 1 << Math.Min(failures - 1, 3)));

        // Entries are dropped on success; this sweeps what guessing leaves
        // behind once there are enough to be worth a pass. An entry whose
        // cooldown has passed, whose gate is free and which has been idle
        // an hour carries nothing worth keeping; if that is not enough to
        // get under the cap, expired-cooldown entries go regardless of
        // idleness (their failure count resetting under that much pressure
        // is the same trade login pruning makes).
        private static void PruneCurrentPasswordAttempts()
        {
            if (CurrentPasswordAttempts.Count < 10_000) return;

            var now = DateTime.UtcNow;
            foreach (var (key, state) in CurrentPasswordAttempts)
            {
                if (state.CooldownUntilUtc <= now
                    && state.Gate.CurrentCount == 1
                    && state.LastFailureUtc <= now.AddHours(-1))
                    CurrentPasswordAttempts.TryRemove(key, out _);
            }
            if (CurrentPasswordAttempts.Count < 10_000) return;
            foreach (var (key, state) in CurrentPasswordAttempts)
            {
                if (state.CooldownUntilUtc <= now && state.Gate.CurrentCount == 1)
                    CurrentPasswordAttempts.TryRemove(key, out _);
            }
        }

        // Verifies the current password under the per-account gate and, on
        // success, runs `verified` still holding it, so the change that
        // follows cannot race another guess or another change. A wrong
        // password sets the cooldown, releases the gate, and only then
        // serves the progressive delay — holding no gate, no transaction
        // and no connection. Callers whose follow-up work is slow (sending
        // the email-change code) return from `verified` immediately and do
        // that work after this returns, outside the gate.
        private async Task<ProfileResponseDTO> WithVerifiedCurrentPasswordAsync(
            string userId,
            string currentPassword,
            CancellationToken cancellationToken,
            Func<AppUser, Task<ProfileResponseDTO>> verified)
        {
            var attempt = CurrentPasswordAttempts.GetOrAdd(
                userId, _ => new CurrentPasswordAttemptState());
            PruneCurrentPasswordAttempts();

            while (true)
            {
                var cooldown = attempt.CooldownUntilUtc - DateTime.UtcNow;
                if (cooldown > TimeSpan.Zero)
                    await Task.Delay(cooldown, cancellationToken);

                await attempt.Gate.WaitAsync(cancellationToken);
                var gateHeld = true;
                try
                {
                    // A parallel guess may have failed while this one waited
                    // for the gate and pushed the cooldown out; wait that
                    // out too, or guesses burst through together.
                    if (attempt.CooldownUntilUtc > DateTime.UtcNow)
                        continue;

                    // Loaded inside the gate: a copy fetched before a
                    // cooldown wait could carry a password hash another
                    // request has since replaced.
                    var user = await _userManager.FindByIdAsync(userId);
                    if (user is null)
                        return Fail("Account not found.");

                    if (!await _userManager.CheckPasswordAsync(user, currentPassword))
                    {
                        attempt.Failures++;
                        attempt.LastFailureUtc = DateTime.UtcNow;
                        var delay = WrongCurrentPasswordDelay(attempt.Failures);
                        attempt.CooldownUntilUtc = DateTime.UtcNow + delay;

                        // Release before delaying: the slow answer is for
                        // this caller only, nobody else waits behind it —
                        // but the cooldown above makes the next guess wait
                        // before it is even checked.
                        attempt.Gate.Release();
                        gateHeld = false;
                        await Task.Delay(delay, cancellationToken);
                        return Fail("Current password is incorrect.");
                    }

                    attempt.Failures = 0;
                    attempt.CooldownUntilUtc = DateTime.MinValue;
                    // Remove only after the verified work finishes, still
                    // holding the gate: removing first would let a parallel
                    // request create a fresh state and run alongside the
                    // successful change, breaking one-at-a-time per account
                    // at exactly the success moment.
                    var response = await verified(user);
                    CurrentPasswordAttempts.TryRemove(userId, out _);
                    return response;
                }
                finally
                {
                    // The wrong-password path releases early, before its
                    // delay, and by the time it returns another attempt may
                    // hold the gate — releasing on CurrentCount alone would
                    // release theirs.
                    if (gateHeld)
                        attempt.Gate.Release();
                }
            }
        }

        private static bool TryReserveEmailChangeSend(string userId, out DateTimeOffset stamp)
        {
            var now = DateTimeOffset.UtcNow;
            stamp = now;
            var sends = EmailChangeSends.GetOrAdd(userId, _ => new List<DateTimeOffset>());
            lock (sends)
            {
                sends.RemoveAll(t => t <= now.AddHours(-1));
                if (sends.Count >= MaxEmailChangeSendsPerHour)
                    return false;
                sends.Add(now);
                return true;
            }
        }

        // A reserved send that never went out (provider failure) must not
        // count against the hour, or a Brevo outage locks the player out
        // of email changes long after it recovers.
        private static void RefundEmailChangeSend(string userId, DateTimeOffset stamp)
        {
            if (!EmailChangeSends.TryGetValue(userId, out var sends)) return;
            lock (sends)
            {
                sends.Remove(stamp);
            }
        }

        public ProfileService(
            UserManager<AppUser> userManager,
            AppDbContext context,
            IOTPService otpService,
            IEmailService emailService,
            ILogger<ProfileService> logger)
        {
            _userManager = userManager;
            _context = context;
            _otpService = otpService;
            _emailService = emailService;
            _logger = logger;
        }

        public async Task<ProfileDTO?> GetAsync(string userId)
        {
            var user = await _userManager.FindByIdAsync(userId);
            if (user is null) return null;

            return new ProfileDTO
            {
                Id = user.Id,
                UserName = user.UserName ?? string.Empty,
                Email = user.Email ?? string.Empty,
                DiscordId = user.DiscordId,
                RiotId = user.RiotId,
                CreatedAt = user.CreatedAt,
                RecentChanges = await RecentChangesAsync(user.Id, 50)
            };
        }

        public async Task<ProfileResponseDTO> UpdateAsync(string userId, UpdateProfileDTO updateDTO)
        {
            // Same per-account session gate refresh takes: without it a
            // profile save racing a refresh collided on ConcurrencyStamp
            // and one of the two failed for no reason the player caused.
            var sessionGate = AuthService.SessionGateFor(userId);
            await sessionGate.WaitAsync();
            try
            {
            var user = await _userManager.FindByIdAsync(userId);
            if (user is null)
                return Fail("Account not found.");

            var userName = updateDTO.UserName.Trim();
            var discordId = updateDTO.DiscordId.Trim();
            var riotId = AuthService.NormalizeRiotId(updateDTO.RiotId) ?? updateDTO.RiotId.Trim();

            if (userName.Length == 0 || discordId.Length == 0 || riotId.Length == 0)
                return Fail("Username, Discord ID and Riot ID are all required.");

            // The same checks registration runs, against everybody else: keeping
            // your own current value is not a clash with yourself.
            var normalizedName = _userManager.NormalizeName(userName);
            if (await _userManager.Users.AnyAsync(u => u.Id != user.Id && u.NormalizedUserName == normalizedName))
                return Fail("This username is already registered!");

            if (await _userManager.Users.AnyAsync(u => u.Id != user.Id && u.DiscordId == discordId))
                return Fail("This Discord ID is already registered!");

            if (!AuthService.IsValidRiotId(riotId))
                return Fail("Invalid Riot ID format! It should be in the format 'Username#1234'.");

            if (await _userManager.Users.AnyAsync(u => u.Id != user.Id && u.RiotId == riotId))
                return Fail("This Riot ID is already registered!");

            var changes = new List<UserProfileChangeLog>();
            void Track(string field, string? oldValue, string newValue)
            {
                if (!string.Equals(oldValue, newValue, StringComparison.Ordinal))
                    changes.Add(new UserProfileChangeLog
                    {
                        UserId = user.Id,
                        Field = field,
                        OldValue = oldValue,
                        NewValue = newValue,
                        CreatedAt = DateTime.UtcNow
                    });
            }

            Track("UserName", user.UserName, userName);
            Track("DiscordId", user.DiscordId, discordId);
            Track("RiotId", user.RiotId, riotId);

            if (changes.Count == 0)
                return new ProfileResponseDTO
                {
                    IsSuccess = true,
                    Message = "No changes to save.",
                    Profile = await GetAsync(user.Id)
                };

            // One transaction for the change and its log rows: a profile edit that
            // lands without its trail, or a trail for an edit that rolled back,
            // would both defeat the point of keeping the log.
            await using var transaction = await _context.Database.BeginTransactionAsync();

            try
            {
                if (!string.Equals(user.UserName, userName, StringComparison.Ordinal))
                {
                    // SetUserNameAsync keeps NormalizedUserName in step and
                    // runs the same username validation registration gets.
                    // It saves through Identity, so it belongs inside the
                    // same DbUpdateException catch as the save below: a
                    // username taken between check and save used to escape
                    // as a 500 instead of the duplicate answer.
                    var nameResult = await _userManager.SetUserNameAsync(user, userName);
                    if (!nameResult.Succeeded)
                    {
                        await transaction.RollbackAsync();
                        return Fail(IdentityErrors(nameResult));
                    }
                }

                user.DiscordId = discordId;
                user.RiotId = riotId;
                _context.UserProfileChangeLogs.AddRange(changes);
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                // Someone took the username/Discord/Riot id between check and save.
                await transaction.RollbackAsync();
                _context.ChangeTracker.Clear();
                if (await _userManager.Users.AnyAsync(u => u.Id != userId && u.NormalizedUserName == normalizedName))
                    return Fail("This username is already registered!");
                if (await _userManager.Users.AnyAsync(u => u.Id != userId && u.DiscordId == discordId))
                    return Fail("This Discord ID is already registered!");
                if (await _userManager.Users.AnyAsync(u => u.Id != userId && u.RiotId == riotId))
                    return Fail("This Riot ID is already registered!");
                throw;
            }
            await transaction.CommitAsync();

            return new ProfileResponseDTO
            {
                IsSuccess = true,
                Message = "Profile updated.",
                Profile = await GetAsync(user.Id)
            };
            }
            finally
            {
                sessionGate.Release();
            }
        }

        public async Task<ProfileResponseDTO> ChangePasswordAsync(
            string userId, ChangeProfilePasswordDTO changeDTO, string? currentRefreshToken,
            CancellationToken cancellationToken = default)
        {
            if (changeDTO.NewPassword == changeDTO.CurrentPassword)
                return Fail("The new password is the same as the current one.");

            // The current password is verified first, under the gate and
            // outside any transaction, so a wrong guess never opens one.
            // Only the verified path below opens the transaction, for the
            // change and the session surgery that must land with it.
            // Identity re-checks the current password inside
            // ChangePasswordAsync; that second PBKDF2 on the success path
            // is the price of keeping its validation and stamp rotation.
            return await WithVerifiedCurrentPasswordAsync(
                userId, changeDTO.CurrentPassword, cancellationToken, async user =>
            {
            // Session gate inside the current-password gate (always this
            // order): a refresh from another tab racing the change used
            // to rotate the stamp mid-write and fail the save.
            var sessionGate = AuthService.SessionGateFor(user.Id);
            await sessionGate.WaitAsync(cancellationToken);
            try
            {
                _context.ChangeTracker.Clear();
                var reloaded = await _userManager.FindByIdAsync(user.Id);
                if (reloaded is null) return Fail("Account not found.");
                user = reloaded;
                await using var transaction = await _context.Database.BeginTransactionAsync();

                var result = await _userManager.ChangePasswordAsync(
                    user, changeDTO.CurrentPassword, changeDTO.NewPassword);
                if (!result.Succeeded)
                {
                    // The pre-check passed, so this is a new-password policy
                    // failure (or the password changed outside the gate, via
                    // reset, in between) — not a guessing path, so no delay.
                    await transaction.RollbackAsync();
                    var wrongCurrent = result.Errors.Any(e => e.Code == "PasswordMismatch");
                    return Fail(wrongCurrent
                        ? "Current password is incorrect."
                        : IdentityErrors(result));
                }

                user.Password = changeDTO.NewPassword;

                // Every other session goes: changing the password is what a player does
                // when they think somebody else is in the account, and a stolen refresh
                // cookie would otherwise keep minting access tokens for seven days. The
                // session making this request keeps working, recognised by its cookie.
                var currentHash = string.IsNullOrEmpty(currentRefreshToken)
                    ? null
                    : AuthService.HashToken(currentRefreshToken);

                // Removed, not revoked. A revoked-but-unexpired token that comes back is
                // what the refresh endpoint reads as a stolen cookie, and it answers by
                // revoking every session the account has - this one included. So a laptop
                // signed out by a password change would take this session down with it the
                // next time it tried to refresh. A deleted row is unknown to that check.
                // Tokens are not auto-included; without this load the RemoveAll
                // below would silently remove nothing. (Include query, not
                // Collection().LoadAsync(), which EF refuses for owned types
                // with auto-include off; fixup fills this tracked instance.)
                await _context.Users
                    .Include(u => u.RefreshTokens)
                    .SingleAsync(u => u.Id == user.Id);
                user.RefreshTokens?.RemoveAll(t => currentHash is null || t.Token != currentHash);

                // The event is logged, never the values.
                _context.UserProfileChangeLogs.Add(new UserProfileChangeLog
                {
                    UserId = user.Id,
                    Field = "Password",
                    OldValue = null,
                    NewValue = null,
                    CreatedAt = DateTime.UtcNow
                });
                await _context.SaveChangesAsync();
                await transaction.CommitAsync();

                // The stamp just rotated: drop the cached copy so other
                // sessions' access tokens fail REST validation now, not
                // up to a cache TTL from now. This session's next call
                // 401s once, refreshes off its surviving cookie, and
                // retries with a token carrying the new stamp.
                SecurityStampCache.InvalidateUser(user.Id);

                return new ProfileResponseDTO
                {
                    IsSuccess = true,
                    Message = "Password changed. Other sessions have been signed out."
                };
            }
            finally
            {
                sessionGate.Release();
            }
            });
        }

        public async Task<ProfileResponseDTO> RequestEmailChangeAsync(
            string userId, RequestEmailChangeDTO requestDTO,
            CancellationToken cancellationToken = default)
        {
            // An open session on a shared machine is not proof of ownership:
            // whoever holds it could move the account to their own inbox and
            // reset the password into it. The current password is. Verified
            // under the same gate/cooldown as a password change; the code
            // send below runs after the gate is released, so a slow mail
            // provider never blocks the account's other attempts.
            AppUser? verifiedUser = null;
            var verification = await WithVerifiedCurrentPasswordAsync(
                userId, requestDTO.CurrentPassword, cancellationToken, user =>
                {
                    verifiedUser = user;
                    return Task.FromResult(new ProfileResponseDTO { IsSuccess = true });
                });
            if (!verification.IsSuccess)
                return verification;
            var user = verifiedUser!;

            var newEmail = requestDTO.NewEmail.Trim();
            var problem = await NewEmailProblemAsync(user, newEmail);
            if (problem is not null)
                return Fail(problem);

            // Cooldown first, hourly budget second: reserving first meant
            // every impatient re-click inside the 60-second cooldown still
            // spent one of the five hourly sends, so five clicks in a
            // minute locked the player out for the hour with one code sent.
            if (!_otpService.TryGenerateAndStoreOtp(OtpKey(user.Id, newEmail), out var otp))
                return Fail("A code was sent recently. Wait a minute before asking for another.");

            if (!TryReserveEmailChangeSend(user.Id, out var sendStamp))
            {
                _otpService.ReleaseOtp(OtpKey(user.Id, newEmail));
                return Fail("Too many email-change codes requested. Try again later.");
            }

            try
            {
                var (subject, htmlBody) = EmailTemplates.EmailChangeOtp(otp);
                await _emailService.SendEmailAsync(newEmail, subject, htmlBody);
            }
            catch (Exception ex)
            {
                _otpService.ReleaseOtp(OtpKey(user.Id, newEmail));
                RefundEmailChangeSend(user.Id, sendStamp);
                _logger.LogError(ex, "Sending the email-change code for user {UserId} failed.", user.Id);
                return Fail("Could not send the code. Try again in a minute.");
            }

            return new ProfileResponseDTO
            {
                IsSuccess = true,
                Message = $"A confirmation code was sent to {newEmail}."
            };
        }

        public async Task<ProfileResponseDTO> ConfirmEmailChangeAsync(string userId, ConfirmEmailChangeDTO confirmDTO, string? currentRefreshToken)
        {
            // Under the per-account session gate, code included: a refresh
            // from another tab racing the confirm used to rotate the stamp
            // after the OTP was consumed and fail SetEmailAsync, burning
            // the one code sent to the new address.
            var sessionGate = AuthService.SessionGateFor(userId);
            await sessionGate.WaitAsync();
            ProfileResponseDTO? confirmed = null;
            string? noticeOldEmail = null;
            string? noticeNewEmail = null;
            string? noticeUserId = null;
            try
            {
            _context.ChangeTracker.Clear();
            var user = await _userManager.FindByIdAsync(userId);
            if (user is null)
                return Fail("Account not found.");

            var newEmail = confirmDTO.NewEmail.Trim();

            // Checked again before the code is spent: somebody may have registered
            // the address while the code was in flight, and that should not burn it.
            var problem = await NewEmailProblemAsync(user, newEmail);
            if (problem is not null)
                return Fail(problem);

            if (!_otpService.ValidateOtp(OtpKey(user.Id, newEmail), confirmDTO.OtpCode.Trim()))
                return Fail("Invalid or expired OTP.");

            var oldEmail = user.Email;

            await using var transaction = await _context.Database.BeginTransactionAsync();

            var result = await _userManager.SetEmailAsync(user, newEmail);
            if (!result.Succeeded)
                return Fail(IdentityErrors(result));

            // SetEmailAsync marks the address unconfirmed; the code sent to it is
            // exactly the confirmation, so it goes back to confirmed.
            user.EmailConfirmed = true;

            // Every other session goes, exactly as on a password change: the
            // address that can reset the password just changed hands, and a
            // session opened before that must not ride along. Removed, not
            // revoked, so a signed-out device refreshing later does not read
            // as a stolen cookie. This session survives by its cookie.
            var currentHash = string.IsNullOrEmpty(currentRefreshToken)
                ? null
                : AuthService.HashToken(currentRefreshToken);
            // Tokens are not auto-included; without this load the RemoveAll
            // below would silently remove nothing. (Include query, not
            // Collection().LoadAsync(), which EF refuses for owned types
            // with auto-include off; fixup fills this tracked instance.)
            await _context.Users
                .Include(u => u.RefreshTokens)
                .SingleAsync(u => u.Id == user.Id);
            user.RefreshTokens?.RemoveAll(t => currentHash is null || t.Token != currentHash);
            _context.UserProfileChangeLogs.Add(new UserProfileChangeLog
            {
                UserId = user.Id,
                Field = "Email",
                OldValue = oldEmail,
                NewValue = newEmail,
                CreatedAt = DateTime.UtcNow
            });
            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            // SetEmailAsync rotated the stamp; same invalidation as a
            // password change so other sessions die on REST at once.
            SecurityStampCache.InvalidateUser(user.Id);

            confirmed = new ProfileResponseDTO
            {
                IsSuccess = true,
                Message = "Email updated. Other sessions have been signed out.",
                Profile = await GetAsync(user.Id)
            };
            noticeOldEmail = oldEmail;
            noticeNewEmail = newEmail;
            noticeUserId = user.Id;
            }
            finally
            {
                sessionGate.Release();
            }

            // Tell the old address. If this change was not the owner's, that
            // inbox is the one place they will hear about it. Best effort: the
            // change is already committed and must not fail on the notice.
            // Awaited after the gate is released, still in-request (the email
            // service is request-scoped, so backgrounding it would race scope
            // disposal): holding the session gate through a slow Brevo call
            // blocked this account's own tab refreshes for up to the mail
            // timeout, right after the stamp invalidation made them refresh.
            if (!string.IsNullOrEmpty(noticeOldEmail))
            {
                try
                {
                    var (noticeSubject, noticeHtml) =
                        EmailTemplates.EmailChangedNotice(noticeNewEmail!);
                    await _emailService.SendEmailAsync(noticeOldEmail, noticeSubject, noticeHtml);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex,
                        "Sending the email-change notice for user {UserId} failed.", noticeUserId);
                }
            }
            return confirmed!;
        }

        public async Task<List<ProfileChangeDTO>?> GetChangesAsync(string userId, int take = 50)
        {
            var exists = await _userManager.Users.AnyAsync(u => u.Id == userId);
            if (!exists) return null;

            return await RecentChangesAsync(userId, Math.Clamp(take, 1, 200));
        }

        private async Task<List<ProfileChangeDTO>> RecentChangesAsync(string userId, int take) =>
            await _context.UserProfileChangeLogs
                .Where(c => c.UserId == userId)
                .OrderByDescending(c => c.CreatedAt)
                .ThenByDescending(c => c.Id)
                .Take(take)
                .Select(c => new ProfileChangeDTO
                {
                    Id = c.Id,
                    Field = c.Field,
                    OldValue = c.OldValue,
                    NewValue = c.NewValue,
                    CreatedAt = c.CreatedAt
                })
                .ToListAsync();

        private async Task<string?> NewEmailProblemAsync(AppUser user, string newEmail)
        {
            if (!MailAddress.TryCreate(newEmail, out var parsed) || parsed.Address != newEmail
                || !EmailDomainAttribute.HasDomainDot(newEmail))
                return "That email address does not look valid.";

            if (string.Equals(user.Email, newEmail, StringComparison.OrdinalIgnoreCase))
                return "That is already your email address.";

            var normalized = _userManager.NormalizeEmail(newEmail);
            if (await _userManager.Users.AnyAsync(u => u.Id != user.Id && u.NormalizedEmail == normalized))
                return "Email is already registered!";

            return null;
        }

        // The code is bound to this account and this address, not just to the
        // address: a code issued for one player's change cannot confirm another
        // player's, and it can never double as a password-reset code.
        private static string OtpKey(string userId, string newEmail) =>
            $"profile-email:{userId}:{newEmail.ToLowerInvariant()}";

        private static string IdentityErrors(IdentityResult result) =>
            string.Join(", ", result.Errors.Select(e => e.Description));

        private static ProfileResponseDTO Fail(string message) =>
            new() { IsSuccess = false, Message = message };
    }
}
