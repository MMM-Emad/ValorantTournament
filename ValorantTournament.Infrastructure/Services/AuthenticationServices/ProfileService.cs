using System.Collections.Concurrent;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System.Net.Mail;
using ValorantTournament.Application.DTOs.ProfileDTOs;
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
        // check it, instead of the bare 30/minute rate limit.
        private static readonly ConcurrentDictionary<string, int> CurrentPasswordFailures = new();

        private static async Task DelayAfterWrongCurrentPasswordAsync(string userId)
        {
            var failures = CurrentPasswordFailures.AddOrUpdate(userId, 1, (_, n) => n + 1);
            var seconds = Math.Min(8, 1 << Math.Min(failures - 1, 3));
            await Task.Delay(TimeSpan.FromSeconds(seconds));
        }

        private static void CurrentPasswordAccepted(string userId) =>
            CurrentPasswordFailures.TryRemove(userId, out _);

        private static bool TryReserveEmailChangeSend(string userId)
        {
            var now = DateTimeOffset.UtcNow;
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

            if (!string.Equals(user.UserName, userName, StringComparison.Ordinal))
            {
                // SetUserNameAsync keeps NormalizedUserName in step and runs the
                // same username validation registration gets.
                var nameResult = await _userManager.SetUserNameAsync(user, userName);
                if (!nameResult.Succeeded)
                    return Fail(IdentityErrors(nameResult));
            }

            user.DiscordId = discordId;
            user.RiotId = riotId;
            _context.UserProfileChangeLogs.AddRange(changes);
            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateException)
            {
                // Someone took the Discord/Riot id between check and save.
                await transaction.RollbackAsync();
                _context.ChangeTracker.Clear();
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

        public async Task<ProfileResponseDTO> ChangePasswordAsync(
            string userId, ChangeProfilePasswordDTO changeDTO, string? currentRefreshToken)
        {
            var user = await _userManager.FindByIdAsync(userId);
            if (user is null)
                return Fail("Account not found.");

            if (changeDTO.NewPassword == changeDTO.CurrentPassword)
                return Fail("The new password is the same as the current one.");

            await using var transaction = await _context.Database.BeginTransactionAsync();

            var result = await _userManager.ChangePasswordAsync(user, changeDTO.CurrentPassword, changeDTO.NewPassword);
            if (!result.Succeeded)
            {
                var wrongCurrent = result.Errors.Any(e => e.Code == "PasswordMismatch");
                if (wrongCurrent)
                    await DelayAfterWrongCurrentPasswordAsync(user.Id);
                return Fail(wrongCurrent ? "Current password is incorrect." : IdentityErrors(result));
            }
            CurrentPasswordAccepted(user.Id);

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

            return new ProfileResponseDTO
            {
                IsSuccess = true,
                Message = "Password changed. Other sessions have been signed out."
            };
        }

        public async Task<ProfileResponseDTO> RequestEmailChangeAsync(string userId, RequestEmailChangeDTO requestDTO)
        {
            var user = await _userManager.FindByIdAsync(userId);
            if (user is null)
                return Fail("Account not found.");

            // An open session on a shared machine is not proof of ownership:
            // whoever holds it could move the account to their own inbox and
            // reset the password into it. The current password is.
            if (!await _userManager.CheckPasswordAsync(user, requestDTO.CurrentPassword))
            {
                await DelayAfterWrongCurrentPasswordAsync(user.Id);
                return Fail("Current password is incorrect.");
            }
            CurrentPasswordAccepted(user.Id);

            var newEmail = requestDTO.NewEmail.Trim();
            var problem = await NewEmailProblemAsync(user, newEmail);
            if (problem is not null)
                return Fail(problem);

            if (!TryReserveEmailChangeSend(user.Id))
                return Fail("Too many email-change codes requested. Try again later.");

            if (!_otpService.TryGenerateAndStoreOtp(OtpKey(user.Id, newEmail), out var otp))
                return Fail("A code was sent recently. Wait a minute before asking for another.");

            try
            {
                var (subject, htmlBody) = EmailTemplates.EmailChangeOtp(otp);
                await _emailService.SendEmailAsync(newEmail, subject, htmlBody);
            }
            catch (Exception ex)
            {
                _otpService.ReleaseOtp(OtpKey(user.Id, newEmail));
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

            // Tell the old address. If this change was not the owner's, that
            // inbox is the one place they will hear about it. Best effort: the
            // change is already committed and must not fail on the notice.
            if (!string.IsNullOrEmpty(oldEmail))
            {
                try
                {
                    var (noticeSubject, noticeHtml) = EmailTemplates.EmailChangedNotice(newEmail);
                    await _emailService.SendEmailAsync(oldEmail, noticeSubject, noticeHtml);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Sending the email-change notice for user {UserId} failed.", user.Id);
                }
            }

            return new ProfileResponseDTO
            {
                IsSuccess = true,
                Message = "Email updated. Other sessions have been signed out.",
                Profile = await GetAsync(user.Id)
            };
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
            if (!MailAddress.TryCreate(newEmail, out var parsed) || parsed.Address != newEmail)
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
