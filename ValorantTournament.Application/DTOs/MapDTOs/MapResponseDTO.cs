namespace ValorantTournament.Application.DTOs.MapDTOs
{
    public class MapResponseDTO
    {
        public bool IsSuccess { get; set; } = false;
        public string Message { get; set; }
        public MapDTO Map { get; set; }
    }

    public class MapListResponseDTO
    {
        public bool IsSuccess { get; set; } = false;
        public string Message { get; set; }
        public List<MapDTO> Maps { get; set; } = new();
    }
}
