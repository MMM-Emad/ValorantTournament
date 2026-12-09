using System.ComponentModel.DataAnnotations;

namespace ValorantTournament.Domain.Entites
{
    // Global map pool. Admin adds maps and toggles IsActive; nothing is deleted.
    // Veto only ever sees IsActive maps, and cannot start unless exactly 7 are active.
    public class Map
    {
        public int Id { get; set; }

        [Required, MaxLength(60)]
        public string Name { get; set; } = null!;

        [Required, MaxLength(300)]
        public string ImageUrl { get; set; } = null!;

        public bool IsActive { get; set; } = true;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    }

}
