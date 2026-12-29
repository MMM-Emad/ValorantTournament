namespace ValorantTournament.Application.DTOs.PlayerDTOs
{
    // One seat a player holds: the team and tournament an admin is looking at
    // them through. Role is derived from the team's captain, never the stored
    // member role, so a captain transfer shows correctly at once.
    public class PlayerMembershipDTO
    {
        public int TournamentId { get; set; }
        public string TournamentName { get; set; } = string.Empty;
        public int TeamId { get; set; }
        public string TeamName { get; set; } = string.Empty;
        public string Role { get; set; } = string.Empty;

        // Team status (Registered / Incomplete / Withdrawn /
        // WithdrawalRequested) so the directory card can show a seat that
        // is no longer really in the tournament.
        public string TeamStatus { get; set; } = string.Empty;
    }

    // A registered account as an admin sees it in the players directory. The
    // email is here on purpose: a tournament admin has to be able to reach
    // their own registrants without going through a main admin. The service
    // is what keeps the list scoped to the tournaments the caller runs.
    public class PlayerDirectoryEntryDTO
    {
        public string UserId { get; set; } = string.Empty;
        public string UserName { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string RiotId { get; set; } = string.Empty;
        public string DiscordId { get; set; } = string.Empty;
        public bool IsMainAdmin { get; set; }
        public List<PlayerMembershipDTO> Memberships { get; set; } = new();
    }

    public class PlayerDirectoryResponseDTO
    {
        public bool IsSuccess { get; set; }
        public string Message { get; set; } = string.Empty;

        // True when the caller is a main admin and the list is every account;
        // false when it is only the players of the tournaments they run.
        public bool IsMainAdmin { get; set; }

        // True when a safety cap cut the list: the UI must say so instead
        // of presenting a partial directory as complete.
        public bool Truncated { get; set; }
        public List<PlayerDirectoryEntryDTO> Players { get; set; } = new();
    }
}
