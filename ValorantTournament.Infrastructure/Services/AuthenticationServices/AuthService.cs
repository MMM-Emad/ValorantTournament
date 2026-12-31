using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using ValorantTournament.Application.DTOs.AuthDTOs;
using ValorantTournament.Application.DTOs.AuthDTOs.ChangePasswordDTOs;
using ValorantTournament.Application.DTOs.AuthDTOs.LoginDTOs;
using ValorantTournament.Application.DTOs.AuthDTOs.RegisterDTOs;
using ValorantTournament.Application.Exceptions;
using ValorantTournament.Application.Interfaces;
using ValorantTournament.Application.Interfaces.AuthenticationInterfaces;
using ValorantTournament.Application.Interfaces.EmailVerficaionInterfaces;
using ValorantTournament.Domain.Entites;
using ValorantTournament.Domain.Enums;
using ValorantTournament.Infrastructure.Persistence;
using ValorantTournament.Infrastructure.Settings;

namespace ValorantTournament.Infrastructure.Services.AuthenticationServices
{
    public class AuthService : IAuthService
    {
        private readonly UserManager<AppUser> _userManager;
        private readonly RoleManager<IdentityRole> _roleManager;
        private readonly AppDbContext _context;
        private readonly JWT _jwt;
        private readonly IOTPService _OTPService;
        private readonly IEmailQueue _emailQueue;
        private readonly ILogger<AuthService> _logger;
        private readonly IMatchChatConnectionRevoker? _chatRevoker;

        // A real Identity v3 hash (PBKDF2-HMAC-SHA512, 100k iterations, the
        // hasher's defaults) of a throwaway password. Login verifies against
        // it when the email is unknown, so "no such account" costs the same
        // PBKDF2 work as a wrong password instead of answering instantly and
        // telling a stranger which emails are registered.
        private const string DummyPasswordHash =
            "AQAAAAIAAYagAAAAEAABAgMEBQYHCAkKCwwNDg+Q+IxL6DCwre/DRgboD/P1KL9x39p/ar3vaptYGYQzMQ==";
        private static readonly AppUser DummyUser = new();

        // Progressive-delay state per (account, client IP) pair. It used to be one
        // gate per account with the delay served inside it, which handed anyone who
        // knew an email a lockout: a wrong guess every eight seconds kept the gate
        // shut and the owner's correct password was rejected after a three-second
        // wait — the exact denial of service disabling Identity lockout was meant
        // to prevent, at 7.5 requests a minute, under the auth rate limit. Keyed by
        // pair, an attacker's guesses only ever slow the attacker's own address.
        private sealed class LoginAttemptState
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
            // under LoginAttemptsGate; an entry may be removed only at
            // zero, or a waiter left holding an orphaned state and a
            // fresh entry created beside it would run two gates — and
            // two cooldowns — for the same pair at once.
            public int RefCount;
        }

        // Every access is under LoginAttemptsGate, so a plain Dictionary
        // is the honest type; the lock is held only for lookup,
        // refcount and pruning, never across a password check or delay.
        private static readonly Dictionary<string, LoginAttemptState> LoginAttempts = new();
        private static readonly object LoginAttemptsGate = new();
        private const int MaxLoginAttempts = 10_000;
        private const int LoginAttemptsPruneTarget = 9_000;
        private static DateTime _lastFailedLoginPruneUtc = DateTime.MinValue;

        private static LoginAttemptState AcquireLoginAttempt(string attemptKey)
        {
            lock (LoginAttemptsGate)
            {
                var created = !LoginAttempts.TryGetValue(attemptKey, out var attempt);
                if (created)
                {
                    attempt = new LoginAttemptState();
                    LoginAttempts[attemptKey] = attempt;
                }
                // Refcount first: pruning before this increment would
                // see the brand-new entry as idle (refcount zero,
                // oldest failure) and evict the very state this
                // request is about to use, orphaning it.
                attempt!.RefCount++;
                if (created)
                    // Growth only happens on a new key, so that is the
                    // only moment worth checking the cap; existing-pair
                    // logins never pay for a prune.
                    PruneLoginAttemptsLocked();
                return attempt;
            }
        }

        private static void ReleaseLoginAttempt(string attemptKey, LoginAttemptState attempt)
        {
            lock (LoginAttemptsGate)
            {
                attempt.RefCount--;
                // A clean state (success reset it) with nobody left
                // holding it carries nothing worth keeping. A state
                // with failures stays for its cooldown and count, to be
                // pruned once idle; removing it here would reset the
                // progressive delay for the next guess.
                if (attempt.RefCount == 0 && attempt.Failures == 0
                    && LoginAttempts.TryGetValue(attemptKey, out var current)
                    && ReferenceEquals(current, attempt))
                    LoginAttempts.Remove(attemptKey);
            }
        }

        // Refresh-token rotation is serialised per account. Two tabs presenting
        // the same cookie at once used to race on the user row: the loser's
        // UpdateAsync failed with a concurrency error Identity reports as a
        // failed IdentityResult instead of throwing, nobody checked it, and the
        // tab was handed a cookie for a token that was never saved — a logout
        // ten minutes later, mid-match. Inside the gate the second tab reloads,
        // sees the token already rotated within the grace window, and its
        // client's retry picks up the new cookie the first tab set.
        // Fixed stripes instead of one semaphore per account ever seen:
        // the dictionary grew by an entry for every account that ever
        // refreshed and never shrank. 2,048 stripes bound it outright;
        // two accounts sharing a stripe merely serialise their session
        // writes against each other for the length of one save, which
        // at this site's scale is a rare, brief wait — and the same
        // account always lands on the same stripe, so per-account
        // serialisation is unchanged.
        private static readonly SemaphoreSlim[] RefreshGates = CreateRefreshGates();

        private static SemaphoreSlim[] CreateRefreshGates()
        {
            var gates = new SemaphoreSlim[2048];
            for (var i = 0; i < gates.Length; i++)
                gates[i] = new SemaphoreSlim(1, 1);
            return gates;
        }

        // The same per-account gate, for the other writers of the user row
        // (password reset, email-change confirm, password change). They
        // used to write outside it, so a refresh from another tab could
        // rotate the concurrency stamp mid-write and fail their
        // UpdateAsync — after the one-time code guarding them had already
        // been consumed. Lock order: the current-password gate in
        // ProfileService is always taken before this one, never after,
        // so the two cannot deadlock.
        internal static SemaphoreSlim SessionGateFor(string userId) =>
            // FNV-1a over the id: stable within the process (all that
            // striping needs) and cheap on a hot path. The mask works
            // because the stripe count is a power of two.
            RefreshGates[(int)(Fnv1a(userId) & (RefreshGates.Length - 1))];

        private static uint Fnv1a(string value)
        {
            var hash = 2166136261u;
            foreach (var c in value)
            {
                hash ^= c;
                hash *= 16777619u;
            }
            return hash;
        }

        // Identity reports concurrency failures through IdentityResult, not an
        // exception, so every result that matters has to be checked or the
        // caller carries on as if a write that never happened had succeeded.
        private static void EnsureSucceeded(IdentityResult result, string action)
        {
            if (!result.Succeeded)
                throw new ConflictException(
                    $"Could not {action}: " + string.Join(", ", result.Errors.Select(e => e.Description)));
        }

        public AuthService(UserManager<AppUser> userManager, RoleManager<IdentityRole> roleManager, AppDbContext context, IOptions<JWT> jwt, IOTPService oTPService, IEmailQueue emailQueue, ILogger<AuthService> logger,
            IMatchChatConnectionRevoker? chatRevoker = null)
        {
            _roleManager = roleManager;
            _userManager = userManager;
            _context = context;
            _jwt = jwt.Value;
            _OTPService = oTPService;
            _emailQueue = emailQueue;
            _logger = logger;
            _chatRevoker = chatRevoker;
        }

        public async Task<RegisterResponseDTO> RegisterAsync(RegisterDTO registerDTO)
        {
            registerDTO.UserName = registerDTO.UserName.Trim();
            registerDTO.DiscordId = registerDTO.DiscordId.Trim();
            registerDTO.Email = registerDTO.Email.Trim();
            registerDTO.RiotId = NormalizeRiotId(registerDTO.RiotId) ?? registerDTO.RiotId.Trim();

            if (await _userManager.FindByEmailAsync(registerDTO.Email) is not null)
                return new RegisterResponseDTO { Message = "Email is already registered!" };

            if (await _userManager.Users.AnyAsync(u => u.NormalizedUserName != null
                && u.NormalizedUserName == _userManager.NormalizeName(registerDTO.UserName)))
                return new RegisterResponseDTO { Message = "This username is already registered!" };

            if (await _userManager.Users.AnyAsync(u => u.DiscordId == registerDTO.DiscordId))
                return new RegisterResponseDTO { Message = "This Discord ID is already registered!" };

            if(!IsValidRiotId(registerDTO.RiotId))
                return new RegisterResponseDTO { Message = "Invalid Riot ID format! It should be in the format 'Username#1234'." };

            if (await _userManager.Users.AnyAsync(u => u.RiotId == registerDTO.RiotId))
                return new RegisterResponseDTO { Message = "This Riot ID is already registered!" };

            var user = new AppUser
            {
                UserName = registerDTO.UserName,
                DiscordId = registerDTO.DiscordId,
                RiotId = registerDTO.RiotId,
                Email = registerDTO.Email,
                CreatedAt = DateTime.UtcNow,
                EmailConfirmed = true,
                Password = registerDTO.Password
            };

            Microsoft.AspNetCore.Identity.IdentityResult result;
            try
            {
                result = await _userManager.CreateAsync(user, registerDTO.Password);
            }
            catch (DbUpdateException)
            {
                // A duplicate Discord/Riot/email landed between the checks
                // above and this insert; name it instead of a 500.
                _context.ChangeTracker.Clear();
                if (await _userManager.Users.AnyAsync(u => u.DiscordId == registerDTO.DiscordId))
                    return new RegisterResponseDTO { Message = "This Discord ID is already registered!" };
                if (await _userManager.Users.AnyAsync(u => u.RiotId == registerDTO.RiotId))
                    return new RegisterResponseDTO { Message = "This Riot ID is already registered!" };
                if (await _userManager.FindByEmailAsync(registerDTO.Email) is not null)
                    return new RegisterResponseDTO { Message = "Email is already registered!" };
                throw;
            }
            if (!result.Succeeded)
            {
                var errors = string.Join(", ", result.Errors.Select(e => e.Description));
                return new RegisterResponseDTO { Message = $"User creation failed! Errors: {errors}" };
            }

            var roleResult = await _userManager.AddToRoleAsync(user, "Player");
            if (!roleResult.Succeeded)
            {
                // An account with no role can sign in and do nothing; do not leave
                // one behind and call the registration a success.
                await _userManager.DeleteAsync(user);
                return new RegisterResponseDTO
                {
                    Message = "User creation failed! Errors: "
                        + string.Join(", ", roleResult.Errors.Select(e => e.Description))
                };
            }

            await _context.SaveChangesAsync();

            // No email verification: the account works right away, so the response
            // carries the same session a login would have issued.
            var session = await CreateSessionAsync(user);

            return new RegisterResponseDTO
            {
                Id = user.Id,
                UserName = user.UserName,
                Email = user.Email,
                Role = "Player",
                Message = "User registered successfully!",
                IsAuthenticated = true,
                Token = session.Token,
                ExpiresOn = session.ExpiresOn,
                RefreshToken = session.RefreshToken,
                RefreshTokenExpiration = session.RefreshTokenExpiration,
                IsRegistered = true
            };
        }

        public async Task<LoginResponseDTO> LoginAsync(LoginDTO loginDto, string? clientIp, CancellationToken cancellationToken = default)
        {
            var loginResponse = new LoginResponseDTO();
            var user = await _userManager.FindByEmailAsync(loginDto.Email.Trim());

            if (user is null)
            {
                // Same PBKDF2 cost as a wrong password (see DummyPasswordHash);
                // no attempt state is created for an address that has no
                // account, so spraying unknown emails grows nothing.
                _userManager.PasswordHasher.VerifyHashedPassword(
                    DummyUser, DummyPasswordHash, loginDto.Password);
                throw new UnauthorizedException("Email or Password is incorrect!");
            }

            // No account lockout: anyone who knows an email could lock its owner out
            // for fifteen minutes with five guesses, timed for a veto or a match.
            // Instead, wrong guesses from one address against one account answer
            // slower and slower, while the owner signing in from anywhere else —
            // and the correct password from the same address, once its own cooldown
            // has passed — goes through and resets that pair's count.
            var attemptKey = user.Id + "|" + (string.IsNullOrWhiteSpace(clientIp) ? "unknown" : clientIp);
            var attempt = AcquireLoginAttempt(attemptKey);

            try
            {
            while (true)
            {
                // The cooldown is waited out holding nothing. The gate below is held
                // only for the password check itself, never across a delay.
                var cooldown = attempt.CooldownUntilUtc - DateTime.UtcNow;
                if (cooldown > TimeSpan.Zero)
                    await Task.Delay(cooldown, cancellationToken);

                await attempt.Gate.WaitAsync(cancellationToken);
                bool gateHeld = true;
                try
                {
                    // Another guess from this address may have failed while this one
                    // waited for the gate and pushed the cooldown out; go back and
                    // wait that out too, or parallel guesses would burst through
                    // together the moment the first cooldown ended.
                    if (attempt.CooldownUntilUtc > DateTime.UtcNow)
                        continue;

                    // No reload here: the password check runs on the copy
                    // loaded above, and the session gate below re-reads the
                    // account and refuses if its security stamp moved in
                    // between — a password changed while this attempt waited
                    // out a cooldown therefore still rejects the old
                    // password, without a second FindByEmail per login.
                    if (!await _userManager.CheckPasswordAsync(user, loginDto.Password))
                    {
                        attempt.Failures++;
                        attempt.LastFailureUtc = DateTime.UtcNow;
                        var delay = FailedLoginDelay(attempt.Failures);
                        attempt.CooldownUntilUtc = DateTime.UtcNow + delay;

                        // Release before delaying: the slow answer is for this
                        // caller only, nobody else waits behind it.
                        attempt.Gate.Release();
                        gateHeld = false;
                        if (delay > TimeSpan.Zero)
                            await Task.Delay(delay, cancellationToken);

                        throw new UnauthorizedException("Email or Password is incorrect!");
                    }

                    attempt.Failures = 0;
                    attempt.CooldownUntilUtc = DateTime.MinValue;
                    // No removal here: a parallel guess may be waiting on
                    // this state, and removing it would let the next
                    // request create a fresh one and check beside that
                    // waiter. ReleaseLoginAttempt removes the clean
                    // entry once the last holder lets go.

                    break;
                }
                finally
                {
                    // The wrong-password path releases early, before its delay, and
                    // by the time it throws another attempt may hold the gate —
                    // releasing on CurrentCount alone would release theirs.
                    if (gateHeld)
                        attempt.Gate.Release();
                }
            }
            }
            finally
            {
                ReleaseLoginAttempt(attemptKey, attempt);
            }

            // Session creation writes the user row; two correct logins at
            // once used to collide on the concurrency stamp and one got a
            // 409 for typing the right password. Same gate as refresh.
            var sessionGate = SessionGateFor(user.Id);
            await sessionGate.WaitAsync(cancellationToken);
            (string Token, DateTime ExpiresOn, string RefreshToken, DateTime RefreshTokenExpiration, string? Role, bool IsAdmin) session;
            try
            {
                var stampAtPasswordCheck = user.SecurityStamp;
                _context.ChangeTracker.Clear();
                // Include the tokens on this reload: CreateSessionAsync
                // trims the collection against its caps, and without
                // the Include its LoadRefreshTokensAsync paid a second
                // query for the same user row moments later.
                user = await _context.Users
                    .Include(u => u.RefreshTokens)
                    .SingleOrDefaultAsync(u => u.Id == user.Id, cancellationToken)
                    ?? throw new UnauthorizedException("Email or Password is incorrect!");
                if (!string.Equals(user.SecurityStamp, stampAtPasswordCheck, StringComparison.Ordinal))
                    throw new UnauthorizedException("Email or Password is incorrect!");
                // Persisted by the session save in CreateSessionAsync; the
                // old ResetAccessFailedCountAsync was a full Identity
                // update (validators + user-row write) for one integer.
                if (user.AccessFailedCount > 0)
                    user.AccessFailedCount = 0;
                session = await CreateSessionAsync(user);
            }
            finally
            {
                sessionGate.Release();
            }

            var flags = await SessionFlagsAsync(user.Id, session.IsAdmin);
            loginResponse.HasManagedTournaments = flags.HasManagedTournaments;
            loginResponse.PendingInvitesCount = flags.PendingInvitesCount;
            loginResponse.Message = "Logged successfully!";
            loginResponse.Id = user.Id;
            loginResponse.Email = user.Email;
            loginResponse.UserName = user.UserName;
            loginResponse.IsAuthenticated = true;
            loginResponse.Token = session.Token;
            loginResponse.ExpiresOn = session.ExpiresOn;
            loginResponse.Role = session.Role;
            loginResponse.RefreshToken = session.RefreshToken;
            loginResponse.RefreshTokenExpiration = session.RefreshTokenExpiration;

            return loginResponse;
        }

        public async Task<LoginResponseDTO> LoginWithRefreshTokenAsync(string token,
            CancellationToken cancellationToken = default)
        {
            var loginResponse = new LoginResponseDTO();
            var tokenHash = HashToken(token);

            var userId = await _userManager.Users
                .AsNoTracking()
                .Where(u => u.RefreshTokens.Any(rf => rf.Token == tokenHash))
                .Select(u => u.Id)
                .SingleOrDefaultAsync(cancellationToken);

            if (userId is null)
            {
                // Deliberately no ClearRefreshCookie for an unknown
                // token: a stale request replaying a deleted token can
                // land after the owner signed in again, and clearing
                // would delete the fresh cookie that sign-in just set.
                loginResponse.Message = "Invalid Refresh Token!";
                return loginResponse;
            }

            // The token stops at the gate: queued behind another tab's
            // rotation, a disconnected caller abandons before anything
            // is revoked; once inside, the rotation commits whole or
            // the new cookie exists only in a response nobody received.
            var gate = SessionGateFor(userId);
            await gate.WaitAsync(cancellationToken);
            // Set inside the gate once the rotation has saved; the
            // roles/claims/flags reads run after the gate is released
            // (below), so they are captured, not returned, from here.
            AppUser? rotatedUser = null;
            string? rotatedPlainToken = null;
            DateTime rotatedExpiresOn = default;
            try
            {
                // Reload inside the gate: whatever another tab rotated a moment
                // ago has to be visible here, or this request writes over it.
                _context.ChangeTracker.Clear();
                // Tokens are not auto-included any more; this flow reads and
                // rewrites the whole collection, so load it explicitly.
                var user = await _userManager.Users
                    .Include(u => u.RefreshTokens)
                    .SingleOrDefaultAsync(u => u.RefreshTokens.Any(rf => rf.Token == tokenHash));

                if (user is null)
                {
                    loginResponse.Message = "Invalid Refresh Token!";
                    return loginResponse;
                }

                var refreshToken = user.RefreshTokens.Single(rt => rt.Token == tokenHash);

                if (!refreshToken.IsActive)
                {
                    // Expired (revoked or not): this cookie can never
                    // rotate again, so clear it instead of leaving the
                    // browser to present it on every visit. A revoked-
                    // but-unexpired token is not cleared here — that is
                    // the two-tabs race, and deleting the cookie could
                    // kill the fresh one the winning tab just set; the
                    // reuse branch below clears once theft is confirmed.
                    if (refreshToken.IsExpired)
                        loginResponse.ClearRefreshCookie = true;

                    // A revoked-but-unexpired token presented again means somebody kept a copy
                    // of a token that was already rotated away: the classic stolen-cookie
                    // signal. Kill every session the account has, not just this one. The short
                    // grace window covers two tabs refreshing with the same cookie at once.
                    if (refreshToken.RevokedOn is not null && !refreshToken.IsExpired &&
                        refreshToken.RevokedOn < DateTime.UtcNow.AddSeconds(-30))
                    {
                        // Deleted, not revoked — the trap token included. Revoking
                        // the active rows left this one in place as a live trap
                        // for its full seven days: whoever held the old cookie
                        // could present it every minute and throw the owner out
                        // of every new session, and a secondary device waking up
                        // late did the same by accident. Once reuse is confirmed
                        // the trap has done its job; presenting it again must
                        // read as simply unknown.
                        user.RefreshTokens.Clear();

                        // Direct save, not _userManager.UpdateAsync: only
                        // owned token rows change, and UpdateAsync paid
                        // username/email validator queries plus a user-row
                        // write (and concurrency-stamp rotation) for them.
                        try
                        {
                            await _context.SaveChangesAsync();
                            _logger.LogWarning("Refresh token reuse detected for user {UserId}; all sessions deleted.", user.Id);
                            loginResponse.ClearRefreshCookie = true;
                        }
                        catch (DbUpdateConcurrencyException ex)
                        {
                            _logger.LogError(ex,
                                "Refresh token reuse detected for user {UserId} but deleting sessions failed.", user.Id);
                        }
                    }

                    loginResponse.Message = "Inactive Refresh Token!";
                    return loginResponse;
                }

                // Revoke Current RefreshToken
                refreshToken.RevokedOn = DateTime.UtcNow;

                // Generate New RefreshToken and Append It to The User
                var (plainToken, newRefreshToken) = GenerateRefreshToken();
                user.RefreshTokens.Add(newRefreshToken);
                TrimRefreshTokens(user);

                // The new cookie is only worth handing out if the token behind it
                // was actually saved. On failure answer 401 with no cookie: the
                // client's retry presents the cookie the winning tab set.
                try
                {
                    await _context.SaveChangesAsync();
                }
                catch (DbUpdateConcurrencyException ex)
                {
                    _logger.LogWarning(ex,
                        "Refresh rotation for user {UserId} lost a concurrency race.", user.Id);
                    loginResponse.Message = "Inactive Refresh Token!";
                    return loginResponse;
                }

                rotatedUser = user;
                rotatedPlainToken = plainToken;
                rotatedExpiresOn = newRefreshToken.ExpiresOn;
            }
            finally
            {
                gate.Release();
            }

            if (rotatedUser is null)
                return loginResponse;

            // Roles, claims and session flags outside the gate: three
            // read queries that used to serialise behind every other
            // tab's refresh (and block the account's password/email
            // changes) for data the rotation does not depend on. The
            // token is already saved; reading roles a moment later
            // only makes them fresher.
            var (roles, claims) = await LoadRolesAndClaimsAsync(rotatedUser);
            var jwtToken = CreateJwtToken(rotatedUser, roles, claims);

            var flags = await SessionFlagsAsync(
                rotatedUser.Id, roles.Contains("Admin"));
            loginResponse.HasManagedTournaments = flags.HasManagedTournaments;
            loginResponse.PendingInvitesCount = flags.PendingInvitesCount;
            loginResponse.Message = "Logged successfully!";
            loginResponse.Id = rotatedUser.Id;
            loginResponse.Email = rotatedUser.Email;
            loginResponse.UserName = rotatedUser.UserName;
            loginResponse.IsAuthenticated = true;
            loginResponse.Token = new JwtSecurityTokenHandler().WriteToken(jwtToken);
            loginResponse.ExpiresOn = jwtToken.ValidTo;
            loginResponse.Role = roles.FirstOrDefault();
            loginResponse.RefreshToken = rotatedPlainToken;
            loginResponse.RefreshTokenExpiration = rotatedExpiresOn;

            return loginResponse;
        }

        // What the client would otherwise fetch two lists to learn on every
        // sign-in: whether this account runs any tournament, and how many
        // invites are waiting. The invite count mirrors the badge filter in
        // TeamService.GetMyInvitesAsync exactly (pending, unexpired,
        // registration still open, team not on its way out), so the seeded
        // badge and the fetched list can never disagree. Both queries ride
        // existing indexes (TournamentAdmins.UserId, TeamInvites
        // InvitedUserId/Status/ExpiresAt); a main admin manages everything
        // without a TournamentAdmins row, so the role counts too.
        private async Task<(bool HasManagedTournaments, int PendingInvitesCount)>
            SessionFlagsAsync(string userId, bool isMainAdmin)
        {
            // An optimisation must not break authentication: the session is
            // already saved by the time this runs, so a failed flag query
            // answers "fetch it yourself" (true / nonzero) and the client
            // falls back to the calls these flags exist to skip.
            try
            {
                var now = DateTime.UtcNow;
                var hasManaged = isMainAdmin || await _context.TournamentAdmins
                    .AsNoTracking()
                    .AnyAsync(a => a.UserId == userId);
                var pendingInvites = await _context.TeamInvites
                    .AsNoTracking()
                    .CountAsync(i => i.InvitedUserId == userId
                        && i.Status == InviteStatus.Pending
                        && i.ExpiresAt > now
                        && i.Team.Status != TeamStatus.Withdrawn
                        && i.Team.Status != TeamStatus.WithdrawalRequested
                        && i.Team.Tournament.Status == TournamentStatus.Registration
                        && i.Team.Tournament.BracketGeneratedAt == null
                        && i.Team.Tournament.RegistrationOpenAt <= now
                        && i.Team.Tournament.RegistrationCloseAt >= now);
                return (hasManaged, pendingInvites);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex,
                    "Session flags for user {UserId} failed; client will fetch.", userId);
                return (true, 1);
            }
        }

        public async Task<ForgotPasswordResponseDTO> ForgotPasswordAsync(ForgotPasswordDTO forgotPasswordDTO)
        {
            var response = new ForgotPasswordResponseDTO();
            forgotPasswordDTO.Email = forgotPasswordDTO.Email.Trim();
            var user = await _userManager.FindByEmailAsync(forgotPasswordDTO.Email);

            if (user == null)
            {
                response.Message = "If an account with that email exists, a password reset code has been sent.";
                response.IsSuccess = true;
                return response;
            }

            // The send happens off the request: awaiting Brevo here made an
            // existing address answer seconds slower than an unknown one,
            // which is the same existence oracle the vague message exists to
            // close (and a broken sender must not turn it into a 400 vs 200
            // either). The bounded email queue drains it in the
            // background; the OTP is generated there, so the budget and
            // the release-on-failure still apply at send time and a
            // dropped job spends no cooldown. A process shutdown with
            // the job still queued can drop one code, and the player
            // asks again.
            if (!_emailQueue.TryEnqueue(new PasswordResetOtpJob(user.Email!)))
                _logger.LogError(
                    "Email queue full; password reset code for {Email} dropped.",
                    user.Email);

            response.Message = "If an account with that email exists, a password reset code has been sent.";
            response.IsSuccess = true;
            return response;
        }

        public async Task<ResetPasswordResponseDTO> ResetPasswordAsync(ResetPasswordDTO resetPasswordDto,
            CancellationToken cancellationToken = default)
        {
            var response = new ResetPasswordResponseDTO();

            resetPasswordDto.Email = resetPasswordDto.Email.Trim();
            var user = await _userManager.FindByEmailAsync(resetPasswordDto.Email);

            // Policy first, code second: a weak new password must not burn
            // the one code in the player's inbox.
            foreach (var validator in _userManager.PasswordValidators)
            {
                var policy = await validator.ValidateAsync(_userManager, user!, resetPasswordDto.NewPassword);
                if (!policy.Succeeded)
                {
                    response.Message = "Failed to reset password: " +
                        string.Join(", ", policy.Errors.Select(e => e.Description));
                    return response;
                }
            }

            if (user == null)
            {
                // Same order as before the gate: the code answer first, so
                // an unknown address is indistinguishable from a wrong code.
                if (!_OTPService.ValidateOtp(resetPasswordDto.Email, resetPasswordDto.OtpCode.Trim()))
                {
                    response.Message = "Invalid or expired OTP.";
                    return response;
                }
                response.Message = "User not found.";
                return response;
            }

            // Inside the per-account session gate, OTP included: a refresh
            // from another tab racing the reset used to rotate the stamp
            // after the code was consumed, fail the final UpdateAsync with
            // a concurrency error, and burn the one code in the inbox.
            // Reloaded inside the gate for the same reason refresh reloads.
            var gate = SessionGateFor(user.Id);
            // Queued, a disconnect abandons before the code is spent;
            // inside the gate the reset runs to commit for the same
            // reason the refresh rotation does.
            await gate.WaitAsync(cancellationToken);
            try
            {
            _context.ChangeTracker.Clear();
            user = await _userManager.FindByIdAsync(user.Id);
            if (user == null)
            {
                response.Message = "User not found.";
                return response;
            }

            var isValid = _OTPService.ValidateOtp(resetPasswordDto.Email, resetPasswordDto.OtpCode.Trim());
            if (!isValid)
            {
                response.Message = "Invalid or expired OTP.";
                return response;
            }

            // One transaction: a refresh racing the reset used to rotate the
            // stamp between the two saves, so the password changed, the old
            // sessions stayed alive, and the player was told it failed.
            await using var transaction = await _context.Database.BeginTransactionAsync();

            var resetToken = await _userManager.GeneratePasswordResetTokenAsync(user);
            var result = await _userManager.ResetPasswordAsync(user, resetToken, resetPasswordDto.NewPassword);

            if (!result.Succeeded)
            {
                var errors = string.Join(", ", result.Errors.Select(e => e.Description));
                response.Message = $"Failed to reset password: {errors}";
                return response;
            }

            // A reset has to take the old sessions away with it. Otherwise a stolen refresh cookie
            // keeps minting access tokens for up to seven more days, which is exactly the window
            // the person resetting the password is trying to close.
            // Removed, not revoked — all of them, revoked rows included: a
            // revoked row presented again reads as a stolen cookie, so an
            // old device refreshing after the owner signs back in would take
            // the new session down with it. A deleted row is simply unknown.
            // Loaded first: tokens are not auto-included, and Clear() on an
            // unloaded collection deletes nothing.
            await LoadRefreshTokensAsync(user);
            user.RefreshTokens.Clear();

            // A reset changes the account like anything else, and the trail is what
            // settles a dispute later: without this row, the change most likely to be
            // somebody else's doing left no trace on the page. An event with no values,
            // exactly like a change made from the profile page.
            _context.UserProfileChangeLogs.Add(new UserProfileChangeLog
            {
                UserId = user.Id,
                Field = "Password",
                OldValue = null,
                NewValue = null,
                CreatedAt = DateTime.UtcNow
            });

            response.IsAuthenticated = true;
            response.Message = "Password has been reset successfully. You can now log in.";

            user.Password = resetPasswordDto.NewPassword;
            EnsureSucceeded(await _userManager.UpdateAsync(user), "finish the password reset");
            await _context.SaveChangesAsync();
            await transaction.CommitAsync();

            // The reset rotated the stamp and deleted every refresh
            // token; invalidate the cached stamp so access tokens minted
            // before it fail REST validation immediately too.
            SecurityStampCache.InvalidateUser(user.Id);

            // And out of every live match room now: a reset is what
            // closes a compromise, and a stolen session sitting in a
            // chat must not keep receiving until the next hub sweep.
            if (_chatRevoker is not null)
                await _chatRevoker.RevokeUserAsync(user.Id);

            return response;
            }
            finally
            {
                gate.Release();
            }
        }

        public async Task<AddAdminResponseDTO> AddAdminAsync(AddAdminDTO addAdminDTO)
        {
            addAdminDTO.UserName = addAdminDTO.UserName.Trim();
            addAdminDTO.DiscordId = addAdminDTO.DiscordId.Trim();
            addAdminDTO.Email = addAdminDTO.Email.Trim();
            addAdminDTO.RiotId = NormalizeRiotId(addAdminDTO.RiotId) ?? addAdminDTO.RiotId.Trim();

            var response = new AddAdminResponseDTO();
            if (await _userManager.FindByEmailAsync(addAdminDTO.Email) is not null)
            {
                response.Message = "Email is already registered!";
                return response;
            }

            // The same rules the register endpoint enforces. Without them a duplicate
            // username or Riot ID failed on the unique index and the caller only heard
            // "something went wrong", with nothing to act on.
            if (await _userManager.Users.AnyAsync(u => u.NormalizedUserName != null
                && u.NormalizedUserName == _userManager.NormalizeName(addAdminDTO.UserName)))
            {
                response.Message = "This username is already registered!";
                return response;
            }

            if (await _userManager.Users.AnyAsync(u => u.DiscordId == addAdminDTO.DiscordId))
            {
                response.Message = "This Discord ID is already registered!";
                return response;
            }

            if (!IsValidRiotId(addAdminDTO.RiotId))
            {
                response.Message = "Invalid Riot ID format! It should be in the format 'Username#1234'.";
                return response;
            }

            if (await _userManager.Users.AnyAsync(u => u.RiotId == addAdminDTO.RiotId))
            {
                response.Message = "This Riot ID is already registered!";
                return response;
            }

            var user = new AppUser
            {
                UserName = addAdminDTO.UserName,
                DiscordId = addAdminDTO.DiscordId,
                Email = addAdminDTO.Email,
                CreatedAt = DateTime.UtcNow,
                EmailConfirmed = true,
                RiotId = addAdminDTO.RiotId,
                Password = addAdminDTO.Password
            };

            IdentityResult result;
            try
            {
                result = await _userManager.CreateAsync(user, addAdminDTO.Password);
            }
            catch (DbUpdateException)
            {
                _context.ChangeTracker.Clear();
                if (await _userManager.Users.AnyAsync(u => u.DiscordId == addAdminDTO.DiscordId))
                {
                    response.Message = "This Discord ID is already registered!";
                    return response;
                }
                if (await _userManager.Users.AnyAsync(u => u.RiotId == addAdminDTO.RiotId))
                {
                    response.Message = "This Riot ID is already registered!";
                    return response;
                }
                throw;
            }
            if (!result.Succeeded)
            {
                response.Message = "User creation failed! Errors: "
                    + string.Join(", ", result.Errors.Select(e => e.Description));
                return response;
            }

            var roleResult = await _userManager.AddToRoleAsync(user, "Admin");
            if (!roleResult.Succeeded)
            {
                await _userManager.DeleteAsync(user);
                response.Message = "Admin creation failed! Errors: "
                    + string.Join(", ", roleResult.Errors.Select(e => e.Description));
                return response;
            }

            // The new main-admin fact must not wait out the 60-second
            // TournamentAdminCache TTL (the account is fresh, so nothing
            // is cached for it yet, but the bump keeps the rule simple:
            // every admin grant invalidates).
            TournamentAdminCache.Bump();

            response.IsSuccess = true;
            response.Message = "Admin created successfully!";
            return response;
        }

        public async Task<bool> RevokeTokenAsync(string token)
        {
            var tokenHash = HashToken(token);
            var userId = await _userManager.Users
                .AsNoTracking()
                .Where(u => u.RefreshTokens.Any(rf => rf.Token == tokenHash))
                .Select(u => u.Id)
                .SingleOrDefaultAsync();

            if (userId is null)
                return false;

            // Same gate as rotation, so a logout racing a refresh cannot leave
            // the refreshed token alive behind it.
            var gate = SessionGateFor(userId);
            await gate.WaitAsync();
            try
            {
                _context.ChangeTracker.Clear();
                var user = await _userManager.Users
                    .Include(u => u.RefreshTokens)
                    .SingleOrDefaultAsync(u => u.RefreshTokens.Any(rf => rf.Token == tokenHash));

                if (user is null)
                    return false;

                var refreshToken = user.RefreshTokens.Single(rt => rt.Token == tokenHash);

                if (!refreshToken.IsActive)
                    return false;

                // Removed, not revoked, for the same reason as the reset path: the
                // cookie coming back later must not read as theft and kill the
                // account's other sessions.
                user.RefreshTokens.Remove(refreshToken);
                // Direct save, not _userManager.UpdateAsync (same as
                // rotation): only an owned token row is deleted, and
                // UpdateAsync paid username/email validator queries
                // plus a user-row write and concurrency-stamp rotation
                // for it — then the SaveChanges after it saved again.
                try
                {
                    await _context.SaveChangesAsync();
                }
                catch (DbUpdateConcurrencyException ex)
                {
                    _logger.LogWarning(ex,
                        "Revoking a refresh token for user {UserId} lost a concurrency race.",
                        user.Id);
                    return false;
                }
                return true;
            }
            finally
            {
                gate.Release();
            }
        }

        // Two free typos, then 1s, 2s, 4s, capped at 8s: a serialised guesser gets
        // under eight tries a minute against one account, and the owner typing the
        // right password never waits on the schedule at all.
        // The exponent is clamped, not the result: 1 << 31 is int.MinValue, so the
        // delay vanished at the 34th failure, and because C# masks the shift count
        // to five bits the whole curve restarted every 32 attempts.
        // Pair entries are dropped on success; this bounds the ones an
        // attacker spraying many addresses leaves behind. It runs under
        // LoginAttemptsGate, only when a new key pushes the count to
        // the cap — never as an O(n) pass on every login — and prunes
        // in a batch down to the target, so the next pass needs another
        // thousand net-new pairs. Only idle entries go: refcount zero
        // (nobody checking, waiting or serving a delay on it — the old
        // gate-free check missed waiters still in their cooldown) and
        // cooldown passed, oldest failure first, so entries idle for
        // hours go long before fresher ones; evicting a fresher one
        // under that much pressure resets its failure count, the same
        // trade the old sweep made, and reaching it takes 10,000
        // distinct pairs. If too few entries are idle to get under the
        // cap, the next attempt waits a minute (unless the count
        // doubles past the cap) instead of rescanning per request.
        private static void PruneLoginAttemptsLocked()
        {
            if (LoginAttempts.Count < MaxLoginAttempts) return;

            var now = DateTime.UtcNow;
            if (now - _lastFailedLoginPruneUtc < TimeSpan.FromMinutes(1)
                && LoginAttempts.Count < 2 * MaxLoginAttempts)
                return;

            var idle = new List<KeyValuePair<string, LoginAttemptState>>();
            foreach (var pair in LoginAttempts)
            {
                if (pair.Value.RefCount == 0 && pair.Value.CooldownUntilUtc <= now)
                    idle.Add(pair);
            }
            idle.Sort((a, b) => a.Value.LastFailureUtc.CompareTo(b.Value.LastFailureUtc));

            foreach (var pair in idle)
            {
                if (LoginAttempts.Count <= LoginAttemptsPruneTarget) break;
                LoginAttempts.Remove(pair.Key);
            }

            if (LoginAttempts.Count >= MaxLoginAttempts)
                _lastFailedLoginPruneUtc = now;
        }

        private static TimeSpan FailedLoginDelay(int failedCount)
        {
            if (failedCount <= 2)
                return TimeSpan.Zero;
            var steps = Math.Clamp(failedCount - 3, 0, 3);
            return TimeSpan.FromSeconds(1 << steps);
        }

        // Roles and user claims in one round trip. GetClaimsAsync +
        // GetRolesAsync (and a second GetRolesAsync for the response DTO)
        // were three queries on every login and refresh for data that is
        // two small indexed lookups; a UNION keeps both semantics —
        // including claims added outside this codebase — in one.
        private async Task<(List<string> Roles, List<Claim> Claims)> LoadRolesAndClaimsAsync(AppUser user)
        {
            var rows = await _context.UserRoles
                .Where(ur => ur.UserId == user.Id)
                .Join(_context.Roles, ur => ur.RoleId, r => r.Id,
                    (ur, r) => new { Kind = 0, Type = (string?)null, Value = r.Name })
                .Concat(_context.UserClaims
                    .Where(c => c.UserId == user.Id)
                    .Select(c => new { Kind = 1, Type = (string?)c.ClaimType, Value = (string?)c.ClaimValue }))
                .ToListAsync();

            var roles = rows.Where(r => r.Kind == 0 && r.Value is not null)
                .Select(r => r.Value!).ToList();
            var claims = rows.Where(r => r.Kind == 1 && r.Type is not null)
                .Select(r => new Claim(r.Type!, r.Value ?? string.Empty)).ToList();
            return (roles, claims);
        }

        private JwtSecurityToken CreateJwtToken(AppUser user, List<string> roles, List<Claim> userClaims)
        {
            var roleClaims = new List<Claim>();

            foreach (var role in roles)
                roleClaims.Add(new Claim(ClaimTypes.Role, role));

            var claims = new[]
            {
                new Claim("username", user.UserName),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
                new Claim(JwtRegisteredClaimNames.Email, user.Email),
                new Claim("uid", user.Id),
                // Lets the SignalR hub recognise a session minted before a
                // password change rotated the stamp, and drop it.
                new Claim("sst", user.SecurityStamp ?? string.Empty)
            }
            .Union(userClaims)
            .Union(roleClaims);

            var symmetricSecurityKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_jwt.Key));
            var signingCredentials = new SigningCredentials(symmetricSecurityKey, SecurityAlgorithms.HmacSha256);

            var jwtSecurityToken = new JwtSecurityToken(
                issuer: _jwt.Issuer,
                audience: _jwt.Audience,
                claims: claims,
                expires: DateTime.UtcNow.AddMinutes(_jwt.DurationInMinutes),
                signingCredentials: signingCredentials);

            return jwtSecurityToken;
        }

        // Name#tag with both halves present: "#1234" contains a hash and the tag is
        // long enough, but the name in front is empty, so the account would have no
        // Riot name at all. Shared by registration, add-admin and the profile page,
        // so the rule cannot drift between them.
        // Riot's own rules: a 3-16 character name (spaces inside are normal,
        // "Dark Knight") and a 3-5 character alphanumeric tag. Returns the
        // canonical form, trimmed around the #, or null when invalid — storing
        // one canonical spelling is what makes the duplicate check and team
        // invites by Riot ID agree with each other.
        public static string? NormalizeRiotId(string? riotId)
        {
            if (string.IsNullOrWhiteSpace(riotId)) return null;
            var parts = riotId.Split('#');
            if (parts.Length != 2) return null;

            var name = parts[0].Trim();
            var tag = parts[1].Trim();
            if (name.Length is < 3 or > 16) return null;
            if (tag.Length is < 3 or > 5 || !tag.All(char.IsAsciiLetterOrDigit)) return null;

            return $"{name}#{tag}";
        }

        internal static bool IsValidRiotId(string? riotId) => NormalizeRiotId(riotId) is not null;

        // Only the hash is stored: a database leak then hands out nothing that can be
        // presented as a cookie. The plain token exists in the response and nowhere else.
        // Internal so the profile service can recognise the current session's token
        // when a password change revokes every other one.
        internal static string HashToken(string token) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

        private static (string PlainToken, RefreshTokenModel Stored) GenerateRefreshToken()
        {
            var plainToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
            return (plainToken, new RefreshTokenModel
            {
                Token = HashToken(plainToken),
                ExpiresOn = DateTime.UtcNow.AddDays(7),
                CreatedOn = DateTime.UtcNow
            });
        }

        // Tokens are not auto-included (see AppUserConfiguration), so a flow
        // that reads or rewrites the collection loads it first. Loading an
        // already-loaded collection is a no-op.
        private async Task LoadRefreshTokensAsync(AppUser user)
        {
            var entry = _context.Entry(user);
            if (entry.Collection(u => u.RefreshTokens).IsLoaded)
                return;
            // The Include below only reaches this instance through change-
            // tracker fixup, so a detached (AsNoTracking) user would stay
            // silently empty. Fail loudly instead of letting a caller
            // Clear() or trim a collection that was never loaded.
            if (entry.State == EntityState.Detached)
                throw new InvalidOperationException(
                    "LoadRefreshTokensAsync needs a tracked user; an AsNoTracking instance would never be populated.");
            // Not Collection().LoadAsync(): with auto-include off, EF refuses
            // to project an owned collection without its owner. Querying the
            // owner with Include fixup-populates this tracked instance.
            await _context.Users
                .Include(u => u.RefreshTokens)
                .SingleAsync(u => u.Id == user.Id);
            if (!entry.Collection(u => u.RefreshTokens).IsLoaded)
                throw new InvalidOperationException(
                    "Refresh tokens did not load onto the tracked user instance.");
        }

        // Bounds on the collection, enforced whenever a session is issued.
        // Without them a login/refresh loop stacked rows for the tokens'
        // full seven days, and every user query paid for all of them.
        private const int MaxActiveRefreshTokens = 10;
        private const int MaxRevokedRefreshTokens = 20;
        private static readonly TimeSpan RevokedTokenRetention = TimeSpan.FromHours(24);

        // Expired rows are dead weight. Revoked-but-unexpired ones stay for
        // reuse detection, but only the newest few and only for a day: a
        // stolen cookie presented after that reads as unknown instead of
        // killing every session, which is the price of a bounded table.
        // Active rows beyond the cap are the oldest sessions; deleting one
        // signs that device out, and its cookie later reads as unknown,
        // never as theft. The token just issued is the newest, so rotation
        // and its grace window are never trimmed away.
        private static void TrimRefreshTokens(AppUser user)
        {
            var now = DateTime.UtcNow;
            user.RefreshTokens.RemoveAll(t => t.IsExpired);

            var excessActive = user.RefreshTokens
                .Where(t => t.IsActive)
                .OrderByDescending(t => t.CreatedOn)
                .Skip(MaxActiveRefreshTokens)
                .ToList();
            foreach (var token in excessActive)
                user.RefreshTokens.Remove(token);

            var excessRevoked = user.RefreshTokens
                .Where(t => t.RevokedOn is not null)
                .OrderByDescending(t => t.RevokedOn)
                .Skip(MaxRevokedRefreshTokens)
                .Concat(user.RefreshTokens
                    .Where(t => t.RevokedOn is not null && t.RevokedOn < now - RevokedTokenRetention))
                .Distinct()
                .ToList();
            foreach (var token in excessRevoked)
                user.RefreshTokens.Remove(token);
        }

        // One place issues the session: the JWT plus a refresh token of its own. Every
        // login gets a fresh token instead of sharing the account's one active token
        // across devices, so revoking one session leaves the others alone and reuse of
        // a rotated token can be told apart from a second device signing in.
        private async Task<(string Token, DateTime ExpiresOn, string RefreshToken, DateTime RefreshTokenExpiration, string? Role, bool IsAdmin)> CreateSessionAsync(AppUser user)
        {
            var (roles, claims) = await LoadRolesAndClaimsAsync(user);
            var jwtSecurityToken = CreateJwtToken(user, roles, claims);

            // The caps below need the existing rows; tokens are not
            // auto-included, and login/register load the user without them.
            await LoadRefreshTokensAsync(user);
            var (plainToken, newRefreshToken) = GenerateRefreshToken();
            user.RefreshTokens.Add(newRefreshToken);
            TrimRefreshTokens(user);
            // Direct save, not _userManager.UpdateAsync: only owned token
            // rows (and, on login, the reset failed count) change.
            // UpdateAsync re-validated username/email with two queries and
            // rewrote + locked the user row on every session issue. The
            // security stamp is deliberately untouched here.
            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException)
            {
                throw new ConflictException("Could not save the new session.");
            }

            return (new JwtSecurityTokenHandler().WriteToken(jwtSecurityToken), jwtSecurityToken.ValidTo, plainToken, newRefreshToken.ExpiresOn, roles.FirstOrDefault(), roles.Contains("Admin"));
        }
    }
}