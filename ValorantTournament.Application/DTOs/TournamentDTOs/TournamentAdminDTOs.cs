using System.ComponentModel.DataAnnotations;

namespace ValorantTournament.Application.DTOs.TournamentDTOs
{
    // One tournament admin, as the admin panel lists them.
    public class TournamentAdminDTO
    {
        public string UserId { get; set; } = string.Empty;
        public string UserName { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string AddedByUserId { get; set; } = string.Empty;
        public string AddedByName { get; set; } = string.Empty;
        public DateTime AddedAt { get; set; }
    }

    // Only an email: the account has to exist already, the site never creates one here.
    public class AddTournamentAdminDTO
    {
        [Required]
        [EmailAddress]
        [MaxLength(256)]
        public string Email { get; set; } = string.Empty;
    }

    public class TournamentAdminListResponseDTO
    {
        public bool IsSuccess { get; set; }
        public string Message { get; set; } = string.Empty;
        public List<TournamentAdminDTO> Admins { get; set; } = new();
    }

    public class TournamentAdminResponseDTO
    {
        public bool IsSuccess { get; set; }
        public string Message { get; set; } = string.Empty;
        public TournamentAdminDTO? Admin { get; set; }
    }
}