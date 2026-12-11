    using Microsoft.EntityFrameworkCore;
using ValorantTournament.Application.DTOs.MapDTOs;
using ValorantTournament.Application.Interfaces.EntitiesInterfaces;
using ValorantTournament.Domain.Entites;
using ValorantTournament.Infrastructure.Persistence;

namespace ValorantTournament.Infrastructure.Services.EntitiesServices
{
    public class MapService : IMapService
    {
        // The veto needs exactly this many maps, so the pool cannot grow past it.
        private const int MaxActiveMaps = 7;
        private readonly AppDbContext _context;

        public MapService(AppDbContext context)
        {
            _context = context;
        }

        public async Task<MapListResponseDTO> GetAllAsync()
        {
            var maps = await _context.Maps
                .AsNoTracking()
                .OrderBy(m => m.Name)
                .ToListAsync();

            return new MapListResponseDTO { IsSuccess = true, Maps = maps.Select(ToDTO).ToList() };
        }

        public async Task<MapListResponseDTO> GetActiveAsync()
        {
            var maps = await _context.Maps
                .AsNoTracking()
                .Where(m => m.IsActive)
                .OrderBy(m => m.Name)
                .ToListAsync();

            return new MapListResponseDTO { IsSuccess = true, Maps = maps.Select(ToDTO).ToList() };
        }

        public async Task<MapResponseDTO> CreateAsync(CreateMapDTO createMapDTO)
        {
            var name = createMapDTO.Name.Trim();

            if (await _context.Maps.AnyAsync(m => m.Name == name))
                return new MapResponseDTO { Message = "A map with this name already exists!" };

            int activeCount = await _context.Maps.CountAsync(m => m.IsActive);
            bool canActivate = activeCount < MaxActiveMaps;

            var map = new Map
            {
                Name = name,
                ImageUrl = createMapDTO.ImageUrl.Trim(),
                IsActive = canActivate,
                CreatedAt = DateTime.UtcNow
            };

            _context.Maps.Add(map);
            await _context.SaveChangesAsync();

            return new MapResponseDTO
            {
                IsSuccess = true,
                Message = canActivate
                    ? "Map added successfully"
                    : $"Map added but left inactive: {MaxActiveMaps} maps are already active and the veto uses exactly {MaxActiveMaps}.",
                Map = ToDTO(map)
            };
        }

        public async Task<MapResponseDTO> SetStatusAsync(int id, UpdateMapStatusDTO updateMapStatusDTO)
        {
            var map = await _context.Maps.FirstOrDefaultAsync(m => m.Id == id);

            if (map is null)
                return new MapResponseDTO { Message = "Map not found!" };

            if (updateMapStatusDTO.IsActive && !map.IsActive)
            {
                int activeCount = await _context.Maps.CountAsync(m => m.IsActive);

                if (activeCount >= MaxActiveMaps)
                    return new MapResponseDTO
                    {
                        Message = $"Only {MaxActiveMaps} maps can be active at a time. Turn one off first."
                    };
            }

            map.IsActive = updateMapStatusDTO.IsActive;
            await _context.SaveChangesAsync();

            return new MapResponseDTO { IsSuccess = true, Message = "Map status updated successfully", Map = ToDTO(map) };
        }

        private static MapDTO ToDTO(Map map) => new MapDTO
        {
            Id = map.Id,
            Name = map.Name,
            ImageUrl = map.ImageUrl,
            IsActive = map.IsActive
        };
    }

}
