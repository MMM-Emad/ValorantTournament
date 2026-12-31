using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System.Net.Mail;
using ValorantTournament.Application.DTOs.ProfileDTOs;
using ValorantTournament.Application.Validation;
using ValorantTournament.Application.Interfaces;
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
        private readonly IEmailQueue? _emailQueue;
        private readonly IEmailQuotaGuard _quota;
        private readonly ILogger<ProfileService> _logger;
        private readonly IMatchChatConnectionRevoker? _chatRevoker;

        // Email-change codes across ALL target addresses for one account:
        // the OTP budget is per address, so rotating addresses otherwise
        // resets it and one account can mail-bomb strangers / drain the
        // provider quota that password resets depend on.
        // Two an hour is plenty for a typo and a retry; five let a
        // throwaway account burn five provider mails an hour, and
        // sixty throwaways the whole free day.
        private const int MaxEmailChangeSendsPerHour = 2;

        // Bounded at 10,000 accounts with least-recently-active
        // eviction: entries used to accumulate for every account that
        // ever requested a code and were never removed. Evicting resets
        // that account's hourly count, but reaching it takes 10,000
        // other accounts requesting codes more recently — far past
        // this site's scale. All three structures are only touched
        // under EmailChangeSendsGate; reserve/refund are short and
        // never await, so one lock for the whole structure is cheaper
        // than the orphaned-list race per-entry locks allowed (evict
        // between lookup and lock, and the send lands in a list
        // nobody counts).
        private const int MaxEmailChangeSendEntries = 10_000;
        private static readonly Dictionary<string, List<DateTimeOffset>> EmailChangeSends = new();
        private static readonly Dictionary<string, LinkedListNode<string>> EmailChangeSendNodes = new();
        private static readonly LinkedList<string> EmailChangeSendsByRecency = new();
        private static readonly object EmailChangeSendsGate = new();
        private static DateTimeOffset _lastEmailChangeSweep = DateTimeOffset.MinValue;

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
            // Read outside the gate (the wait loop, the prune) while
            // written inside it, so the plain DateTime field was a
            // data race: no atomicity or visibility guarantee, and a
            // torn/stale read lets parallel guesses burst through a
            // cooldown that was just pushed out. Ticks behind
            // Interlocked make every read see a whole, current value.
            private long _cooldownUntilUtcTicks;
            public DateTime CooldownUntilUtc
            {
                get => new(Interlocked.Read(ref _cooldownUntilUtcTicks),
                    DateTimeKind.Utc);
                set => Interlocked.Exchange(
                    ref _cooldownUntilUtcTicks, value.Ticks);
            }
            public DateTime LastFailureUtc;
            // Requests currently holding this state (checking, waiting
            // for the gate, or serving a cooldown/delay). Only touched
            // under CurrentPasswordAttemptsGate; an entry may be
            // removed only at zero, or a waiter left holding an
            // orphaned state and a fresh entry created beside it would
            // run two gates — and two cooldowns — for one account.
            public int RefCount;
        }

        // Every access is under CurrentPasswordAttemptsGate, so a plain
        // Dictionary is the honest type; the lock is held only for
        // lookup, refcount and pruning, never across a password check,
        // the verified work, or a delay.
        private static readonly Dictionary<string, CurrentPasswordAttemptState>
            CurrentPasswordAttempts = new();
        private static readonly object CurrentPasswordAttemptsGate = new();
        private const int MaxCurrentPasswordAttempts = 10_000;
        private const int CurrentPasswordAttemptsPruneTarget = 9_000;
        private static DateTime _lastFailedCurrentPasswordPruneUtc = DateTime.MinValue;

        private static CurrentPasswordAttemptState AcquireCurrentPasswordAttempt(string userId)
        {
            lock (CurrentPasswordAttemptsGate)
            {
                var created = !CurrentPasswordAttempts.TryGetValue(userId, out var attempt);
                if (created)
                {
                    attempt = new CurrentPasswordAttemptState();
                    CurrentPasswordAttempts[userId] = attempt;
                }
                // Refcount first: pruning before this increment would
                // see the brand-new entry as idle (refcount zero,
                // oldest failure) and evict the very state this
                // request is about to use, orphaning it.
                attempt!.RefCount++;
                if (created)
                    // Growth only happens on a new key, so that is the
                    // only moment worth checking the cap.
                    PruneCurrentPasswordAttemptsLocked();
                return attempt;
            }
        }

        private static void ReleaseCurrentPasswordAttempt(
            string userId, CurrentPasswordAttemptState attempt)
        {
            lock (CurrentPasswordAttemptsGate)
            {
                attempt.RefCount--;
                // A clean state (a correct password reset it) with
                // nobody left holding it carries nothing worth keeping.
                // A state with failures stays for its cooldown and
                // count, to be pruned once idle.
                if (attempt.RefCount == 0 && attempt.Failures == 0
                    && CurrentPasswordAttempts.TryGetValue(userId, out var current)
                    && ReferenceEquals(current, attempt))
                    CurrentPasswordAttempts.Remove(userId);
            }
        }

        private static TimeSpan WrongCurrentPasswordDelay(int failures) =>
            TimeSpan.FromSeconds(Math.Min(8, 1 << Math.Min(failures - 1, 3)));

        // Entries are dropped on success; this bounds what guessing
        // leaves behind. It runs under CurrentPasswordAttemptsGate,
        // only when a new key pushes the count to the cap — never as
        // an O(n) pass on every attempt — and prunes in a batch down
        // to the target, so the next pass needs another thousand
        // net-new accounts. Only idle entries go: refcount zero
        // (nobody checking, waiting or serving a delay on it — the old
        // gate-free check missed waiters still in their cooldown) and
        // cooldown passed, oldest failure first, so entries idle for
        // hours go long before fresher ones; evicting a fresher one
        // under that much pressure resets its failure count, the same
        // trade login pruning makes. If too few entries are idle to
        // get under the cap, the next attempt waits a minute (unless
        // the count doubles past the cap) instead of rescanning per
        // request.
        private static void PruneCurrentPasswordAttemptsLocked()
        {
            if (CurrentPasswordAttempts.Count < MaxCurrentPasswordAttempts) return;

            var now = DateTime.UtcNow;
            if (now - _lastFailedCurrentPasswordPruneUtc < TimeSpan.FromMinutes(1)
                && CurrentPasswordAttempts.Count < 2 * MaxCurrentPasswordAttempts)
                return;

            var idle = new List<KeyValuePair<string, CurrentPasswordAttemptState>>();
            foreach (var pair in CurrentPasswordAttempts)
            {
                if (pair.Value.RefCount == 0 && pair.Value.CooldownUntilUtc <= now)
                    idle.Add(pair);
            }
            idle.Sort((a, b) => a.Value.LastFailureUtc.CompareTo(b.Value.LastFailureUtc));

            foreach (var pair in idle)
            {
                if (CurrentPasswordAttempts.Count <= CurrentPasswordAttemptsPruneTarget) break;
                CurrentPasswordAttempts.Remove(pair.Key);
            }

            if (CurrentPasswordAttempts.Count >= MaxCurrentPasswordAttempts)
                _lastFailedCurrentPasswordPruneUtc = now;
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
            var attempt = AcquireCurrentPasswordAttempt(userId);

            try
            {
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
                    // The entry stays registered through the verified
                    // work: removing it first would let a parallel
                    // request create a fresh state and run alongside the
                    // successful change, breaking one-at-a-time per
                    // account at exactly the success moment.
                    // No removal here either, for the same reason:
                    // ReleaseCurrentPasswordAttempt removes the clean
                    // entry once the last holder lets go.
                    var response = await verified(user);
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
            finally
            {
                ReleaseCurrentPasswordAttempt(userId, attempt);
            }
        }

        // Cooldown is per account across every target address: keyed
        // by (account, address) it was no cooldown at all, rotating
        // the target reset it. Returns 0 reserved, 1 cooldown,
        // 2 hourly cap.
        private static int TryReserveEmailChangeSend(string userId, out DateTimeOffset stamp)
        {
            var now = DateTimeOffset.UtcNow;
            stamp = now;
            lock (EmailChangeSendsGate)
            {
                // Reclaim semantically-empty entries at most once a
                // minute; the LRU cap below is the hard bound either way.
                if (EmailChangeSends.Count > 512
                    && now - _lastEmailChangeSweep >= TimeSpan.FromMinutes(1))
                {
                    _lastEmailChangeSweep = now;
                    SweepEmailChangeSendsLocked(now);
                }

                if (!EmailChangeSends.TryGetValue(userId, out var sends))
                {
                    while (EmailChangeSends.Count >= MaxEmailChangeSendEntries)
                        EvictOldestEmailChangeSendLocked();

                    sends = new List<DateTimeOffset>();
                    EmailChangeSends[userId] = sends;
                    EmailChangeSendNodes[userId] = EmailChangeSendsByRecency.AddLast(userId);
                }
                else
                {
                    // Any attempt, refused or not, is activity: an
                    // account at its hourly limit must not be evicted
                    // (and handed a fresh budget) under pressure.
                    var node = EmailChangeSendNodes[userId];
                    EmailChangeSendsByRecency.Remove(node);
                    EmailChangeSendsByRecency.AddLast(node);
                }

                sends.RemoveAll(t => t <= now.AddHours(-1));
                if (sends.Count > 0 && sends[^1] > now.AddMinutes(-1))
                    return 1;
                if (sends.Count >= MaxEmailChangeSendsPerHour)
                    return 2;
                sends.Add(now);
                return 0;
            }
        }

        // A reserved send that never went out (provider failure) must not
        // count against the hour, or a Brevo outage locks the player out
        // of email changes long after it recovers. If the entry was
        // evicted while the send was in flight there is nothing to
        // refund — its budget was already reset by the eviction.
        private static void RefundEmailChangeSend(string userId, DateTimeOffset stamp)
        {
            lock (EmailChangeSendsGate)
            {
                if (!EmailChangeSends.TryGetValue(userId, out var sends)) return;
                sends.Remove(stamp);
                if (sends.Count == 0)
                    RemoveEmailChangeSendLocked(userId);
            }
        }

        // Runs under EmailChangeSendsGate.
        private static void SweepEmailChangeSendsLocked(DateTimeOffset now)
        {
            var node = EmailChangeSendsByRecency.First;
            while (node is not null)
            {
                var next = node.Next;
                var sends = EmailChangeSends[node.Value];
                sends.RemoveAll(t => t <= now.AddHours(-1));
                if (sends.Count == 0)
                    RemoveEmailChangeSendLocked(node.Value);
                node = next;
            }
        }

        // Runs under EmailChangeSendsGate, only for a new account at
        // the cap. The evicted account may have a send in flight; its
        // refund then finds no entry and does nothing.
        private static void EvictOldestEmailChangeSendLocked()
        {
            var oldest = EmailChangeSendsByRecency.First!;
            RemoveEmailChangeSendLocked(oldest.Value);
        }

        // Runs under EmailChangeSendsGate.
        private static void RemoveEmailChangeSendLocked(string userId)
        {
            if (EmailChangeSendNodes.TryGetValue(userId, out var node))
            {
                EmailChangeSendsByRecency.Remove(node);
                EmailChangeSendNodes.Remove(userId);
            }
            EmailChangeSends.Remove(userId);
        }

        public ProfileService(
            UserManager<AppUser> userManager,
            AppDbContext context,
            IOTPService otpService,
            IEmailService emailService,
            ILogger<ProfileService> logger,
            IEmailQuotaGuard? quota = null,
            IEmailQueue? emailQueue = null,
            IMatchChatConnectionRevoker? chatRevoker = null)
        {
            _userManager = userManager;
            _context = context;
            _otpService = otpService;
            _emailService = emailService;
            _emailQueue = emailQueue;
            _quota = quota ?? new EmailQuotaGuard();
            _logger = logger;
            _chatRevoker = chatRevoker;
        }

        public async Task<ProfileDTO?> GetAsync(string userId, CancellationToken cancellationToken = default)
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
                RecentChanges = await RecentChangesAsync(user.Id, 50, cancellationToken)
            };
        }

        public async Task<ProfileResponseDTO> UpdateAsync(string userId, UpdateProfileDTO updateDTO,
            CancellationToken cancellationToken = default)
        {
            // Same per-account session gate refresh takes: without it a
            // profile save racing a refresh collided on ConcurrencyStamp
            // and one of the two failed for no reason the player caused.
            var sessionGate = AuthService.SessionGateFor(userId);
            await sessionGate.WaitAsync(cancellationToken);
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
            if (await _userManager.Users.AnyAsync(u => u.Id != user.Id && u.NormalizedUserName == normalizedName, cancellationToken))
                return Fail("This username is already registered!");

            if (await _userManager.Users.AnyAsync(u => u.Id != user.Id && u.DiscordId == discordId, cancellationToken))
                return Fail("This Discord ID is already registered!");

            if (!AuthService.IsValidRiotId(riotId))
                return Fail("Invalid Riot ID format! It should be in the format 'Username#1234'.");

            if (await _userManager.Users.AnyAsync(u => u.Id != user.Id && u.RiotId == riotId, cancellationToken))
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
                    Profile = await GetAsync(user.Id, cancellationToken)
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

                // Every live match-room connection goes now too,
                // this session's included: its token carries the old
                // stamp, so the sweep would abort it within one
                // interval anyway — reconnecting refreshes first and
                // rejoins with the new stamp, while a stolen session
                // stops receiving chat immediately.
                if (_chatRevoker is not null)
                    await _chatRevoker.RevokeUserAsync(user.Id);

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
            var problem = await NewEmailProblemAsync(user, newEmail, cancellationToken);
            if (problem is not null)
                return Fail(problem);

            // A brand-new account has no legitimate email to move
            // away from yet — it just typed this address — but a
            // freshly registered throwaway is exactly the account
            // used to burn provider quota. Half an hour costs a
            // real typo-fix a short wait and closes the instant
            // register-then-flood path. Legacy rows with no
            // CreatedAt read as old, not new.
            if (user.CreatedAt > DateTime.UtcNow.AddMinutes(-30))
                return Fail("Email changes unlock 30 minutes after " +
                    "registration. If you mistyped your email, wait a " +
                    "little and try again.");

            // Cooldown first, hourly budget second: reserving first meant
            // every impatient re-click inside the 60-second cooldown still
            // spent one of the hourly sends, so repeated clicks in a
            // minute locked the player out for the hour with one code sent.
            if (!_otpService.TryGenerateAndStoreOtp(OtpKey(user.Id, newEmail), out var otp))
                return Fail("A code was sent recently. Wait a minute before asking for another.");

            var reserve = TryReserveEmailChangeSend(user.Id, out var sendStamp);
            if (reserve != 0)
            {
                _otpService.ReleaseOtp(OtpKey(user.Id, newEmail), otp);
                return Fail(reserve == 1
                    ? "A code was sent recently. Wait a minute before asking for another."
                    : "Too many email-change codes requested. Try again later.");
            }

            // Daily provider budget, email-change share: refused
            // here rather than after Brevo says no, so the flood
            // stops at the cap and resets keep their reserve.
            if (!_quota.TryReserve(EmailQuotaCategory.EmailChange))
            {
                _otpService.ReleaseOtp(OtpKey(user.Id, newEmail), otp);
                RefundEmailChangeSend(user.Id, sendStamp);
                _quota.Refund(EmailQuotaCategory.EmailChange);
                return Fail("Email sending is busy right now. Try again later.");
            }

            try
            {
                var (subject, htmlBody) = EmailTemplates.EmailChangeOtp(otp);
                await _emailService.SendEmailAsync(newEmail, subject, htmlBody, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // Same refund as a provider failure: the caller is gone,
                // so the code (delivered or not) is released and an
                // immediate retry is not charged for this attempt.
                _otpService.ReleaseOtp(OtpKey(user.Id, newEmail), otp);
                RefundEmailChangeSend(user.Id, sendStamp);
                _quota.Refund(EmailQuotaCategory.EmailChange);
                throw;
            }
            catch (Exception ex)
            {
                _otpService.ReleaseOtp(OtpKey(user.Id, newEmail), otp);
                RefundEmailChangeSend(user.Id, sendStamp);
                _quota.Refund(EmailQuotaCategory.EmailChange);
                _logger.LogError(ex, "Sending the email-change code for user {UserId} failed.", user.Id);
                return Fail("Could not send the code. Try again in a minute.");
            }

            return new ProfileResponseDTO
            {
                IsSuccess = true,
                Message = $"A confirmation code was sent to {newEmail}."
            };
        }

        public async Task<ProfileResponseDTO> ConfirmEmailChangeAsync(string userId, ConfirmEmailChangeDTO confirmDTO, string? currentRefreshToken,
            CancellationToken cancellationToken = default)
        {
            // Under the per-account session gate, code included: a refresh
            // from another tab racing the confirm used to rotate the stamp
            // after the OTP was consumed and fail SetEmailAsync, burning
            // the one code sent to the new address.
            var sessionGate = AuthService.SessionGateFor(userId);
            // Queued, a disconnect abandons before the code is spent;
            // inside, the change commits whole.
            await sessionGate.WaitAsync(cancellationToken);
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
            var problem = await NewEmailProblemAsync(user, newEmail, cancellationToken);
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

            // Same live-room eviction as a password change (this
            // session reconnects on its surviving cookie).
            if (_chatRevoker is not null)
                await _chatRevoker.RevokeUserAsync(user.Id);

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
            // Through the email queue, not awaited in-request: the
            // notice used to hold this response open for a whole Brevo
            // round trip (after the gate, so refreshes were safe, but
            // the confirm itself still waited on the mail provider).
            // The quota reservation rides the job: refunded if the
            // queue drops it or the worker's send fails, exactly as
            // the in-request send refunded on failure. No request
            // token anywhere near it: the caller disconnecting must
            // not be able to cancel the old inbox's warning.
            if (!string.IsNullOrEmpty(noticeOldEmail)
                && _quota.TryReserve(EmailQuotaCategory.EmailChange))
            {
                var (noticeSubject, noticeHtml) =
                    EmailTemplates.EmailChangedNotice(noticeNewEmail!);
                if (_emailQueue is not null)
                {
                    var queued = _emailQueue.TryEnqueue(new SendEmailJob(
                        noticeOldEmail, noticeSubject, noticeHtml,
                        OnFailure: () => _quota.Refund(
                            EmailQuotaCategory.EmailChange)));
                    if (!queued)
                    {
                        _quota.Refund(EmailQuotaCategory.EmailChange);
                        _logger.LogError(
                            "Email queue full; email-change notice for user {UserId} dropped.",
                            noticeUserId);
                    }
                }
                else
                {
                    // No queue wired (direct construction in tests):
                    // the old in-request send, same refund on failure.
                    try
                    {
                        await _emailService.SendEmailAsync(
                            noticeOldEmail, noticeSubject, noticeHtml);
                    }
                    catch (Exception ex)
                    {
                        _quota.Refund(EmailQuotaCategory.EmailChange);
                        _logger.LogError(ex,
                            "Sending the email-change notice for user {UserId} failed.",
                            noticeUserId);
                    }
                }
            }
            return confirmed!;
        }

        public async Task<List<ProfileChangeDTO>?> GetChangesAsync(string userId, int take = 50,
            CancellationToken cancellationToken = default)
        {
            var exists = await _userManager.Users.AnyAsync(u => u.Id == userId, cancellationToken);
            if (!exists) return null;

            return await RecentChangesAsync(userId, Math.Clamp(take, 1, 200), cancellationToken);
        }

        private async Task<List<ProfileChangeDTO>> RecentChangesAsync(string userId, int take,
            CancellationToken cancellationToken = default) =>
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
                .ToListAsync(cancellationToken);

        private async Task<string?> NewEmailProblemAsync(AppUser user, string newEmail,
            CancellationToken cancellationToken = default)
        {
            if (!MailAddress.TryCreate(newEmail, out var parsed) || parsed.Address != newEmail
                || !EmailDomainAttribute.HasDomainDot(newEmail))
                return "That email address does not look valid.";

            if (string.Equals(user.Email, newEmail, StringComparison.OrdinalIgnoreCase))
                return "That is already your email address.";

            var normalized = _userManager.NormalizeEmail(newEmail);
            if (await _userManager.Users.AnyAsync(u => u.Id != user.Id && u.NormalizedEmail == normalized, cancellationToken))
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
