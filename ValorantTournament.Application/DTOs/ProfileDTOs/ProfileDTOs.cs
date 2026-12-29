using System.ComponentModel.DataAnnotations;
using ValorantTournament.Application.Validation;

namespace ValorantTournament.Application.DTOs.ProfileDTOs
{
    public class ProfileDTO
    {
        public string Id { get; set; } = null!;
        public string UserName { get; set; } = null!;
        public string Email { get; set; } = null!;
        public string DiscordId { get; set; } = null!;
        public string RiotId { get; set; } = null!;
        public DateTime CreatedAt { get; set; }
        public List<ProfileChangeDTO> RecentChanges { get; set; } = new();
    }

    public class ProfileChangeDTO
    {
        public int Id { get; set; }
        public string Field { get; set; } = null!;
        public string? OldValue { get; set; }
        public string? NewValue { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    // The same limits registration enforces, so the profile form cannot put the
    // account into a state the register endpoint would have refused.
    public class UpdateProfileDTO
    {
        [Required]
        [MaxLength(50)]
        public string UserName { get; set; } = null!;

        [Required]
        [MaxLength(50)]
        public string DiscordId { get; set; } = null!;

        [Required]
        [MaxLength(22)]
        public string RiotId { get; set; } = null!;
    }

    public class ChangeProfilePasswordDTO
    {
        [Required]
        [MaxLength(128)]
        public string CurrentPassword { get; set; } = null!;

        [Required]
        [MaxLength(128)]
        public string NewPassword { get; set; } = null!;
    }

    public class RequestEmailChangeDTO
    {
        [Required]
        [EmailAddress]
        [EmailDomain]
        [MaxLength(256)]
        public string NewEmail { get; set; } = null!;

        // Changing the email is changing who can reset the password, so an open
        // session alone must not be enough to start it.
        [Required]
        [MaxLength(128)]
        public string CurrentPassword { get; set; } = null!;
    }

    public class ConfirmEmailChangeDTO
    {
        [Required]
        [EmailAddress]
        [EmailDomain]
        [MaxLength(256)]
        public string NewEmail { get; set; } = null!;

        // Bounded for the same reason as the reset DTO: the compare runs
        // inside OTPService's global lock.
        [Required]
        [MaxLength(16)]
        public string OtpCode { get; set; } = null!;
    }

    public class ProfileResponseDTO
    {
        public bool IsSuccess { get; set; }
        public string Message { get; set; } = string.Empty;

        // The profile after the change, so the page (and the nav) can show the
        // new values without a second round trip. Null for password changes and
        // for the email-code request, where nothing has changed yet.
        public ProfileDTO? Profile { get; set; }
    }
}
