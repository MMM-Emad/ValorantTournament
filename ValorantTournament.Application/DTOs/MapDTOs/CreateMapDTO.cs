using System.ComponentModel.DataAnnotations;

namespace ValorantTournament.Application.DTOs.MapDTOs
{
    public class CreateMapDTO
    {
        [Required]
        [MaxLength(60)]
        public string Name { get; set; }

        [Required]
        [MaxLength(300)]
        public string ImageUrl { get; set; }
    }
}
