using Microsoft.EntityFrameworkCore;
using System.Text.RegularExpressions;
using ValorantTournament.Application.DTOs.TournamentDTOs;
using ValorantTournament.Application.Interfaces.EntitiesInterfaces;
using ValorantTournament.Domain.Entites;
using ValorantTournament.Domain.Enums;
using ValorantTournament.Infrastructure.Persistence;

namespace ValorantTournament.Infrastructure.Services.EntitiesServices
{
    public class TournamentService : ITournamentService
    {
        private readonly AppDbContext _context;

        public TournamentService(AppDbContext context)
        {
            _context = context;
        }

        public async Task<TournamentListResponseDTO> GetAllAsync(string? status)
        {
            var query = _context.Tournaments.AsNoTracking().AsQueryable();

            if (!string.IsNullOrWhiteSpace(status))
            {
                if (!Enum.TryParse<TournamentStatus>(status.Trim(), true, out var parsed))
                    return new TournamentListResponseDTO { Message = "Unknown tournament status!" };

                query = query.Where(t => t.Status == parsed);
            }

            var rows = await query
                .OrderByDescending(t => t.RegistrationOpenAt)
                .Select(t => new { Tournament = t, TeamCount = t.Teams.Count })
                .ToListAsync();

            return new TournamentListResponseDTO
            {
                IsSuccess = true,
                Tournaments = rows.Select(r => ToDTO(r.Tournament, r.TeamCount)).ToList()
            };
        }

        public async Task<TournamentResponseDTO> GetByIdAsync(int id)
        {
            var row = await _context.Tournaments
                .AsNoTracking()
                .Where(t => t.Id == id)
                .Select(t => new { Tournament = t, TeamCount = t.Teams.Count })
                .FirstOrDefaultAsync();

            if (row is null)
                return new TournamentResponseDTO { Message = "Tournament not found!" };

            return new TournamentResponseDTO { IsSuccess = true, Tournament = ToDTO(row.Tournament, row.TeamCount) };
        }

        public async Task<TournamentResponseDTO> GetBySlugAsync(string slug)
        {
            var clean = (slug ?? string.Empty).Trim().ToLowerInvariant();

            var row = await _context.Tournaments
                .AsNoTracking()
                .Where(t => t.Slug == clean)
                .Select(t => new { Tournament = t, TeamCount = t.Teams.Count })
                .FirstOrDefaultAsync();

            if (row is null)
                return new TournamentResponseDTO { Message = "Tournament not found!" };

            return new TournamentResponseDTO { IsSuccess = true, Tournament = ToDTO(row.Tournament, row.TeamCount) };
        }

        public async Task<TournamentResponseDTO> CreateAsync(CreateTournamentDTO createTournamentDTO, string userId)
        {
            var name = createTournamentDTO.Name.Trim();
            var slug = BuildSlug(string.IsNullOrWhiteSpace(createTournamentDTO.Slug) ? name : createTournamentDTO.Slug!);

            if (slug.Length == 0)
                return new TournamentResponseDTO { Message = "The name has to contain letters or numbers!" };

            if (createTournamentDTO.RegistrationCloseAt <= createTournamentDTO.RegistrationOpenAt)
                return new TournamentResponseDTO { Message = "Registration has to close after it opens!" };

            if (await _context.Tournaments.AnyAsync(t => t.Slug == slug))
                return new TournamentResponseDTO { Message = "A tournament with this name already exists!" };

            var tournament = new Tournament
            {
                Name = name,
                Slug = slug,
                HasLowerBracket = createTournamentDTO.HasLowerBracket,
                RegistrationOpenAt = createTournamentDTO.RegistrationOpenAt,
                RegistrationCloseAt = createTournamentDTO.RegistrationCloseAt,
                Status = TournamentStatus.Draft,
                CreatedByUserId = userId,
                CreatedAt = DateTime.UtcNow
            };

            _context.Tournaments.Add(tournament);
            await _context.SaveChangesAsync();

            return new TournamentResponseDTO
            {
                IsSuccess = true,
                Message = "Tournament created successfully",
                Tournament = ToDTO(tournament, 0)
            };
        }

        public async Task<TournamentResponseDTO> UpdateAsync(int id, UpdateTournamentDTO updateTournamentDTO)
        {
            var tournament = await _context.Tournaments.FirstOrDefaultAsync(t => t.Id == id);

            if (tournament is null)
                return new TournamentResponseDTO { Message = "Tournament not found!" };

            if (tournament.Status == TournamentStatus.Finished)
                return new TournamentResponseDTO { Message = "This tournament is finished and can no longer be edited!" };

            if (updateTournamentDTO.RegistrationCloseAt <= updateTournamentDTO.RegistrationOpenAt)
                return new TournamentResponseDTO { Message = "Registration has to close after it opens!" };

            tournament.Name = updateTournamentDTO.Name.Trim();
            tournament.HasLowerBracket = updateTournamentDTO.HasLowerBracket;
            tournament.RegistrationOpenAt = updateTournamentDTO.RegistrationOpenAt;
            tournament.RegistrationCloseAt = updateTournamentDTO.RegistrationCloseAt;

            await _context.SaveChangesAsync();

            var teamCount = await _context.Teams.CountAsync(t => t.TournamentId == tournament.Id);

            return new TournamentResponseDTO
            {
                IsSuccess = true,
                Message = "Tournament updated successfully",
                Tournament = ToDTO(tournament, teamCount)
            };
        }

        public async Task<TournamentResponseDTO> SetStatusAsync(int id, UpdateTournamentStatusDTO updateTournamentStatusDTO)
        {
            var tournament = await _context.Tournaments.FirstOrDefaultAsync(t => t.Id == id);

            if (tournament is null)
                return new TournamentResponseDTO { Message = "Tournament not found!" };

            if (!Enum.TryParse<TournamentStatus>(updateTournamentStatusDTO.Status.Trim(), true, out var status))
                return new TournamentResponseDTO { Message = "Unknown tournament status!" };

            if (tournament.Status == TournamentStatus.Finished && status != TournamentStatus.Finished)
                return new TournamentResponseDTO { Message = "A finished tournament cannot be reopened!" };

            tournament.Status = status;
            await _context.SaveChangesAsync();

            var teamCount = await _context.Teams.CountAsync(t => t.TournamentId == tournament.Id);

            return new TournamentResponseDTO
            {
                IsSuccess = true,
                Message = "Tournament status updated successfully",
                Tournament = ToDTO(tournament, teamCount)
            };
        }

        public async Task<TournamentResponseDTO> DeleteAsync(int id)
        {
            var tournament = await _context.Tournaments.FirstOrDefaultAsync(t => t.Id == id);

            if (tournament is null)
                return new TournamentResponseDTO { Message = "Tournament not found!" };

            if (tournament.Status == TournamentStatus.Running)
                return new TournamentResponseDTO { Message = "A running tournament cannot be deleted!" };

            _context.Tournaments.Remove(tournament);
            await _context.SaveChangesAsync();

            return new TournamentResponseDTO { IsSuccess = true, Message = "Tournament deleted successfully" };
        }

        private static bool IsRegistrationOpen(Tournament tournament)
        {
            var now = DateTime.UtcNow;
            return tournament.Status == TournamentStatus.Registration
                && now >= tournament.RegistrationOpenAt
                && now <= tournament.RegistrationCloseAt;
        }

        private static string BuildSlug(string value)
        {
            var lowered = value.Trim().ToLowerInvariant();
            var dashed = Regex.Replace(lowered, "[^a-z0-9]+", "-");
            return dashed.Trim('-');
        }

        private static TournamentDTO ToDTO(Tournament tournament, int teamCount) => new TournamentDTO
        {
            Id = tournament.Id,
            Name = tournament.Name,
            Slug = tournament.Slug,
            HasLowerBracket = tournament.HasLowerBracket,
            RegistrationOpenAt = tournament.RegistrationOpenAt,
            RegistrationCloseAt = tournament.RegistrationCloseAt,
            Status = tournament.Status.ToString(),
            BracketGeneratedAt = tournament.BracketGeneratedAt,
            TeamCount = teamCount,
            RegistrationOpen = IsRegistrationOpen(tournament),
            CreatedAt = tournament.CreatedAt
        };
    }
}