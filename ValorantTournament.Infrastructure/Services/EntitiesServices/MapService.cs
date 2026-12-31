using Microsoft.EntityFrameworkCore;
using ValorantTournament.Infrastructure.Services;
using ValorantTournament.Domain.Enums;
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

        public Task<MapListResponseDTO> GetActiveAsync() =>
            PublicReadCache.GetOrCreateAsync("maps:active", GetActiveCoreAsync,
                result => result.IsSuccess);

        private async Task<MapListResponseDTO> GetActiveCoreAsync()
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
            var name = createMapDTO.Name?.Trim() ?? string.Empty;
            var imageUrl = createMapDTO.ImageUrl?.Trim() ?? string.Empty;

            var invalid = Validate(name, imageUrl);
            if (invalid is not null)
                return new MapResponseDTO { Message = invalid };

            // Exclusive map-pool lock: the active count and the insert
            // are one step, and no veto can start mid-check. Two admins
            // adding maps at once used to both read six active and both
            // activate, leaving eight in the pool and every new veto
            // refusing to start. Serializable did this too but
            // deadlocked unrelated veto starts against each other.
            await using var poolLock = await MapPoolLockScope.BeginAsync(_context, exclusive: true);
            if (!poolLock.Acquired)
                return new MapResponseDTO { Message = "Vetoes are starting right now. Try again in a moment." };

            if (await _context.Maps.AnyAsync(m => m.Name == name))
                return new MapResponseDTO { Message = "A map with this name already exists!" };

            int activeCount = await _context.Maps.CountAsync(m => m.IsActive);
            bool poolFull = activeCount >= MaxActiveMaps;
            // A live veto is playing from the current pool; a new map must
            // not join it mid-veto (see SetStatusAsync).
            bool vetoRunning = await VetoInProgressAsync();
            bool canActivate = !poolFull && !vetoRunning;

            var map = new Map
            {
                Name = name,
                ImageUrl = imageUrl,
                IsActive = canActivate,
                CreatedAt = DateTime.UtcNow
            };

            _context.Maps.Add(map);
            await _context.SaveChangesAsync();
            await poolLock.CommitAsync();

            return new MapResponseDTO
            {
                IsSuccess = true,
                Message = canActivate
                    ? "Map added successfully"
                    : vetoRunning && !poolFull
                        ? "Map added but left inactive: a veto is in progress and the pool cannot change until it finishes."
                        : $"Map added but left inactive: {MaxActiveMaps} maps are already active and the veto uses exactly {MaxActiveMaps}.",
                Map = ToDTO(map)
            };
        }

        public async Task<MapResponseDTO> UpdateAsync(int id, CreateMapDTO updateMapDTO)
        {
            var name = updateMapDTO.Name?.Trim() ?? string.Empty;
            var imageUrl = updateMapDTO.ImageUrl?.Trim() ?? string.Empty;

            var invalid = Validate(name, imageUrl);
            if (invalid is not null)
                return new MapResponseDTO { Message = invalid };

            var map = await _context.Maps.FirstOrDefaultAsync(m => m.Id == id);
            if (map is null)
                return new MapResponseDTO { Message = "Map not found!" };

            if (await _context.Maps.AnyAsync(m => m.Id != id && m.Name == name))
                return new MapResponseDTO { Message = "A map with this name already exists!" };

            // Name and image only: editing never changes the pool, so it
            // stays allowed while a veto runs — fixing a broken image is
            // exactly what an admin needs mid-tournament. There is no
            // delete: veto steps and match maps reference maps with
            // Restrict, and turning a map off already retires it.
            map.Name = name;
            map.ImageUrl = imageUrl;
            await _context.SaveChangesAsync();

            return new MapResponseDTO { IsSuccess = true, Message = "Map updated successfully", Map = ToDTO(map) };
        }

        public async Task<MapResponseDTO> SetStatusAsync(int id, UpdateMapStatusDTO updateMapStatusDTO)
        {
            // Exclusive map-pool lock for the same reason as
            // CreateAsync, and so the in-progress check below cannot
            // race a veto starting: starts hold the lock Shared, so
            // this waits for them to land instead of both slipping past.
            await using var poolLock = await MapPoolLockScope.BeginAsync(_context, exclusive: true);
            if (!poolLock.Acquired)
                return new MapResponseDTO { Message = "Vetoes are starting right now. Try again in a moment." };

            var map = await _context.Maps.FirstOrDefaultAsync(m => m.Id == id);

            if (map is null)
                return new MapResponseDTO { Message = "Map not found!" };

            if (map.IsActive == updateMapStatusDTO.IsActive)
                return new MapResponseDTO { IsSuccess = true, Message = "Map status updated successfully", Map = ToDTO(map) };

            // Changing the pool mid-veto breaks the decider: swapping a
            // banned map for a fresh one leaves two unused maps at the
            // last step and the veto can never complete. The pool is
            // frozen while any veto is in progress; the admin waits for
            // it to finish or resets that veto first. (Snapshotting the
            // pool into each session would lift this, at schema cost.)
            if (await VetoInProgressAsync())
                return new MapResponseDTO
                {
                    Message = "A veto is in progress, so the map pool cannot change until it finishes. " +
                              "Wait for it to complete or reset that veto first."
                };

            if (updateMapStatusDTO.IsActive)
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
            await poolLock.CommitAsync();

            return new MapResponseDTO { IsSuccess = true, Message = "Map status updated successfully", Map = ToDTO(map) };
        }

        // Only sessions on a live match freeze the pool: AwaitingResult
        // with both teams still in it. An InProgress session orphaned
        // on a forfeited/done match (started around the forfeit) can
        // never be acted in; counting it froze pool edits site-wide
        // until manual SQL. The same goes for a session whose match
        // fell back to Scheduled or lost a team to a revert — Act
        // refuses it ("teams changed, reset the veto"), so it is not
        // playing from this pool and must not freeze it either; the
        // admin resets it and the captains start over on whatever
        // pool is current then. Reset cleans those up.
        private Task<bool> VetoInProgressAsync() =>
            _context.VetoSessions.AnyAsync(s =>
                s.State == VetoState.InProgress
                && s.Match.Status == MatchStatus.AwaitingResult
                && s.Match.TeamAId != null
                && s.Match.TeamBId != null);

        private static string? Validate(string name, string imageUrl)
        {
            if (name.Length is 0 or > 60)
                return "Give the map a name of at most 60 characters.";

            // The image is rendered as an <img> for every visitor, so only
            // a plain absolute https URL is accepted: http would be mixed
            // content, and javascript:/data: have no business here. The
            // DTO caps length too; this is the check direct callers get.
            if (imageUrl.Length > 300
                || !Uri.TryCreate(imageUrl, UriKind.Absolute, out var uri)
                || uri.Scheme != Uri.UriSchemeHttps
                || string.IsNullOrEmpty(uri.Host)
                || !string.IsNullOrEmpty(uri.UserInfo))
                return "The image URL must be an https:// link of at most 300 characters.";

            return null;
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
