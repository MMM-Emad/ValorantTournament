# Admin team rename + the Date.now() render warning.
# Run from the repository root:
#   powershell -ExecutionPolicy Bypass -File .\admin-rename.ps1
#
# ASCII only on purpose: PowerShell 5.1 mangles non-ASCII here.
# It prints the label and the size of each anchor it matched. If an anchor is
# missing, or the text came out empty, it stops by name instead of skipping.
#
# Backend: no migration. Build, then push.

$ErrorActionPreference = 'Stop'

$applied = 0
$skipped = 0

function Get-Eol([string]$text) {
    if ($text.Contains("`r`n")) { return "`r`n" }
    return "`n"
}

function Convert-ToEol([string]$text, [string]$eol) {
    $t = $text.Replace("`r`n", "`n")
    if ($eol -ne "`n") { $t = $t.Replace("`n", $eol) }
    return $t
}

$edits = @(
    @{
        Path  = 'ValorantTournament.Application/Interfaces/EntitiesInterfaces/ITeamService.cs'
        Label = 'interface: admin rename'
        Old   = @'
        Task<TeamResponseDTO> UpdateAsync(int id, UpdateTeamDTO updateTeamDTO, string userId);
'@
        New   = @'
        Task<TeamResponseDTO> UpdateAsync(int id, UpdateTeamDTO updateTeamDTO, string userId);

        // The captain's rename is gated on the registration window, so a name typo
        // noticed after it closes has no other way out. An admin of the team's
        // tournament may still fix it, until the tournament is finished.
        Task<TeamResponseDTO> RenameAsAdminAsync(int id, UpdateTeamDTO updateTeamDTO, bool canManage);
'@
    },
    @{
        Path  = 'ValorantTournament.Infrastructure/Services/EntitiesServices/TeamService.cs'
        Label = 'service: admin rename'
        Old   = @'
        public async Task<TeamResponseDTO> DeleteAsync(int id, string userId, bool canManage)
'@
        New   = @'
        // The admin's way out of a locked name. Deliberately not IsRegistrationOpen:
        // the whole point is that this one still works after registration closed.
        // The unique index stays the real guard on the name, exactly as above.
        public async Task<TeamResponseDTO> RenameAsAdminAsync(int id, UpdateTeamDTO updateTeamDTO, bool canManage)
        {
            var team = await LoadTeamAsync(id);

            if (team is null)
                return new TeamResponseDTO { Message = "Team not found!" };

            if (!canManage)
                return new TeamResponseDTO { Message = "Only an admin of this tournament can rename this team!" };

            if (team.Tournament is null)
                return new TeamResponseDTO { Message = "Team not found!" };

            if (team.Tournament.Status == TournamentStatus.Finished)
                return new TeamResponseDTO { Message = "The team name is locked once the tournament is finished!" };

            var name = updateTeamDTO.Name.Trim();

            if (name.Length < 2)
                return new TeamResponseDTO { Message = "The team name is too short!" };

            if (await _context.Teams.AnyAsync(t => t.TournamentId == team.TournamentId && t.Id != team.Id && t.Name == name))
                return new TeamResponseDTO { Message = "A team with this name is already in this tournament!" };

            team.Name = name;
            try
            {
                await _context.SaveChangesAsync();
            }
            catch (DbUpdateConcurrencyException)
            {
                return new TeamResponseDTO { Message = "Someone else changed this team at the same time. Reload the page and try again." };
            }
            catch (DbUpdateException)
            {
                return new TeamResponseDTO { Message = "A team with this name is already in this tournament!" };
            }

            var users = await LoadUsersAsync(new List<Team> { team });

            return new TeamResponseDTO
            {
                IsSuccess = true,
                Message = "Team name updated",
                Team = ToDTO(team, users)
            };
        }

        public async Task<TeamResponseDTO> DeleteAsync(int id, string userId, bool canManage)
'@
    },
    @{
        Path  = 'ValorantTournament.API/Controllers/TeamController.cs'
        Label = 'controller: admin rename endpoint'
        Old   = @'
        [Authorize]
        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Delete(int id)
'@
        New   = @'
        // A main admin or this team's tournament admin. Same scope helper the delete
        // endpoint uses, and the service re-checks the finished lock.
        [Authorize]
        [HttpPut("{id:int}/name")]
        public async Task<IActionResult> Rename(int id, [FromBody] UpdateTeamDTO updateTeamDTO)
        {
            var userId = CurrentUserId;

            if (userId is null)
                return Unauthorized(ApiResponse.Unauthorized(new List<string> { "You are not authorized. Please log in." }));

            var canManage = await _tournamentAdmins.CanManageTeamAsync(id, userId);
            var result = await _teamService.RenameAsAdminAsync(id, updateTeamDTO, canManage);

            if (!result.IsSuccess)
            {
                if (result.Message == "Team not found!")
                {
                    var notFound = ApiResponse.NotFound(result.Message);
                    return NotFound(notFound);
                }

                var badRequest = ApiResponse.BadRequest(new List<string> { result.Message });
                return BadRequest(badRequest);
            }

            var response = ApiResponse.Success(result, "Team name updated");
            return Ok(response);
        }

        [Authorize]
        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Delete(int id)
'@
    },
    @{
        Path  = 'client/src/components/Countdown.tsx'
        Label = 'countdown: registration state leaf'
        Old   = @'
export function Countdown({ target, label, pastLabel, className = '' }: CountdownProps) {
'@
        New   = @'
// "Registration not open" vs "Registration closed". Reading the clock in the page
// body made the whole detail page re-render every second (and the React compiler
// skip it); as a leaf on the shared tick, only this label updates.
export function RegistrationState({ openAt }: { openAt: string }) {
  const now = useNow()
  const opens = new Date(openAt).getTime()
  if (Number.isNaN(opens)) return null
  return <>{opens > now ? 'Registration not open' : 'Registration closed'}</>
}

export function Countdown({ target, label, pastLabel, className = '' }: CountdownProps) {
'@
    },
    @{
        Path  = 'client/src/pages/TournamentDetailPage.tsx'
        Label = 'detail page: import the leaf'
        Old   = @'
import { RegistrationCountdown, formatDate, formatOf } from '../components/TournamentCard'
'@
        New   = @'
import { RegistrationCountdown, formatDate, formatOf } from '../components/TournamentCard'
import { RegistrationState } from '../components/Countdown'
'@
    },
    @{
        Path  = 'client/src/pages/TournamentDetailPage.tsx'
        Label = 'detail page: no clock read during render'
        Old   = @'
                  <span className="text-xs uppercase tracking-[0.2em] text-val-muted">
                    {new Date(tournament.registrationOpenAt).getTime() > Date.now()
                      ? 'Registration not open'
                      : 'Registration closed'}
                  </span>
'@
        New   = @'
                  <span className="text-xs uppercase tracking-[0.2em] text-val-muted">
                    <RegistrationState openAt={tournament.registrationOpenAt} />
                  </span>
'@
    },
    @{
        Path  = 'client/src/api/teams.ts'
        Label = 'api: rename team as admin'
        Old   = @'
export async function updateTeam(id: number, name: string) {
  return put<unknown>(`/api/team/${id}`, { name })
}
'@
        New   = @'
export async function updateTeam(id: number, name: string) {
  return put<unknown>(`/api/team/${id}`, { name })
}

// The admin path: still works after registration closed, which is when a captain
// can no longer fix the name themselves.
export async function renameTeam(id: number, name: string) {
  return put<unknown>(`/api/team/${id}/name`, { name })
}
'@
    },
    @{
        Path  = 'client/src/pages/TournamentDetailPage.tsx'
        Label = 'detail page: import Field'
        Old   = @'
import { Button, Chip, EmptyState, Panel, PanelSkeleton, SectionTitle, ShareIcon, Skeleton, SkeletonRegion, TrophyIcon, matchStatusLabel } from '../components/ui'
'@
        New   = @'
import { Button, Chip, EmptyState, Field, Panel, PanelSkeleton, SectionTitle, ShareIcon, Skeleton, SkeletonRegion, TrophyIcon, matchStatusLabel } from '../components/ui'
'@
    },
    @{
        Path  = 'client/src/pages/TournamentDetailPage.tsx'
        Label = 'detail page: import renameTeam'
        Old   = @'
import { approveWithdrawal, rejectWithdrawal } from '../api/teams'
'@
        New   = @'
import { approveWithdrawal, rejectWithdrawal, renameTeam } from '../api/teams'
'@
    },
    @{
        Path  = 'client/src/pages/TournamentDetailPage.tsx'
        Label = 'detail page: rename state'
        Old   = @'
  const [teamError, setTeamError] = useState('')
'@
        New   = @'
  const [teamError, setTeamError] = useState('')
  // Which team's name the admin is editing, keyed by id so two cards never share it.
  const [renamingTeamId, setRenamingTeamId] = useState<number | null>(null)
  const [teamNameDraft, setTeamNameDraft] = useState('')
'@
    },
    @{
        Path  = 'client/src/pages/TournamentDetailPage.tsx'
        Label = 'detail page: save handler'
        Old   = @'
  const decideWithdrawal = async (teamId: number, approve: boolean) => {
'@
        New   = @'
  const saveTeamName = async (teamId: number) => {
    const next = teamNameDraft.trim()
    if (!next) return
    setBusy(true)
    setTeamError('')
    try {
      await renameTeam(teamId, next)
      toast.success('Team name updated.')
      setRenamingTeamId(null)
      setReloadKey((key) => key + 1)
    } catch (e) {
      setTeamError(e instanceof Error ? errorMessage(e) : 'That did not work.')
    } finally {
      setBusy(false)
    }
  }

  const decideWithdrawal = async (teamId: number, approve: boolean) => {
'@
    },
    @{
        Path  = 'client/src/pages/TournamentDetailPage.tsx'
        Label = 'detail page: rename control'
        Old   = @'
                    <ul className="mt-4 space-y-1.5 border-t border-line-soft pt-3 text-xs text-val-white/55">
'@
        New   = @'
                    {isAdmin && tournament.status !== 'Finished' && (
                      <div className="mt-3 border-t border-line-soft pt-3">
                        {renamingTeamId === team.id ? (
                          <form
                            className="flex flex-wrap items-end gap-2"
                            onSubmit={(event) => {
                              event.preventDefault()
                              void saveTeamName(team.id)
                            }}
                          >
                            <div className="min-w-40 flex-1">
                              <Field
                                label="Team name"
                                required
                                maxLength={50}
                                value={teamNameDraft}
                                onChange={(e) => setTeamNameDraft(e.target.value)}
                              />
                            </div>
                            <Button
                              type="submit"
                              size="sm"
                              disabled={busy || !teamNameDraft.trim() || teamNameDraft.trim() === team.name}
                            >
                              Save
                            </Button>
                            <Button
                              type="button"
                              size="sm"
                              variant="ghost"
                              disabled={busy}
                              onClick={() => setRenamingTeamId(null)}
                            >
                              Cancel
                            </Button>
                          </form>
                        ) : (
                          <button
                            type="button"
                            className="text-[12px] font-bold uppercase tracking-[0.14em] text-val-muted hover:text-val-white"
                            onClick={() => {
                              setTeamNameDraft(team.name)
                              setRenamingTeamId(team.id)
                            }}
                          >
                            Rename team
                          </button>
                        )}
                      </div>
                    )}
                    <ul className="mt-4 space-y-1.5 border-t border-line-soft pt-3 text-xs text-val-white/55">
'@
    }
)

foreach ($edit in $edits) {
    $label = $edit.Label
    $path  = $edit.Path

    if ([string]::IsNullOrEmpty($edit.Old) -or [string]::IsNullOrEmpty($edit.New)) {
        throw "Edit '$label' parsed empty. Nothing was written; send me this message."
    }

    if (-not (Test-Path -LiteralPath $path)) {
        throw "Not found: $path. Run this script from the repository root."
    }

    $full = (Resolve-Path -LiteralPath $path).ProviderPath

    $bytes  = [System.IO.File]::ReadAllBytes($full)
    $hasBom = $bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF
    $raw    = [System.IO.File]::ReadAllText($full)
    $eol    = Get-Eol $raw

    $oldText = $edit.Old.TrimEnd("`r", "`n")
    $newText = $edit.New.TrimEnd("`r", "`n")
    $old     = Convert-ToEol $oldText $eol
    $new     = Convert-ToEol $newText $eol

    if ($raw.Contains($new)) {
        Write-Host ("SKIP  {0}  [{1}]  already there" -f $label, $path)
        $skipped = $skipped + 1
        continue
    }

    if (-not $raw.Contains($old)) {
        throw "Anchor not found in $path for '$label'. Nothing was written to this file."
    }

    $updated  = $raw.Replace($old, $new)
    $encoding = New-Object System.Text.UTF8Encoding($hasBom)
    [System.IO.File]::WriteAllText($full, $updated, $encoding)

    Write-Host ("OK    {0}  [{1}]  {2} chars replaced" -f $label, $path, $old.Length)
    $applied = $applied + 1
}

Write-Host ""
Write-Host ("Applied {0}, skipped {1}." -f $applied, $skipped)
Write-Host "Next: build the backend and the client, then push. No migration needed."
