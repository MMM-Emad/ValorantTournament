using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using ValorantTournament.Application.DTOs.AuthDTOs;
using ValorantTournament.Application.DTOs.AuthDTOs.ChangePasswordDTOs;
using ValorantTournament.Application.DTOs.AuthDTOs.EmailVerificationDTOs;
using ValorantTournament.Application.DTOs.AuthDTOs.LoginDTOs;
using ValorantTournament.Application.DTOs.AuthDTOs.RegisterDTOs;
using ValorantTournament.Application.Exceptions;
using ValorantTournament.Application.Interfaces.AuthenticationInterfaces;
using ValorantTournament.Application.Interfaces.EmailVerficaionInterfaces;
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
        private readonly IEmailService _emailService;

        public AuthService(UserManager<AppUser> userManager, RoleManager<IdentityRole> roleManager, AppDbContext context, IOptions<JWT> jwt, IOTPService oTPService, IEmailService emailService)
        {
            _roleManager = roleManager;
            _userManager = userManager;
            _context = context;
            _jwt = jwt.Value;
            _OTPService = oTPService;
            _emailService = emailService;
        }

        public async Task<RegisterResponseDTO> RegisterAsync(RegisterDTO registerDTO)
        {
            if (await _userManager.FindByEmailAsync(registerDTO.Email) is not null)
                return new RegisterResponseDTO { Message = "Email is already registered!" };

            if (await _userManager.Users.AnyAsync(u => u.UserName == registerDTO.UserName))
                return new RegisterResponseDTO { Message = "This username is already registered!" };

            if (await _userManager.Users.AnyAsync(u => u.PhoneNumber == registerDTO.PhoneNumber))
                return new RegisterResponseDTO { Message = "This phone number is already registered!" };

            if (await _userManager.Users.AnyAsync(u => u.DiscordId == registerDTO.DiscordId))
                return new RegisterResponseDTO { Message = "This Discord ID is already registered!" };

            bool validRiotId = registerDTO.RiotId.Contains("#") && registerDTO.RiotId.Split("#").Length == 2 && registerDTO.RiotId.Split("#")[1].Length > 2;
            if(!validRiotId)
                return new RegisterResponseDTO { Message = "Invalid Riot ID format! It should be in the format 'Username#1234'." };

            if (await _userManager.Users.AnyAsync(u => u.RiotId == registerDTO.RiotId))
                return new RegisterResponseDTO { Message = "This Riot ID is already registered!" };

            var user = new AppUser
            {
                UserName = registerDTO.UserName,
                PhoneNumber = registerDTO.PhoneNumber,
                DiscordId = registerDTO.DiscordId,
                RiotId = registerDTO.RiotId,
                Email = registerDTO.Email,
                CreatedAt = DateTime.UtcNow,
                Password = registerDTO.Password
            };

            var result = await _userManager.CreateAsync(user, registerDTO.Password);
            if (!result.Succeeded)
            {
                var errors = string.Join(", ", result.Errors.Select(e => e.Description));
                return new RegisterResponseDTO { Message = $"User creation failed! Errors: {errors}" };
            }

            await _userManager.AddToRoleAsync(user, "Player");

            try
            {
                await SendOTPtoEmailAsync(user.Email, "Verify Your Email");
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
        }

        public async Task<LoginResponseDTO> LoginAsync(LoginDTO loginDto)
        {
            var loginResponse = new LoginResponseDTO();
            var user = await _userManager.FindByEmailAsync(loginDto.Email);

            if (user is null || !await _userManager.CheckPasswordAsync(user, loginDto.Password))
            {
                throw new UnauthorizedException("Email or Password is incorrect!");
            }

            if (!user.EmailConfirmed)
            {
                await SendOTPtoEmailAsync(user.Email, "Verify Your Email");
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
        }

        public async Task<LoginResponseDTO> LoginWithRefreshTokenAsync(string token)
        {
            var loginResponse = new LoginResponseDTO();

            var user = await _userManager.Users.SingleOrDefaultAsync(u => u.RefreshTokens.Any(rf => rf.Token == token));

            if (user == null)
            {
                loginResponse.Message = "Invalid Refresh Token!";
                return loginResponse;
            }

            var refreshToken = user.RefreshTokens.Single(rt => rt.Token == token);

            if (!refreshToken.IsActive)
            {
                loginResponse.Message = "Inactive Refresh Token!";
                return loginResponse;
            }

            // Revoke Current RefreshToken
            refreshToken.RevokedOn = DateTime.UtcNow;

            // Generate New RefreshToken and Append It to The User
            var newRefreshToken = GenerateRefreshToken();
            user.RefreshTokens.Add(newRefreshToken);
            await _userManager.UpdateAsync(user);

            // Create New JWT Token
            var jwtToken = await CreateJwtToken(user);

            // Initialize The LoginResponse and Return It
            loginResponse.Message = "Logged successfully!";
            loginResponse.Id = user.Id;
            loginResponse.Email = user.Email;
            loginResponse.UserName = user.UserName;
            loginResponse.IsAuthenticated = true;
            loginResponse.IsVerified = user.EmailConfirmed;
            loginResponse.Token = new JwtSecurityTokenHandler().WriteToken(jwtToken);
            loginResponse.ExpiresOn = jwtToken.ValidTo;
            var role = await _userManager.GetRolesAsync(user);
            loginResponse.Role = role.FirstOrDefault();
            loginResponse.RefreshToken = newRefreshToken.Token;
            loginResponse.RefreshTokenExpiration = newRefreshToken.ExpiresOn;

            return loginResponse;
        }

        public async Task<ForgotPasswordResponseDTO> ForgotPasswordAsync(ForgotPasswordDTO forgotPasswordDTO)
        {
            var response = new ForgotPasswordResponseDTO();
            var user = await _userManager.FindByEmailAsync(forgotPasswordDTO.Email);

            if (user == null)
            {
                response.Message = "If an account with that email exists, a password reset code has been sent.";
                response.IsSuccess = true;
                return response;
            }

            try
            {
                await SendOTPtoEmailAsync(user.Email, "Reset Your Password");
            }
            catch (Exception ex)
            {
                response.Message = $"An error occurred while sending the password reset code: {ex.Message}";
                return response;
            }

            response.Message = "If an account with that email exists, a password reset code has been sent.";
            response.IsSuccess = true;
            return response;
        }

        public async Task<ResetPasswordResponseDTO> ResetPasswordAsync(ResetPasswordDTO resetPasswordDto)
        {
            var response = new ResetPasswordResponseDTO();

            var isValid = _OTPService.ValidateOtp(resetPasswordDto.Email, resetPasswordDto.OtpCode);
            if (!isValid)
            {
                response.Message = "Invalid or expired OTP.";
                return response;
            }

            var user = await _userManager.FindByEmailAsync(resetPasswordDto.Email);
            if (user == null)
            {
                response.Message = "User not found.";
                return response;
            }
            
            var resetToken = await _userManager.GeneratePasswordResetTokenAsync(user);
            var result = await _userManager.ResetPasswordAsync(user, resetToken, resetPasswordDto.NewPassword);

            if (!result.Succeeded)
            {
                var errors = string.Join(", ", result.Errors.Select(e => e.Description));
                response.Message = $"Failed to reset password: {errors}";
                return response;
            }

            response.IsAuthenticated = true;
            response.Message = "Password has been reset successfully. You can now log in.";

            user.Password = resetPasswordDto.NewPassword;
            await _userManager.UpdateAsync(user);
            await _context.SaveChangesAsync();

            return response;
        }

        public async Task<AddAdminResponseDTO> AddAdminAsync(AddAdminDTO addAdminDTO)
        {
            var response = new AddAdminResponseDTO();
            if (await _userManager.FindByEmailAsync(addAdminDTO.Email) is not null)
            {
                response.Message = "Email is already registered!";
                return response;
            }

            var user = new AppUser
            {
                UserName = addAdminDTO.UserName,
                DiscordId = addAdminDTO.DiscordId,
                Email = addAdminDTO.Email,
                CreatedAt = DateTime.UtcNow,
                RiotId = addAdminDTO.RiotId,
                Password = addAdminDTO.Password
            };

            var result = await _userManager.CreateAsync(user, addAdminDTO.Password);
            if (!result.Succeeded)
            {
                response.Message = "Something went wrong while creating the user.";
                return response;
            }

            try
            {
                await SendOTPtoEmailAsync(user.Email, "Verify Your Email");
            }
            catch (Exception ex)
            {
                return new AddAdminResponseDTO { Message = $"An error occurred while adding the admin: {ex.Message}" };
            }

            await _userManager.AddToRoleAsync(user, "Admin");

            response.IsSuccess = true;
            response.Message = "Admin created successfully!";
            return response;
        }

        public async Task<bool> RevokeTokenAsync(string token)
        {
            var user = await _userManager.Users.SingleOrDefaultAsync(u => u.RefreshTokens.Any(rf => rf.Token == token));

            if (user == null)
                return false;

            var refreshToken = user.RefreshTokens.Single(rt => rt.Token == token);

            if (!refreshToken.IsActive)
                return false;

            refreshToken.RevokedOn = DateTime.UtcNow;
            await _userManager.UpdateAsync(user);
            await _context.SaveChangesAsync();

            return true;
        }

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
                await SendOTPtoEmailAsync(user.Email, "Verify Your Email");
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
        {
            var userClaims = await _userManager.GetClaimsAsync(user);
            var roles = await _userManager.GetRolesAsync(user);
            var roleClaims = new List<Claim>();

            foreach (var role in roles)
                roleClaims.Add(new Claim(ClaimTypes.Role, role));

            var claims = new[]
            {
                new Claim("username", user.UserName),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
                new Claim(JwtRegisteredClaimNames.Email, user.Email),
                new Claim("uid", user.Id)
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

        private RefreshTokenModel GenerateRefreshToken()
        {
            var randomNumber = new byte[32];
            using var generator = new RNGCryptoServiceProvider();
            generator.GetBytes(randomNumber);
            return new RefreshTokenModel
            {
                Token = Convert.ToBase64String(randomNumber),
                ExpiresOn = DateTime.UtcNow.AddDays(7),
                CreatedOn = DateTime.UtcNow
            };
        }

        private async Task SendOTPtoEmailAsync(string email, string subject)
        {
            var otp = _OTPService.GenerateAndStoreOtp(email);
            string emailBody = $@"
                <div style='font-family: Arial, sans-serif; padding: 20px; border: 1px solid #ddd; border-radius: 10px; max-width: 600px;'>
                    <h2 style='color: #333;'>Password Reset Request</h2>
                    <p>We received a request to reset your password. Please use the following 6-digit code:</p>
                    <div style='background-color: #f4f4f4; padding: 15px; text-align: center; border-radius: 5px; margin: 20px 0;'>
                        <span style='font-size: 24px; font-weight: bold; letter-spacing: 5px; color: #dc3545;'>{otp}</span>
                    </div>
                    <p style='font-size: 12px; color: #777;'>This code expires in 10 minutes. If you did not request a password reset, please ignore this email.</p>
                </div>";

            await _emailService.SendEmailAsync(email, subject, emailBody);
        }
    }
}
