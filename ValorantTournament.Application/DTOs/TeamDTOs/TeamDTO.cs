namespace ValorantTournament.Application.DTOs.TeamDTOs
{
    public class TeamMemberDTO
    {
        public string UserId { get; set; } = null!;
        public string UserName { get; set; } = null!;
        public string RiotId { get; set; } = null!;
        public string DiscordId { get; set; } = null!;
        public string Role { get; set; } = null!;
        public DateTime JoinedAt { get; set; }
    }

    public class TeamDTO
    {
        public int Id { get; set; }
        public int TournamentId { get; set; }
        public string TournamentName { get; set; } = null!;
        // The tournament page route takes the slug, so links need it, not the id.
        public string TournamentSlug { get; set; } = string.Empty;
        public string TournamentStatus { get; set; } = null!;

        // The page needs the same answer the API gives, window and draw included, not just the status.
        public bool RegistrationOpen { get; set; }
        public string Name { get; set; } = null!;
        public string CaptainUserId { get; set; } = null!;
        public string? JoinCode { get; set; }
        public string Status { get; set; } = null!;
        public int MemberCount { get; set; }
        public int MinMembers { get; set; }
        public int MaxMembers { get; set; }
        public int PendingInvites { get; set; }
        public int InviteSlotsLeft { get; set; }
        public DateTime CreatedAt { get; set; }
        public List<TeamMemberDTO> Members { get; set; } = new();
    }

    public class TeamListResponseDTO
    {
        public bool IsSuccess { get; set; }
        public string Message { get; set; } = string.Empty;
        public List<TeamDTO> Teams { get; set; } = new();
    }
}
