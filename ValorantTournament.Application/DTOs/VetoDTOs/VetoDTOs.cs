namespace ValorantTournament.Application.DTOs.VetoDTOs
{
    public class VetoMapDTO
    {
        public int Id { get; set; }
        public string Name { get; set; } = null!;
        public string ImageUrl { get; set; } = null!;
    }

    public class VetoStepDTO
    {
        public int StepNumber { get; set; }
        public int TeamId { get; set; }
        public string TeamName { get; set; } = null!;
        public string Action { get; set; } = null!;
        public int? MapId { get; set; }
        public string? MapName { get; set; }
        public string? Side { get; set; }
        public DateTime? ActedAt { get; set; }
        public bool ActedByAdmin { get; set; }
    }

    public class VetoMapResultDTO
    {
        public int MapNumber { get; set; }
        public int MapId { get; set; }
        public string MapName { get; set; } = null!;
        public int? SidePickedByTeamId { get; set; }
        public string? PickedSide { get; set; }
    }

    public class VetoDTO
    {
        public int Id { get; set; }
        public int MatchId { get; set; }
        public int BestOf { get; set; }
        public string State { get; set; } = null!;

        public int FirstPickTeamId { get; set; }
        public string FirstPickTeamName { get; set; } = null!;
        public int OtherTeamId { get; set; }
        public string OtherTeamName { get; set; } = null!;

        public int CurrentStepNumber { get; set; }
        public int TotalSteps { get; set; }
        public int? CurrentStepTeamId { get; set; }
        public string? CurrentStepAction { get; set; }

        public DateTime StartedAt { get; set; }
        public DateTime? CompletedAt { get; set; }

        public List<VetoStepDTO> Steps { get; set; } = new();
        public List<VetoMapDTO> AvailableMaps { get; set; } = new();
        public List<VetoMapResultDTO> Maps { get; set; } = new();
    }

    public class VetoResponseDTO
    {
        public bool IsSuccess { get; set; }
        public string Message { get; set; } = string.Empty;
        public VetoDTO? Veto { get; set; }
    }

    public class VetoActionDTO
    {
        public int MapId { get; set; }
        public string? Side { get; set; }
    }
}
