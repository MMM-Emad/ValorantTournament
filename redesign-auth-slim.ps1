# redesign-auth-slim.ps1
# Removes email verification (no OTP at register, no verify screen) and
# removes inviting by email (Riot ID + join code only).
# Base: e57ba80. Run from anywhere inside the repo.
# ASCII only, CRLF, no BOM, idempotent, backups under %TEMP%.

param([string]$Root = "")

$ErrorActionPreference = "Stop"

function Find-RepoRoot([string]$start) {
    $dir = $null
    if ($start) {
        if (-not (Test-Path $start)) { return $null }
        $dir = (Resolve-Path $start).Path
    } else {
        $dir = (Get-Location).Path
    }
    while ($dir) {
        if ((Test-Path (Join-Path $dir "ValorantTournament.slnx")) -and (Test-Path (Join-Path $dir "client"))) {
            return $dir
        }
        $parent = Split-Path $dir -Parent
        if (-not $parent -or $parent -eq $dir) { break }
        $dir = $parent
    }
    return $null
}

$root = Find-RepoRoot $Root
if (-not $root) {
    Write-Host "Could not find the repo root (looked for ValorantTournament.slnx + client)." -ForegroundColor Red
    exit 1
}

Write-Host "Repo: $root"
$stamp = Get-Date -Format "yyyyMMdd-HHmmss"
$tempDir = $env:TEMP
if (-not $tempDir) { $tempDir = [System.IO.Path]::GetTempPath() }
$backupRoot = Join-Path $tempDir ("valorant-auth-slim-" + $stamp)
New-Item -ItemType Directory -Path $backupRoot -Force | Out-Null
Write-Host "Backups: $backupRoot"

function Backup-File([string]$fullPath) {
    $rel = $fullPath.Substring($root.Length).TrimStart('\', '/')
    $dest = Join-Path $backupRoot $rel
    $dir = Split-Path $dest -Parent
    if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
    Copy-Item -LiteralPath $fullPath -Destination $dest -Force
}

function Read-Doc([string]$path) {
    $bytes = [System.IO.File]::ReadAllBytes($path)
    $hasBom = ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF)
    $offset = 0
    if ($hasBom) { $offset = 3 }
    $raw = [System.Text.Encoding]::UTF8.GetString($bytes, $offset, $bytes.Length - $offset)
    $eol = "LF"
    if ($raw.Contains("`r`n")) { $eol = "CRLF" }
    return [pscustomobject]@{
        Text = $raw.Replace("`r`n", "`n")
        Bom  = $hasBom
        Eol  = $eol
    }
}

function Write-Doc([string]$path, $doc) {
    $text = $doc.Text
    if ($doc.Eol -eq "CRLF") { $text = $text.Replace("`n", "`r`n") }
    $enc = New-Object System.Text.UTF8Encoding($doc.Bom)
    [System.IO.File]::WriteAllText($path, $text, $enc)
}

function To-Lf([string]$text) {
    return $text.Replace("`r`n", "`n")
}

# ---------------------------------------------------------------------------
# Labelled edits: one per change.
# ---------------------------------------------------------------------------
$edits = @(

# ===== 1. Backend: auth controller =====
@{ Label = 'B01 AuthController: drop the EmailVerificationDTOs using'
   Path  = 'ValorantTournament.API/Controllers/AuthController.cs'
   Old   = @'
using ValorantTournament.Application.DTOs.AuthDTOs.ChangePasswordDTOs;
using ValorantTournament.Application.DTOs.AuthDTOs.EmailVerificationDTOs;
using ValorantTournament.Application.DTOs.AuthDTOs.LoginDTOs;
'@
   New   = @'
using ValorantTournament.Application.DTOs.AuthDTOs.ChangePasswordDTOs;
using ValorantTournament.Application.DTOs.AuthDTOs.LoginDTOs;
'@ }

@{ Label = 'B02 AuthController: register sets the refresh cookie'
   Path  = 'ValorantTournament.API/Controllers/AuthController.cs'
   Old   = @'
            if (!result.IsRegistered)
            {
                response = ApiResponse.BadRequest(new List<string> { result.Message }, HttpStatusCode.BadRequest);
                return BadRequest(response);
            }

            response = ApiResponse.Success(result, "Registered successfully", HttpStatusCode.OK);
'@
   New   = @'
            if (!result.IsRegistered)
            {
                response = ApiResponse.BadRequest(new List<string> { result.Message }, HttpStatusCode.BadRequest);
                return BadRequest(response);
            }

            // Registering signs the player in, so it hands out the same refresh cookie login does.
            if (!string.IsNullOrEmpty(result.RefreshToken))
            {
                SetRefreshTokenInCookie(result.RefreshToken, result.RefreshTokenExpiration);
            }

            response = ApiResponse.Success(result, "Registered successfully", HttpStatusCode.OK);
'@ }

@{ Label = 'B03 AuthController: refresh-token no longer checks IsVerified'
   Path  = 'ValorantTournament.API/Controllers/AuthController.cs'
   Old   = @'
            if (!result.IsVerified)
            {
                response = ApiResponse.Unauthorized(new List<string> { result.Message }, HttpStatusCode.Unauthorized);
                return Unauthorized(response);
            }

            if (!string.IsNullOrEmpty(result.RefreshToken))
'@
   New   = @'
            if (!string.IsNullOrEmpty(result.RefreshToken))
'@ }

@{ Label = 'B04 AuthController: remove the send-otp and verify-otp endpoints'
   Path  = 'ValorantTournament.API/Controllers/AuthController.cs'
   Old   = @'
        [HttpPost("send-otp")]
        public async Task<IActionResult> ResendOtp([FromBody] ResendOtpDTO resendOtpDTO)
        {
            var response = new ApiResponse();
            var result = await _authService.SendOTPAsync(resendOtpDTO);
            if (!result.IsSuccess)
            {
                response = ApiResponse.BadRequest(new List<string> { result.Message }, HttpStatusCode.BadRequest);
                return BadRequest(response);
            }
            response = ApiResponse.Success(result, "OTP sent successfully", HttpStatusCode.OK);
            return Ok(response);
        }

        [HttpPost("verify-otp")]
        public async Task<IActionResult> VerifyOtp([FromBody] OTPVerificationDTO verifyOtpDTO)
        {
            var response = new ApiResponse();
            var result = await _authService.VerifyOTPAsync(verifyOtpDTO);
            if (!result.IsVerified)
            {
                response = ApiResponse.BadRequest(new List<string> { result.Message }, HttpStatusCode.BadRequest);
                return BadRequest(response);
            }
            response = ApiResponse.Success(result, "OTP verified successfully", HttpStatusCode.OK);
            return Ok(response);
        }

        [HttpPost("forget-password")]
'@
   New   = @'
        [HttpPost("forget-password")]
'@ }

# ===== 2. Backend: auth service interface =====
@{ Label = 'B05 IAuthService: drop the EmailVerificationDTOs using'
   Path  = 'ValorantTournament.Application/Interfaces/AuthenticationInterfaces/IAuthService.cs'
   Old   = @'
using ValorantTournament.Application.DTOs.AuthDTOs.ChangePasswordDTOs;
using ValorantTournament.Application.DTOs.AuthDTOs.EmailVerificationDTOs;
using ValorantTournament.Application.DTOs.AuthDTOs.LoginDTOs;
'@
   New   = @'
using ValorantTournament.Application.DTOs.AuthDTOs.ChangePasswordDTOs;
using ValorantTournament.Application.DTOs.AuthDTOs.LoginDTOs;
'@ }

@{ Label = 'B06 IAuthService: remove SendOTPAsync and VerifyOTPAsync'
   Path  = 'ValorantTournament.Application/Interfaces/AuthenticationInterfaces/IAuthService.cs'
   Old   = @'
        Task<bool> RevokeTokenAsync(string token);
        Task<SendOtpResponseDTO> SendOTPAsync(ResendOtpDTO resendOtpDTO);
        Task<OTPVerificationResponseDTO> VerifyOTPAsync(OTPVerificationDTO otpVerificationDTO);
        Task<LoginResponseDTO> LoginWithRefreshTokenAsync(string token);
'@
   New   = @'
        Task<bool> RevokeTokenAsync(string token);
        Task<LoginResponseDTO> LoginWithRefreshTokenAsync(string token);
'@ }

# ===== 3. Backend: auth DTOs =====
@{ Label = 'B07 RegisterResponseDTO: carry the session like LoginResponseDTO'
   Path  = 'ValorantTournament.Application/DTOs/AuthDTOs/RegisterDTOs/RegisterResponseDTO.cs'
   Old   = @'
    public class RegisterResponseDTO
    {
        public string Message { get; set; }
        public string Email { get; set; }
        public string Role { get; set; }
        [JsonIgnore]
        public bool IsRegistered { get; set; } = false;
    }
'@
   New   = @'
    public class RegisterResponseDTO
    {
        public string Message { get; set; }
        public string Id { get; set; }
        public string UserName { get; set; }
        public string Email { get; set; }
        public string Role { get; set; }
        public bool IsAuthenticated { get; set; } = false;
        public string Token { get; set; }
        public DateTime ExpiresOn { get; set; }

        [JsonIgnore]
        public string? RefreshToken { get; set; }
        public DateTime RefreshTokenExpiration { get; set; }

        [JsonIgnore]
        public bool IsRegistered { get; set; } = false;
    }
'@ }

@{ Label = 'B08 LoginResponseDTO: remove IsVerified'
   Path  = 'ValorantTournament.Application/DTOs/AuthDTOs/LoginDTOs/LoginResponseDTO.cs'
   Old   = @'
        public bool IsAuthenticated { get; set; } = false;
        public bool IsVerified { get; set; } = false;
        public string Email { get; set; }
'@
   New   = @'
        public bool IsAuthenticated { get; set; } = false;
        public string Email { get; set; }
'@ }

# ===== 4. Backend: AuthService =====
@{ Label = 'B09 AuthService: drop the EmailVerificationDTOs using'
   Path  = 'ValorantTournament.Infrastructure/Services/AuthenticationServices/AuthService.cs'
   Old   = @'
using ValorantTournament.Application.DTOs.AuthDTOs.ChangePasswordDTOs;
using ValorantTournament.Application.DTOs.AuthDTOs.EmailVerificationDTOs;
using ValorantTournament.Application.DTOs.AuthDTOs.LoginDTOs;
'@
   New   = @'
using ValorantTournament.Application.DTOs.AuthDTOs.ChangePasswordDTOs;
using ValorantTournament.Application.DTOs.AuthDTOs.LoginDTOs;
'@ }

@{ Label = 'B10 AuthService: new accounts are created confirmed'
   Path  = 'ValorantTournament.Infrastructure/Services/AuthenticationServices/AuthService.cs'
   Old   = @'
            var user = new AppUser
            {
                UserName = registerDTO.UserName,
                DiscordId = registerDTO.DiscordId,
                RiotId = registerDTO.RiotId,
                Email = registerDTO.Email,
                CreatedAt = DateTime.UtcNow,
                Password = registerDTO.Password
            };
'@
   New   = @'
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
'@ }

@{ Label = 'B11 AuthService: register signs the player in instead of sending an OTP'
   Path  = 'ValorantTournament.Infrastructure/Services/AuthenticationServices/AuthService.cs'
   Old   = @'
            await _userManager.AddToRoleAsync(user, "Player");

            try
            {
                await SendOTPtoEmailAsync(user.Email, OtpPurpose.EmailVerification);
            }
            catch (Exception ex)
            {
                return new RegisterResponseDTO { Message = $"An error occurred while registering the patient: {ex.Message}" };
            }

            await _context.SaveChangesAsync();

            return new RegisterResponseDTO
            {
                Email = user.Email,
                Role = "Player",
                Message = "User registered successfully!",
                IsRegistered = true
            };
'@
   New   = @'
            await _userManager.AddToRoleAsync(user, "Player");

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
'@ }

@{ Label = 'B12 AuthService: login stops gating on EmailConfirmed'
   Path  = 'ValorantTournament.Infrastructure/Services/AuthenticationServices/AuthService.cs'
   Old   = @'
            if (!user.EmailConfirmed)
            {
                await SendOTPtoEmailAsync(user.Email, OtpPurpose.EmailVerification);
                throw new ForbiddenException("Email is not verified. Please verify your email before logging in.");
            }

            var jwtSecurityToken = await CreateJwtToken(user);
            var role = await _userManager.GetRolesAsync(user);

            loginResponse.Message = "Logged successfully!";
            loginResponse.Id = user.Id;
            loginResponse.Email = user.Email;
            loginResponse.UserName = user.UserName;
            loginResponse.IsAuthenticated = true;
            loginResponse.IsVerified = true;
            loginResponse.Token = new JwtSecurityTokenHandler().WriteToken(jwtSecurityToken);
            loginResponse.ExpiresOn = jwtSecurityToken.ValidTo;
            loginResponse.Role = role.FirstOrDefault();

            if (user.RefreshTokens.Any(t => t.IsActive))
            {
                var activeRefreshToken = user.RefreshTokens.FirstOrDefault(t => t.IsActive);
                loginResponse.RefreshToken = activeRefreshToken.Token;
                loginResponse.RefreshTokenExpiration = activeRefreshToken.ExpiresOn;
            }
            else
            {
                var refreshToken = GenerateRefreshToken();
                loginResponse.RefreshToken = refreshToken.Token;
                loginResponse.RefreshTokenExpiration = refreshToken.ExpiresOn;
                user.RefreshTokens.Add(refreshToken);
                await _userManager.UpdateAsync(user);
            }

            return loginResponse;
'@
   New   = @'
            var role = await _userManager.GetRolesAsync(user);
            var session = await CreateSessionAsync(user);

            loginResponse.Message = "Logged successfully!";
            loginResponse.Id = user.Id;
            loginResponse.Email = user.Email;
            loginResponse.UserName = user.UserName;
            loginResponse.IsAuthenticated = true;
            loginResponse.Token = session.Token;
            loginResponse.ExpiresOn = session.ExpiresOn;
            loginResponse.Role = role.FirstOrDefault();
            loginResponse.RefreshToken = session.RefreshToken;
            loginResponse.RefreshTokenExpiration = session.RefreshTokenExpiration;

            return loginResponse;
'@ }

@{ Label = 'B13 AuthService: refresh login no longer reports IsVerified'
   Path  = 'ValorantTournament.Infrastructure/Services/AuthenticationServices/AuthService.cs'
   Old   = @'
            loginResponse.IsAuthenticated = true;
            loginResponse.IsVerified = user.EmailConfirmed;
            loginResponse.Token = new JwtSecurityTokenHandler().WriteToken(jwtToken);
'@
   New   = @'
            loginResponse.IsAuthenticated = true;
            loginResponse.Token = new JwtSecurityTokenHandler().WriteToken(jwtToken);
'@ }

@{ Label = 'B14 AuthService: password reset uses the reset-only OTP helper'
   Path  = 'ValorantTournament.Infrastructure/Services/AuthenticationServices/AuthService.cs'
   Old   = @'
            try
            {
                await SendOTPtoEmailAsync(user.Email, OtpPurpose.PasswordReset);
            }
'@
   New   = @'
            try
            {
                await SendPasswordResetOtpAsync(user.Email);
            }
'@ }

@{ Label = 'B15 AuthService: AddAdmin no longer sends a verification email'
   Path  = 'ValorantTournament.Infrastructure/Services/AuthenticationServices/AuthService.cs'
   Old   = @'
            try
            {
                await SendOTPtoEmailAsync(user.Email, OtpPurpose.EmailVerification);
            }
            catch (Exception ex)
            {
                return new AddAdminResponseDTO { Message = $"An error occurred while adding the admin: {ex.Message}" };
            }

            await _userManager.AddToRoleAsync(user, "Admin");
'@
   New   = @'
            await _userManager.AddToRoleAsync(user, "Admin");
'@ }

@{ Label = 'B16 AuthService: the new admin account is created confirmed'
   Path  = 'ValorantTournament.Infrastructure/Services/AuthenticationServices/AuthService.cs'
   Old   = @'
                Email = addAdminDTO.Email,
                CreatedAt = DateTime.UtcNow,
                RiotId = addAdminDTO.RiotId,
'@
   New   = @'
                Email = addAdminDTO.Email,
                CreatedAt = DateTime.UtcNow,
                EmailConfirmed = true,
                RiotId = addAdminDTO.RiotId,
'@ }

@{ Label = 'B17 AuthService: delete SendOTPAsync and VerifyOTPAsync'
   Path  = 'ValorantTournament.Infrastructure/Services/AuthenticationServices/AuthService.cs'
   Old   = @'
        public async Task<SendOtpResponseDTO> SendOTPAsync(ResendOtpDTO resendOtpDTO)
        {
            var response = new SendOtpResponseDTO();
            var user = await _userManager.FindByEmailAsync(resendOtpDTO.Email);
            if (user == null)
            {
                response.IsSuccess = false;
                response.Message = "User not found.";
                return response;
            }

            try
            {
                await SendOTPtoEmailAsync(user.Email, OtpPurpose.EmailVerification);
            }
            catch (Exception ex)
            {
                response.IsSuccess = false;
                response.Message = $"Failed to send OTP: {ex.Message}";
                return response;
            }

            response.IsSuccess = true;
            response.Message = "OTP sent successfully.";
            return response;
        }

        public async Task<OTPVerificationResponseDTO> VerifyOTPAsync(OTPVerificationDTO otpVerificationDTO)
        {
            var response = new OTPVerificationResponseDTO();
            var user = await _userManager.FindByEmailAsync(otpVerificationDTO.Email);
            if (user == null)
            {
                response.Message = "User not found.";
                return response;
            }

            var isValid = _OTPService.ValidateOtp(otpVerificationDTO.Email, otpVerificationDTO.OTP);
            if (!isValid)
            {
                response.Message = "Invalid or expired OTP.";
                return response;
            }

            response.IsVerified = true;
            response.Message = "OTP verified successfully.";

            user.EmailConfirmed = true;
            await _userManager.UpdateAsync(user);
            await _context.SaveChangesAsync();

            return response;
        }

        private async Task<JwtSecurityToken> CreateJwtToken(AppUser user)
'@
   New   = @'
        private async Task<JwtSecurityToken> CreateJwtToken(AppUser user)
'@ }

@{ Label = 'B18 AuthService: reset-only OTP helper plus one shared session builder'
   Path  = 'ValorantTournament.Infrastructure/Services/AuthenticationServices/AuthService.cs'
   Old   = @'
        private async Task SendOTPtoEmailAsync(string email, OtpPurpose purpose)
        {
            var otp = _OTPService.GenerateAndStoreOtp(email);
            var (subject, htmlBody) = EmailTemplates.Otp(purpose, otp);

            await _emailService.SendEmailAsync(email, subject, htmlBody);
        }
'@
   New   = @'
        private async Task SendPasswordResetOtpAsync(string email)
        {
            var otp = _OTPService.GenerateAndStoreOtp(email);
            var (subject, htmlBody) = EmailTemplates.PasswordResetOtp(otp);

            await _emailService.SendEmailAsync(email, subject, htmlBody);
        }

        // One place issues the session: the JWT plus the refresh token, reusing the
        // active refresh token when the user already has one.
        private async Task<(string Token, DateTime ExpiresOn, string RefreshToken, DateTime RefreshTokenExpiration)> CreateSessionAsync(AppUser user)
        {
            var jwtSecurityToken = await CreateJwtToken(user);

            string refreshToken;
            DateTime refreshTokenExpiration;

            var activeRefreshToken = user.RefreshTokens.FirstOrDefault(t => t.IsActive);

            if (activeRefreshToken is not null)
            {
                refreshToken = activeRefreshToken.Token;
                refreshTokenExpiration = activeRefreshToken.ExpiresOn;
            }
            else
            {
                var newRefreshToken = GenerateRefreshToken();
                refreshToken = newRefreshToken.Token;
                refreshTokenExpiration = newRefreshToken.ExpiresOn;
                user.RefreshTokens.Add(newRefreshToken);
                await _userManager.UpdateAsync(user);
            }

            return (new JwtSecurityTokenHandler().WriteToken(jwtSecurityToken), jwtSecurityToken.ValidTo, refreshToken, refreshTokenExpiration);
        }
'@ }

# ===== 5. Backend: reset-only email template =====
@{ Label = 'B19 EmailTemplates: keep only the password reset code mail'
   Path  = 'ValorantTournament.Infrastructure/Services/EmailVerficationServices/EmailTemplates.cs'
   Old   = @'
    public enum OtpPurpose
    {
        EmailVerification,
        PasswordReset
    }

    public static class EmailTemplates
    {
        public static (string Subject, string Html) Otp(OtpPurpose purpose, string otp, int expiresInMinutes = 10)
        {
            var isReset = purpose == OtpPurpose.PasswordReset;

            var subject = isReset ? "Reset your password" : "Verify your email";

            var heading = isReset
                ? "Reset your password"
                : "Verify your email";

            var intro = isReset
                ? "We received a request to reset your password. Enter this code to choose a new one."
                : "Welcome to the tournament. Enter this code to confirm your email address and activate your account.";

            var outro = isReset
                ? "If you didn't ask for a password reset, you can ignore this email. Your password stays the same."
                : "If you didn't create an account, you can ignore this email. Nobody can sign in with your address until this code is used.";

            var preheader = isReset
                ? $"Your reset code is {otp}. It expires in {expiresInMinutes} minutes."
                : $"Your code is {otp}. It expires in {expiresInMinutes} minutes.";
'@
   New   = @'
    public static class EmailTemplates
    {
        // The only code email left is the password reset one.
        public static (string Subject, string Html) PasswordResetOtp(string otp, int expiresInMinutes = 10)
        {
            var subject = "Reset your password";

            var heading = "Reset your password";

            var intro = "We received a request to reset your password. Enter this code to choose a new one.";

            var outro = "If you didn't ask for a password reset, you can ignore this email. Your password stays the same.";

            var preheader = $"Your reset code is {otp}. It expires in {expiresInMinutes} minutes.";
'@ }

# ===== 6. Backend: invites by Riot ID only =====
@{ Label = 'B20 TeamService: drop the email service and FrontendUrl dependencies'
   Path  = 'ValorantTournament.Infrastructure/Services/EntitiesServices/TeamService.cs'
   Old   = @'
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using ValorantTournament.Application.DTOs.TeamDTOs;
using ValorantTournament.Application.Interfaces.EmailVerficaionInterfaces;
using ValorantTournament.Application.Interfaces.EntitiesInterfaces;
'@
   New   = @'
using Microsoft.EntityFrameworkCore;
using ValorantTournament.Application.DTOs.TeamDTOs;
using ValorantTournament.Application.Interfaces.EntitiesInterfaces;
'@ }

@{ Label = 'B21 TeamService: constructor keeps only the DbContext'
   Path  = 'ValorantTournament.Infrastructure/Services/EntitiesServices/TeamService.cs'
   Old   = @'
        private readonly AppDbContext _context;
        private readonly IEmailService _emailService;
        private readonly string _frontendUrl;

        public TeamService(AppDbContext context, IEmailService emailService, IConfiguration configuration)
        {
            _context = context;
            _emailService = emailService;
            _frontendUrl = (configuration["FrontendUrl"] ?? "http://localhost:5173").TrimEnd('/');
        }
'@
   New   = @'
        private readonly AppDbContext _context;

        public TeamService(AppDbContext context)
        {
            _context = context;
        }
'@ }

@{ Label = 'B22 TeamService: InviteAsync is Riot ID only'
   Path  = 'ValorantTournament.Infrastructure/Services/EntitiesServices/TeamService.cs'
   Old   = @'
            var email = (createInviteDTO.Email ?? string.Empty).Trim().ToLowerInvariant();
            var riotId = (createInviteDTO.RiotId ?? string.Empty).Trim();

            if (email.Length == 0 && riotId.Length == 0)
                return new InviteResponseDTO { Message = "Enter an email or a Riot ID!" };

            if (email.Length > 0 && !IsValidEmail(email))
                return new InviteResponseDTO { Message = "Enter a valid email address!" };

            var slotsLeft = await InviteSlotsLeftAsync(team);

            if (slotsLeft <= 0)
                return new InviteResponseDTO
                {
                    Message = $"You have used all {MaxTeamSize - team.Members.Count} invite slots. Cancel a pending invite to send another one!"
                };

            AppUser? invited;

            if (email.Length > 0)
            {
                invited = await _context.Users.FirstOrDefaultAsync(u => u.Email != null && u.Email.ToLower() == email);
            }
            else
            {
                invited = await _context.Users.FirstOrDefaultAsync(u => u.RiotId == riotId);

                if (invited is null)
                    return new InviteResponseDTO { Message = "No player with this Riot ID. Invite them by email instead!" };

                email = (invited.Email ?? string.Empty).Trim().ToLowerInvariant();
            }

            if (invited is not null)
            {
                if (invited.Id == userId)
                    return new InviteResponseDTO { Message = "You are already on this team!" };

                if (team.Members.Any(m => m.UserId == invited.Id))
                    return new InviteResponseDTO { Message = "This player is already on your team!" };

                if (await _context.TeamMembers.AnyAsync(m => m.TournamentId == team.TournamentId && m.UserId == invited.Id))
                    return new InviteResponseDTO { Message = "This player is already in a team for this tournament!" };
            }

            var now = DateTime.UtcNow;

            var duplicate = await _context.TeamInvites.FirstOrDefaultAsync(i => i.TeamId == team.Id
                && i.Status == InviteStatus.Pending
                && i.ExpiresAt > now
                && ((invited != null && i.InvitedUserId == invited.Id)
                    || (i.InvitedUserId == null && email.Length > 0 && i.InvitedEmail == email)));

            if (duplicate is not null)
                return new InviteResponseDTO { Message = "This player already has a pending invite from you!" };

            var invite = new TeamInvite
            {
                TeamId = team.Id,
                InvitedUserId = invited?.Id,
                InvitedEmail = email.Length > 0 ? email : null,
                InvitedRiotId = invited?.RiotId ?? (riotId.Length > 0 ? riotId : null),
                Token = Guid.NewGuid().ToString("N"),
                Status = InviteStatus.Pending,
                CreatedAt = now,
                ExpiresAt = now.AddDays(InviteLifetimeDays)
            };

            _context.TeamInvites.Add(invite);
            await _context.SaveChangesAsync();

            if (email.Length > 0)
                await TrySendInviteEmailAsync(invite, team, email, invited is null);

            return new InviteResponseDTO
            {
                IsSuccess = true,
                Message = invited is null
                    ? $"Invite sent to {email}. It will be waiting for them once they sign up with that address."
                    : "Invite sent successfully",
                Invite = ToDTO(invite, team, invited?.UserName ?? string.Empty)
            };
'@
   New   = @'
            var riotId = (createInviteDTO.RiotId ?? string.Empty).Trim();

            if (riotId.Length == 0)
                return new InviteResponseDTO { Message = "Enter the player's Riot ID!" };

            var slotsLeft = await InviteSlotsLeftAsync(team);

            if (slotsLeft <= 0)
                return new InviteResponseDTO
                {
                    Message = $"You have used all {MaxTeamSize - team.Members.Count} invite slots. Cancel a pending invite to send another one!"
                };

            // Riot ID only, so the invited player already has an account.
            var invited = await _context.Users.FirstOrDefaultAsync(u => u.RiotId == riotId);

            if (invited is null)
                return new InviteResponseDTO { Message = "No player with this Riot ID. They need an account here first, or share the team join code." };

            if (invited.Id == userId)
                return new InviteResponseDTO { Message = "You are already on this team!" };

            if (team.Members.Any(m => m.UserId == invited.Id))
                return new InviteResponseDTO { Message = "This player is already on your team!" };

            if (await _context.TeamMembers.AnyAsync(m => m.TournamentId == team.TournamentId && m.UserId == invited.Id))
                return new InviteResponseDTO { Message = "This player is already in a team for this tournament!" };

            var now = DateTime.UtcNow;

            var duplicate = await _context.TeamInvites.FirstOrDefaultAsync(i => i.TeamId == team.Id
                && i.Status == InviteStatus.Pending
                && i.ExpiresAt > now
                && i.InvitedUserId == invited.Id);

            if (duplicate is not null)
                return new InviteResponseDTO { Message = "This player already has a pending invite from you!" };

            var invite = new TeamInvite
            {
                TeamId = team.Id,
                InvitedUserId = invited.Id,
                InvitedRiotId = invited.RiotId,
                Token = Guid.NewGuid().ToString("N"),
                Status = InviteStatus.Pending,
                CreatedAt = now,
                ExpiresAt = now.AddDays(InviteLifetimeDays)
            };

            _context.TeamInvites.Add(invite);
            await _context.SaveChangesAsync();

            return new InviteResponseDTO
            {
                IsSuccess = true,
                Message = "Invite sent successfully",
                Invite = ToDTO(invite, team, invited.UserName ?? string.Empty)
            };
'@ }

@{ Label = 'B23 TeamService: my invites match on the invited account only'
   Path  = 'ValorantTournament.Infrastructure/Services/EntitiesServices/TeamService.cs'
   Old   = @'
            var me = await _context.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId);
            var email = (me?.Email ?? string.Empty).Trim().ToLowerInvariant();
            var now = DateTime.UtcNow;

            var invites = await _context.TeamInvites
                .AsNoTracking()
                .Include(i => i.Team)
                .ThenInclude(t => t.Tournament)
                .Where(i => i.Status == InviteStatus.Pending
                            && i.ExpiresAt > now
                            && (i.InvitedUserId == userId
                                || (i.InvitedUserId == null && email.Length > 0 && i.InvitedEmail == email)))
                .OrderByDescending(i => i.CreatedAt)
                .ToListAsync();
'@
   New   = @'
            var now = DateTime.UtcNow;

            // Every invite names an account now, so the user id is the only match.
            var invites = await _context.TeamInvites
                .AsNoTracking()
                .Include(i => i.Team)
                .ThenInclude(t => t.Tournament)
                .Where(i => i.Status == InviteStatus.Pending
                            && i.ExpiresAt > now
                            && i.InvitedUserId == userId)
                .OrderByDescending(i => i.CreatedAt)
                .ToListAsync();
'@ }

@{ Label = 'B24 TeamService: accept-invite ownership check is account based'
   Path  = 'ValorantTournament.Infrastructure/Services/EntitiesServices/TeamService.cs'
   Old   = @'
            if (!await IsInviteForAsync(invite, userId))
                return new InviteResponseDTO { Message = "This invite is not for you!" };

            if (invite.Status != InviteStatus.Pending)
                return new InviteResponseDTO { Message = "This invite is no longer pending!" };

            if (invite.ExpiresAt <= DateTime.UtcNow)
'@
   New   = @'
            if (!IsInviteFor(invite, userId))
                return new InviteResponseDTO { Message = "This invite is not for you!" };

            if (invite.Status != InviteStatus.Pending)
                return new InviteResponseDTO { Message = "This invite is no longer pending!" };

            if (invite.ExpiresAt <= DateTime.UtcNow)
'@ }

@{ Label = 'B25 TeamService: decline-invite ownership check is account based'
   Path  = 'ValorantTournament.Infrastructure/Services/EntitiesServices/TeamService.cs'
   Old   = @'
            if (!await IsInviteForAsync(invite, userId))
                return new InviteResponseDTO { Message = "This invite is not for you!" };

            if (invite.Status != InviteStatus.Pending)
                return new InviteResponseDTO { Message = "This invite is no longer pending!" };

            invite.Status = InviteStatus.Declined;
'@
   New   = @'
            if (!IsInviteFor(invite, userId))
                return new InviteResponseDTO { Message = "This invite is not for you!" };

            if (invite.Status != InviteStatus.Pending)
                return new InviteResponseDTO { Message = "This invite is no longer pending!" };

            invite.Status = InviteStatus.Declined;
'@ }

@{ Label = 'B26 TeamService: delete the email invite sender, the email matcher and the email validator'
   Path  = 'ValorantTournament.Infrastructure/Services/EntitiesServices/TeamService.cs'
   Old   = @'
        private async Task<bool> IsInviteForAsync(TeamInvite invite, string userId)
        {
            if (invite.InvitedUserId == userId)
                return true;

            if (invite.InvitedUserId is not null || string.IsNullOrEmpty(invite.InvitedEmail))
                return false;

            var email = await _context.Users
                .AsNoTracking()
                .Where(u => u.Id == userId)
                .Select(u => u.Email)
                .FirstOrDefaultAsync();

            return email is not null && email.Trim().ToLowerInvariant() == invite.InvitedEmail;
        }

        private async Task TrySendInviteEmailAsync(TeamInvite invite, Team team, string email, bool needsAccount)
        {
            try
            {
                var captain = await _context.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == team.CaptainUserId);
                var captainName = captain?.UserName ?? "The captain";
                var tournamentName = team.Tournament?.Name ?? "the tournament";

                var link = needsAccount
                    ? $"{_frontendUrl}/register?email={Uri.EscapeDataString(email)}&invite={invite.Token}"
                    : $"{_frontendUrl}/team?invite={invite.Token}";

                var action = needsAccount
                    ? "Create your account with this email address and the invite will be waiting for you."
                    : "Open the site, check your invites, and accept or decline.";

                var html = $@"
                            <div style=""font-family:Arial,Helvetica,sans-serif;font-size:15px;line-height:1.6;color:#111"">
                              <p><strong>{System.Net.WebUtility.HtmlEncode(captainName)}</strong> invited you to join
                              <strong>{System.Net.WebUtility.HtmlEncode(team.Name)}</strong>
                              for <strong>{System.Net.WebUtility.HtmlEncode(tournamentName)}</strong>.</p>
                              <p>{action}</p>
                              <p><a href=""{link}"" style=""background:#ff4655;color:#fff;padding:10px 18px;border-radius:6px;text-decoration:none;display:inline-block"">Open the invite</a></p>
                              <p style=""color:#666;font-size:13px"">This invite expires in {InviteLifetimeDays} days.</p>
                            </div>";

                await _emailService.SendEmailAsync(email, $"{team.Name} invited you to {tournamentName}", html);
            }
            catch
            {
                // The invite still stands if the mail fails: it shows up on the site either way.
            }
        }

        private static bool IsValidEmail(string email)
        {
            try
            {
                var addr = new System.Net.Mail.MailAddress(email);
                return addr.Address == email;
            }
            catch
            {
                return false;
            }
        }
'@
   New   = @'
        private static bool IsInviteFor(TeamInvite invite, string userId)
        {
            return invite.InvitedUserId == userId;
        }
'@ }

@{ Label = 'B27 CreateInviteDTO: Riot ID only'
   Path  = 'ValorantTournament.Application/DTOs/TeamDTOs/InviteDTO.cs'
   Old   = @'
    // Either an Email or a RiotId, never both. An email invite works even when
    // nobody has signed up with that address yet; a Riot ID needs an account.
    public class CreateInviteDTO
    {
        [EmailAddress, MaxLength(256)]
        public string? Email { get; set; }

        [MaxLength(50)]
        public string? RiotId { get; set; }
    }
'@
   New   = @'
    // Riot ID only: the invited player must already have an account. Players
    // without one join with the team's join code instead.
    public class CreateInviteDTO
    {
        [MaxLength(50)]
        public string? RiotId { get; set; }
    }
'@ }

@{ Label = 'B28 appsettings: FrontendUrl was only used by the invite email'
   Path  = 'ValorantTournament.API/appsettings.json'
   Old   = @'
  "AllowedHosts": "*",
  "FrontendUrl": "http://localhost:5173"
}
'@
   New   = @'
  "AllowedHosts": "*"
}
'@ }

# ===== 7. Frontend =====
@{ Label = 'F01 types: LoginResponse has no isVerified'
   Path  = 'client/src/types.ts'
   Old   = @'
  isAuthenticated: boolean
  isVerified: boolean
  email: string
'@
   New   = @'
  isAuthenticated: boolean
  email: string
'@ }

@{ Label = 'F02 types: drop the register-only result and the OTP isVerified flag'
   Path  = 'client/src/types.ts'
   Old   = @'
export type RegisterResult = {
  message: string
  email: string
  role: string
}

export type AddAdminRequest = RegisterRequest

export type OtpResult = {
  message: string
  isVerified?: boolean
  isSuccess?: boolean
}
'@
   New   = @'
export type AddAdminRequest = RegisterRequest

export type OtpResult = {
  message: string
  isSuccess?: boolean
}
'@ }

@{ Label = 'F03 api/auth: register signs in, verify calls removed'
   Path  = 'client/src/api/auth.ts'
   Old   = @'
import type {
  AddAdminRequest,
  AuthUser,
  LoginResponse,
  OtpResult,
  RegisterRequest,
  RegisterResult,
  ResetResult,
} from '../types'
'@
   New   = @'
import type {
  AddAdminRequest,
  AuthUser,
  LoginResponse,
  OtpResult,
  RegisterRequest,
  ResetResult,
} from '../types'
'@ }

@{ Label = 'F04 api/auth: one session helper for login and register'
   Path  = 'client/src/api/auth.ts'
   Old   = @'
export async function login(email: string, password: string): Promise<AuthUser> {
  const result = await post<LoginResponse>('/api/auth/login', { email, password })
  if (!result?.token) {
    throw new AuthError(result?.message || 'Login failed.', 400)
  }
  const user: AuthUser = {
    id: result.id,
    userName: result.userName,
    email: result.email,
    role: result.role,
    token: result.token,
    expiresOn: result.expiresOn,
  }
  session.set(user)
  return user
}

export async function register(payload: RegisterRequest): Promise<RegisterResult> {
  return post<RegisterResult>('/api/auth/register', payload)
}

export async function sendOtp(email: string): Promise<OtpResult> {
  return post<OtpResult>('/api/auth/send-otp', { email })
}

export async function verifyOtp(email: string, otp: string): Promise<OtpResult> {
  return post<OtpResult>('/api/auth/verify-otp', { email, otp })
}
'@
   New   = @'
function storeSession(result: LoginResponse): AuthUser {
  if (!result?.token) {
    throw new AuthError(result?.message || 'Sign in failed.', 400)
  }
  const user: AuthUser = {
    id: result.id,
    userName: result.userName,
    email: result.email,
    role: result.role,
    token: result.token,
    expiresOn: result.expiresOn,
  }
  session.set(user)
  return user
}

export async function login(email: string, password: string): Promise<AuthUser> {
  const result = await post<LoginResponse>('/api/auth/login', { email, password })
  return storeSession(result)
}

// Registering signs the player in: the API returns the same session login does.
export async function register(payload: RegisterRequest): Promise<AuthUser> {
  const result = await post<LoginResponse>('/api/auth/register', payload)
  return storeSession(result)
}
'@ }

@{ Label = 'F05 App: remove the verify-email route'
   Path  = 'client/src/App.tsx'
   Old   = @'
import RegisterPage from './pages/RegisterPage'
import VerifyEmailPage from './pages/VerifyEmailPage'
import ForgotPasswordPage from './pages/ForgotPasswordPage'
'@
   New   = @'
import RegisterPage from './pages/RegisterPage'
import ForgotPasswordPage from './pages/ForgotPasswordPage'
'@ }

@{ Label = 'F06 App: remove the verify-email route element'
   Path  = 'client/src/App.tsx'
   Old   = @'
        <Route path="verify-email" element={<VerifyEmailPage />} />
        <Route
          path="forgot-password"
'@
   New   = @'
        <Route
          path="forgot-password"
'@ }

@{ Label = 'F07 RegisterPage: no email prefill from a dead invite link'
   Path  = 'client/src/pages/RegisterPage.tsx'
   Old   = @'
import { Link, useNavigate, useSearchParams } from 'react-router-dom'
'@
   New   = @'
import { Link, useNavigate } from 'react-router-dom'
'@ }

@{ Label = 'F08 RegisterPage: start with an empty email field'
   Path  = 'client/src/pages/RegisterPage.tsx'
   Old   = @'
  const navigate = useNavigate()
  const [searchParams] = useSearchParams()
  const invitedEmail = searchParams.get('email') ?? ''
  const [form, setForm] = useState({
    userName: '',
    discordId: '',
    riotId: '',
    email: invitedEmail,
'@
   New   = @'
  const navigate = useNavigate()
  const [form, setForm] = useState({
    userName: '',
    discordId: '',
    riotId: '',
    email: '',
'@ }

@{ Label = 'F09 RegisterPage: land signed in instead of going to the verify step'
   Path  = 'client/src/pages/RegisterPage.tsx'
   Old   = @'
      await register({
        userName: form.userName.trim(),
        discordId: form.discordId.trim(),
        riotId: form.riotId.trim(),
        email: form.email.trim(),
        password: form.password,
      })
      navigate('/verify-email', {
        state: { email: form.email.trim(), notice: 'Account created. Check your email for the 6 digit code.' },
      })
'@
   New   = @'
      const user = await register({
        userName: form.userName.trim(),
        discordId: form.discordId.trim(),
        riotId: form.riotId.trim(),
        email: form.email.trim(),
        password: form.password,
      })
      navigate(user.role === 'Admin' ? '/admin/maps' : '/', { replace: true })
'@ }

@{ Label = 'F10 LoginPage: no 403 detour to the verify screen'
   Path  = 'client/src/pages/LoginPage.tsx'
   Old   = @'
    } catch (err) {
      if (err instanceof AuthError && err.status === 403) {
        navigate('/verify-email', { state: { email: email.trim(), notice: err.message } })
        return
      }
      setError(err instanceof Error ? err.message : 'Login failed.')
'@
   New   = @'
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Login failed.')
'@ }

@{ Label = 'F11 LoginPage: AuthError is no longer used here'
   Path  = 'client/src/pages/LoginPage.tsx'
   Old   = @'
import { AuthError, login } from '../api/auth'
'@
   New   = @'
import { login } from '../api/auth'
'@ }

@{ Label = 'F12 AdminsPage: the new admin can sign in straight away'
   Path  = 'client/src/pages/admin/AdminsPage.tsx'
   Old   = @'
      setDone(`${result.message} They get a verification email before they can sign in.`)
'@
   New   = @'
      setDone(`${result.message} They can sign in with that password right away.`)
'@ }

@{ Label = 'F13 api/teams: invitePlayer takes a Riot ID'
   Path  = 'client/src/api/teams.ts'
   Old   = @'
export async function invitePlayer(teamId: number, target: { email?: string; riotId?: string }) {
'@
   New   = @'
export async function invitePlayer(teamId: number, target: { riotId: string }) {
'@ }

@{ Label = 'F14 TeamPage: invite by Riot ID only'
   Path  = 'client/src/pages/TeamPage.tsx'
   Old   = @'
                    const value = inviteTarget.trim()
                    if (!value) return
                    const target = value.includes('@') ? { email: value } : { riotId: value }
                    void run(async () => {
                      await invitePlayer(team.id, target)
                      setInviteTarget('')
                    }, target.email ? 'Invite sent to that email.' : 'Invite sent.')
                  }}
                >
                  <div className="min-w-56 flex-1">
                    <Field
                      label="Invite by email or Riot ID"
                      required
                      maxLength={256}
                      placeholder="player@example.com or Player#1234"
                      value={inviteTarget}
                      onChange={(e) => setInviteTarget(e.target.value)}
                    />
                  </div>
'@
   New   = @'
                    const riotId = inviteTarget.trim()
                    if (!riotId) return
                    void run(async () => {
                      await invitePlayer(team.id, { riotId })
                      setInviteTarget('')
                    }, 'Invite sent.')
                  }}
                >
                  <div className="min-w-56 flex-1">
                    <Field
                      label="Invite by Riot ID"
                      required
                      maxLength={50}
                      placeholder="Player#1234"
                      value={inviteTarget}
                      onChange={(e) => setInviteTarget(e.target.value)}
                    />
                  </div>
'@ }

@{ Label = 'F15 TeamPage: invite hint no longer mentions email invites'
   Path  = 'client/src/pages/TeamPage.tsx'
   Old   = @'
                  {team.inviteSlotsLeft} of {team.maxMembers - team.memberCount} invite slots left.
                  {' '}An email invite works even before they sign up.
'@
   New   = @'
                  {team.inviteSlotsLeft} of {team.maxMembers - team.memberCount} invite slots left.
                  {' '}The player needs an account here already; a pending invite holds its seat until it is answered.
'@ }
)

# ---------------------------------------------------------------------------
# Files that only existed for email verification.
# ---------------------------------------------------------------------------
$deletes = @(
    'ValorantTournament.Application/DTOs/AuthDTOs/EmailVerificationDTOs/OTPVerficationDTO.cs',
    'ValorantTournament.Application/DTOs/AuthDTOs/EmailVerificationDTOs/OTPVerificationResponseDTO.cs',
    'ValorantTournament.Application/DTOs/AuthDTOs/EmailVerificationDTOs/ResendOtpDTO.cs',
    'ValorantTournament.Application/DTOs/AuthDTOs/EmailVerificationDTOs/SendOtpResponseDTO.cs',
    'client/src/pages/VerifyEmailPage.tsx'
)

$applied = 0
$already = 0
$problems = @()

Write-Host ""
Write-Host "Edits:"

foreach ($edit in $edits) {
    $full = Join-Path $root $edit.Path
    if (-not (Test-Path $full)) {
        $problems += ("{0}: file not found - {1}" -f $edit.Label, $edit.Path)
        Write-Host ("  [FAIL] {0} {1} (file not found)" -f $edit.Label, $edit.Path) -ForegroundColor Red
        continue
    }

    $doc = Read-Doc $full
    $old = To-Lf $edit.Old
    $new = To-Lf $edit.New

    # Idempotency: the old text is the marker. Present means not applied yet.
    $hits = ([regex]::Matches($doc.Text, [regex]::Escape($old))).Count

    if ($hits -eq 0) {
        if ($doc.Text.Contains($new)) {
            $already++
            Write-Host ("  [skip] {0} {1} (already applied)" -f $edit.Label, $edit.Path)
        } else {
            $problems += ("{0}: expected text not found in {1}" -f $edit.Label, $edit.Path)
            Write-Host ("  [FAIL] {0} {1} (text not found)" -f $edit.Label, $edit.Path) -ForegroundColor Red
        }
        continue
    }
    if ($hits -gt 1) {
        $problems += ("{0}: text matched {1} times in {2}" -f $edit.Label, $hits, $edit.Path)
        Write-Host ("  [FAIL] {0} {1} (ambiguous: {2} matches)" -f $edit.Label, $edit.Path, $hits) -ForegroundColor Red
        continue
    }

    Backup-File $full
    $doc.Text = $doc.Text.Replace($old, $new)
    Write-Doc $full $doc
    $applied++
    Write-Host ("  [ok]   {0} {1}" -f $edit.Label, $edit.Path)
}

Write-Host ""
Write-Host "Deletions:"

foreach ($rel in $deletes) {
    $full = Join-Path $root $rel
    if (Test-Path $full) {
        Backup-File $full
        Remove-Item -LiteralPath $full -Force
        $applied++
        Write-Host ("  [ok]   removed {0}" -f $rel)
    } else {
        $already++
        Write-Host ("  [skip] {0} (already gone)" -f $rel)
    }
}

# The folder only held the four verification DTOs.
$dtoDir = Join-Path $root 'ValorantTournament.Application/DTOs/AuthDTOs/EmailVerificationDTOs'
if ((Test-Path $dtoDir) -and ((Get-ChildItem -LiteralPath $dtoDir -Force | Measure-Object).Count -eq 0)) {
    Remove-Item -LiteralPath $dtoDir -Force
    Write-Host "  [ok]   removed empty folder EmailVerificationDTOs"
}

Write-Host ""
Write-Host ("Applied {0} change(s), skipped {1} already done." -f $applied, $already)

if ($problems.Count -gt 0) {
    Write-Host ""
    Write-Host "These edits did not apply:" -ForegroundColor Red
    foreach ($p in $problems) { Write-Host ("  - " + $p) -ForegroundColor Red }
    Write-Host ""
    Write-Host "The tree is part patched. Restore from the backup folder above, check that the repo is at e57ba80 with no local edits, and run again."
    exit 1
}

Write-Host ""
Write-Host "No EF migration is needed: the TeamInvite.InvitedEmail column stays in the model"
Write-Host "and the database, nothing writes it any more, and no other entity changed."
Write-Host ""
Write-Host "Next:"
Write-Host "  dotnet build"
Write-Host "  cd client; npm run build"
