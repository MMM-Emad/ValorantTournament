using Microsoft.EntityFrameworkCore;
using ValorantTournament.Application.DTOs.MatchDTOs;
using ValorantTournament.Application.Interfaces.EntitiesInterfaces;
using ValorantTournament.Domain.Entites;
using ValorantTournament.Domain.Enums;
using ValorantTournament.Infrastructure.Persistence;

namespace ValorantTournament.Infrastructure.Services.EntitiesServices
{
    public class MatchService : IMatchService
    {
        private readonly AppDbContext _context;

        public MatchService(AppDbContext context)
        {
            _context = context;
        }

        public async Task<MatchListResponseDTO> GetByTournamentAsync(int tournamentId)
        {
            var matches = await _context.Matches
                .AsNoTracking()
                .Include(m => m.Round)
                .Include(m => m.Maps)
                .Include(m => m.Tournament)
                .Where(m => m.TournamentId == tournamentId)
                .OrderBy(m => m.Round!.IsLowerBracket)
                .ThenBy(m => m.Round!.RoundNumber)
                .ThenBy(m => m.PositionInRound)
                .ToListAsync();

            if (matches.Count == 0)
                return new MatchListResponseDTO { IsSuccess = true, Message = "No matches yet." };

            var teamNames = await _context.Teams
                .AsNoTracking()
                .Where(t => t.TournamentId == tournamentId)
                .ToDictionaryAsync(t => t.Id, t => t.Name);

            var logs = await _context.MatchResultLogs
                .AsNoTracking()
                .Where(l => l.Match!.TournamentId == tournamentId)
                .ToListAsync();

            var scores = MatchMapper.LatestScores(logs);
            var locked = MatchMapper.LockedMatches(matches);

            return new MatchListResponseDTO
            {
                IsSuccess = true,
                Message = "Matches loaded.",
                Matches = matches.Select(m => MatchMapper.ToDTO(m, teamNames, scores, locked)).ToList()
            };
        }

        public async Task<MatchResponseDTO> GetByIdAsync(int matchId)
        {
            var match = await _context.Matches
                .AsNoTracking()
                .Include(m => m.Round)
                .Include(m => m.Maps)
                .Include(m => m.Tournament)
                .FirstOrDefaultAsync(m => m.Id == matchId);

            if (match is null)
                return new MatchResponseDTO { IsSuccess = false, Message = "Match not found." };

            var siblings = await _context.Matches
                .AsNoTracking()
                .Where(m => m.TournamentId == match.TournamentId)
                .ToListAsync();

            var teamNames = await _context.Teams
                .AsNoTracking()
                .Where(t => t.TournamentId == match.TournamentId)
                .ToDictionaryAsync(t => t.Id, t => t.Name);

            var logs = await _context.MatchResultLogs
                .AsNoTracking()
                .Where(l => l.MatchId == match.Id)
                .ToListAsync();

            return new MatchResponseDTO
            {
                IsSuccess = true,
                Message = "Match loaded.",
                Match = MatchMapper.ToDTO(match, teamNames, MatchMapper.LatestScores(logs), MatchMapper.LockedMatches(siblings))
            };
        }

        public async Task<MatchResponseDTO> SetTimeAsync(int matchId, SetMatchTimeDTO setMatchTimeDTO)
        {
            var match = await _context.Matches.FirstOrDefaultAsync(m => m.Id == matchId);
            if (match is null)
                return new MatchResponseDTO { IsSuccess = false, Message = "Match not found." };

            match.ScheduledAt = setMatchTimeDTO.ScheduledAt;
            await _context.SaveChangesAsync();

            return await GetByIdAsync(matchId);
        }

        public async Task<MatchResponseDTO> EnterResultAsync(int matchId, EnterMatchResultDTO enterMatchResultDTO, string adminUserId)
        {
            var match = await _context.Matches
                .Include(m => m.Round)
                .FirstOrDefaultAsync(m => m.Id == matchId);

            if (match is null)
                return new MatchResponseDTO { IsSuccess = false, Message = "Match not found." };

            if (match.Status == MatchStatus.Bye)
                return new MatchResponseDTO { IsSuccess = false, Message = "This match is a bye, there is nothing to play." };

            if (match.TeamAId is null || match.TeamBId is null)
                return new MatchResponseDTO { IsSuccess = false, Message = "Both teams must be known before a result can be entered." };

            if (enterMatchResultDTO.TeamAScore < 0 || enterMatchResultDTO.TeamBScore < 0)
                return new MatchResponseDTO { IsSuccess = false, Message = "A score cannot be negative." };

            if (await IsLockedAsync(match))
                return new MatchResponseDTO
                {
                    IsSuccess = false,
                    Message = "A later match has already been played. Revert that result first."
                };

            int needed = match.BestOf / 2 + 1;
            int a = enterMatchResultDTO.TeamAScore;
            int b = enterMatchResultDTO.TeamBScore;

            bool aWins = a == needed && b < needed;
            bool bWins = b == needed && a < needed;

            if (!aWins && !bWins)
                return new MatchResponseDTO
                {
                    IsSuccess = false,
                    Message = $"A best of {match.BestOf} ends {needed}-0 up to {needed}-{needed - 1}."
                };

            int winnerId = aWins ? match.TeamAId.Value : match.TeamBId.Value;
            int loserId = aWins ? match.TeamBId.Value : match.TeamAId.Value;

            match.WinnerTeamId = winnerId;
            match.ScoreEnteredByAdminId = adminUserId;
            match.Status = MatchStatus.Done;
            match.ConfirmedAt = DateTime.UtcNow;

            _context.MatchResultLogs.Add(new MatchResultLog
            {
                MatchId = match.Id,
                EnteredByAdminId = adminUserId,
                TeamAScore = a,
                TeamBScore = b,
                WinnerTeamId = winnerId,
                ScreenshotUrl = enterMatchResultDTO.ScreenshotUrl,
                CreatedAt = DateTime.UtcNow
            });

            await _context.SaveChangesAsync();

            if (match.NextMatchId is not null)
                await BracketResolver.PlaceTeamAsync(_context, match.NextMatchId.Value, winnerId);

            if (match.LoserNextMatchId is not null)
                await BracketResolver.PlaceTeamAsync(_context, match.LoserNextMatchId.Value, loserId);

            await _context.SaveChangesAsync();
            await BracketResolver.ResolveAsync(_context, match.TournamentId);
            await SyncTournamentStatusAsync(match.TournamentId);

            return await GetByIdAsync(matchId);
        }

        public async Task<MatchResponseDTO> RevertResultAsync(int matchId, RevertMatchDTO revertMatchDTO, string adminUserId)
        {
            var match = await _context.Matches.FirstOrDefaultAsync(m => m.Id == matchId);

            if (match is null)
                return new MatchResponseDTO { IsSuccess = false, Message = "Match not found." };

            if (match.Status is not (MatchStatus.Done or MatchStatus.Forfeit))
                return new MatchResponseDTO { IsSuccess = false, Message = "Only a confirmed result can be reverted." };

            if (await IsLockedAsync(match))
                return new MatchResponseDTO
                {
                    IsSuccess = false,
                    Message = "A later match has already been played. Revert that result first."
                };

            var winnerId = match.WinnerTeamId;
            var loserId = winnerId == match.TeamAId ? match.TeamBId : match.TeamAId;

            if (match.NextMatchId is not null && winnerId is not null)
                await BracketResolver.RemoveTeamAsync(_context, match.NextMatchId.Value, winnerId.Value);

            if (match.LoserNextMatchId is not null && loserId is not null)
                await BracketResolver.RemoveTeamAsync(_context, match.LoserNextMatchId.Value, loserId.Value);

            match.WinnerTeamId = null;
            match.ConfirmedAt = null;
            match.ScoreEnteredByAdminId = null;
            match.Status = match.TeamAId is not null && match.TeamBId is not null
                ? MatchStatus.AwaitingResult
                : MatchStatus.Scheduled;

            // Append-only: a revert is recorded as an entry with no winner.
            _context.MatchResultLogs.Add(new MatchResultLog
            {
                MatchId = match.Id,
                EnteredByAdminId = adminUserId,
                TeamAScore = 0,
                TeamBScore = 0,
                WinnerTeamId = null,
                ScreenshotUrl = null,
                CreatedAt = DateTime.UtcNow
            });

            await _context.SaveChangesAsync();
            await SyncTournamentStatusAsync(match.TournamentId);

            return await GetByIdAsync(matchId);
        }

        public async Task<MatchResultLogListResponseDTO> GetResultLogAsync(int matchId)
        {
            var exists = await _context.Matches.AnyAsync(m => m.Id == matchId);
            if (!exists)
                return new MatchResultLogListResponseDTO { IsSuccess = false, Message = "Match not found." };

            var logs = await _context.MatchResultLogs
                .AsNoTracking()
                .Where(l => l.MatchId == matchId)
                .OrderByDescending(l => l.CreatedAt)
                .ThenByDescending(l => l.Id)
                .Select(l => new MatchResultLogDTO
                {
                    Id = l.Id,
                    TeamAScore = l.TeamAScore,
                    TeamBScore = l.TeamBScore,
                    WinnerTeamId = l.WinnerTeamId,
                    ScreenshotUrl = l.ScreenshotUrl,
                    EnteredByAdminId = l.EnteredByAdminId,
                    CreatedAt = l.CreatedAt
                })
                .ToListAsync();

            return new MatchResultLogListResponseDTO { IsSuccess = true, Message = "History loaded.", Logs = logs };
        }

        // Locked once a match fed by this one has been played: no silent cascade.
        private async Task<bool> IsLockedAsync(Match match)
        {
            var nextId = match.NextMatchId;
            var loserNextId = match.LoserNextMatchId;

            if (nextId is null && loserNextId is null) return false;

            return await _context.Matches.AnyAsync(m =>
                m.TournamentId == match.TournamentId &&
                (m.Id == nextId || m.Id == loserNextId) &&
                (m.Status == MatchStatus.Done || m.Status == MatchStatus.Forfeit));
        }

        private async Task SyncTournamentStatusAsync(int tournamentId)
        {
            var tournament = await _context.Tournaments.FirstOrDefaultAsync(t => t.Id == tournamentId);
            if (tournament is null) return;

            if (await BracketResolver.AllMatchesFinishedAsync(_context, tournamentId))
            {
                if (tournament.Status != TournamentStatus.Finished)
                {
                    tournament.Status = TournamentStatus.Finished;
                    await _context.SaveChangesAsync();
                }
                return;
            }

            if (tournament.Status == TournamentStatus.Registration)
            {
                tournament.Status = TournamentStatus.Running;
                await _context.SaveChangesAsync();
            }
        }
    }
}
