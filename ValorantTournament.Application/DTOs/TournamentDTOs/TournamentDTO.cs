namespace ValorantTournament.Application.DTOs.TournamentDTOs
{
    public class TournamentDTO
    {
        public int Id { get; set; }
        public string Name { get; set; } = null!;
        public string Slug { get; set; } = null!;
        public bool HasLowerBracket { get; set; }
        public DateTime RegistrationOpenAt { get; set; }
        public DateTime RegistrationCloseAt { get; set; }
        public string Status { get; set; } = null!;
        public DateTime? BracketGeneratedAt { get; set; }
        public string? BannerUrl { get; set; }
        public string? Rules { get; set; }
        public string? DiscordInviteUrl { get; set; }
        public int TeamCount { get; set; }
        public bool RegistrationOpen { get; set; }
        // Winner of the terminal match; only set on Finished tournaments.
        public string? ChampionName { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public class TournamentListResponseDTO
    {
        public bool IsSuccess { get; set; }
        public string Message { get; set; } = string.Empty;
        public List<TournamentDTO> Tournaments { get; set; } = new();
    }
}
