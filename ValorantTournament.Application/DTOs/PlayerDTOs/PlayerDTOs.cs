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

    public class PlayerDirectoryTournamentDTO
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
    }

    public class PlayerDirectoryResponseDTO
    {
        public bool IsSuccess { get; set; }
        public string Message { get; set; } = string.Empty;

        // True when the caller is a main admin and the list is every account;
        // false when it is only the players of the tournaments they run.
        public bool IsMainAdmin { get; set; }

        // Kept for response compatibility; paging replaced the safety cap,
        // so this is always false now.
        public bool Truncated { get; set; }

        // Server-side paging over the scoped, searched directory: total
        // matches across all pages, and the page actually returned.
        public int TotalCount { get; set; }
        public int Page { get; set; } = 1;
        public int PageSize { get; set; } = 50;

        // Tournaments in the caller's scope that have players, for the
        // filter dropdown (the page no longer derives it from all rows).
        public List<PlayerDirectoryTournamentDTO> Tournaments { get; set; } = new();
        public List<PlayerDirectoryEntryDTO> Players { get; set; } = new();
    }
}
