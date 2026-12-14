$ErrorActionPreference = 'Stop'
$root = (Get-Location).Path

$client = $root
if (-not (Test-Path (Join-Path $client 'src/pages/TeamPage.tsx'))) {
    $client = Join-Path $root 'client'
}
if (-not (Test-Path (Join-Path $client 'src/pages/TeamPage.tsx'))) {
    throw 'Run this from the repo root or from the client folder.'
}

function Apply-Edit {
    param([string]$Path, [string]$Label, [string]$Old, [string]$New)

    if (-not (Test-Path $Path)) { Write-Host "  MISS $Label (file not found)"; return $false }

    $text = [System.IO.File]::ReadAllText($Path)
    $crlf = $text.Contains("`r`n")

    # Compare on normalised line endings: the repo is LF, a Windows checkout is CRLF.
    $lf = $text.Replace("`r`n", "`n")
    $oldLf = $Old.Replace("`r`n", "`n")
    $newLf = $New.Replace("`r`n", "`n")

    if ($lf.Contains($newLf)) { Write-Host "  skip $Label (already applied)"; return $true }
    if (-not $lf.Contains($oldLf)) { Write-Host "  MISS $Label"; return $false }

    $result = $lf.Replace($oldLf, $newLf)
    if ($crlf) { $result = $result.Replace("`n", "`r`n") }

    [System.IO.File]::WriteAllText($Path, $result)
    Write-Host "  ok   $Label"
    return $true
}

$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$backup = Join-Path $client ".backup-$stamp"
foreach ($relative in @('src/types.ts', 'src/api/bracket.ts', 'src/pages/TournamentDetailPage.tsx', 'src/pages/TeamPage.tsx', 'src/components/BracketView.tsx')) {
    $source = Join-Path $client $relative
    if (-not (Test-Path $source)) { continue }
    $destination = Join-Path $backup $relative
    New-Item -ItemType Directory -Force -Path (Split-Path $destination) | Out-Null
    Copy-Item $source $destination
}
Write-Host "Originals saved in .backup-$stamp"
Write-Host ''

$failed = @()
$ok = Apply-Edit -Path (Join-Path $client 'src/types.ts') -Label 'types: bracketPublishedAt' -Old @'
  bracketGeneratedAt: string | null
  teamCount: number
  upperBracket: BracketRound[]
'@ -New @'
  bracketGeneratedAt: string | null
  bracketPublishedAt: string | null
  teamCount: number
  upperBracket: BracketRound[]
'@
if (-not $ok) { $failed += 'types: bracketPublishedAt' }

$ok = Apply-Edit -Path (Join-Path $client 'src/api/bracket.ts') -Label 'api/bracket: publishBracket' -Old @'
export async function setRoundTime(
'@ -New @'
export async function publishBracket(tournamentId: number) {
  const { data } = await api.post<ApiEnvelope<BracketResponse>>(`/api/bracket/${tournamentId}/publish`)
  return data
}

export async function setRoundTime(
'@
if (-not $ok) { $failed += 'api/bracket: publishBracket' }

$ok = Apply-Edit -Path (Join-Path $client 'src/pages/TournamentDetailPage.tsx') -Label 'page: import publishBracket' -Old @'
import { generateBracket, getBracket, getStandings } from '../api/bracket'
'@ -New @'
import { generateBracket, getBracket, getStandings, publishBracket } from '../api/bracket'
'@
if (-not $ok) { $failed += 'page: import publishBracket' }

$ok = Apply-Edit -Path (Join-Path $client 'src/pages/TournamentDetailPage.tsx') -Label 'page: bracket state' -Old @'
  const [bracketError, setBracketError] = useState('')
'@ -New @'
  const [bracketError, setBracketError] = useState('')
  const [bracketNote, setBracketNote] = useState('')
  const [bracketPublished, setBracketPublished] = useState(true)
'@
if (-not $ok) { $failed += 'page: bracket state' }

$ok = Apply-Edit -Path (Join-Path $client 'src/pages/TournamentDetailPage.tsx') -Label 'page: loader note' -Old @'
          const drawn = await getBracket(found.id).catch(() => null)
          if (alive) setBracket(drawn?.bracket ?? null)
'@ -New @'
          const drawn = await getBracket(found.id).catch(() => null)
          if (alive) {
            setBracket(drawn?.bracket ?? null)
            setBracketNote(drawn?.bracket ? '' : drawn?.message ?? '')
            setBracketPublished(Boolean(drawn?.bracket?.bracketPublishedAt))
          }
'@
if (-not $ok) { $failed += 'page: loader note' }

$ok = Apply-Edit -Path (Join-Path $client 'src/pages/TournamentDetailPage.tsx') -Label 'page: empty state text' -Old @'
                  <EmptyState
                    title="Not drawn yet"
                    hint="The bracket is drawn at random once registration closes."
                  />
'@ -New @'
                  <EmptyState
                    title={bracketNote ? 'Not published yet' : 'Not drawn yet'}
                    hint={bracketNote || 'The bracket is drawn at random once registration closes.'}
                  />
'@
if (-not $ok) { $failed += 'page: empty state text' }

$ok = Apply-Edit -Path (Join-Path $client 'src/pages/TournamentDetailPage.tsx') -Label 'page: redraw only while unpublished' -Old @'
                  {isAdmin && (
                    <div className="flex flex-wrap items-center gap-3">
                      <Button
                        size="sm"
                        variant="ghost"
                        disabled={busy}
                        onClick={async () => {
                          if (!window.confirm('Redraw the whole bracket? This only works while no match has been played.')) return
'@ -New @'
                  {isAdmin && !bracketPublished && (
                    <div className="flex flex-wrap items-center gap-3">
                      <Button
                        size="sm"
                        variant="ghost"
                        disabled={busy}
                        onClick={async () => {
                          if (!window.confirm('Redraw the whole bracket? This only works while no match has been played.')) return
'@
if (-not $ok) { $failed += 'page: redraw only while unpublished' }

$ok = Apply-Edit -Path (Join-Path $client 'src/pages/TournamentDetailPage.tsx') -Label 'page: publish button' -Old @'
                      <span className="text-xs text-val-muted">
                        Redrawing is refused once a match has been played.
                      </span>
                    </div>
                  )}
'@ -New @'
                      <span className="text-xs text-val-muted">
                        Redrawing is refused once a match has been played.
                      </span>
                    </div>
                  )}

                  {isAdmin && !bracketPublished && (
                    <div className="flex flex-wrap items-center gap-3 border border-val-red/40 bg-val-red/5 px-4 py-3">
                      <Button
                        size="sm"
                        disabled={busy}
                        onClick={async () => {
                          if (!window.confirm('Publish the bracket? Players will see it, and it can no longer be redrawn.')) return
                          setBusy(true)
                          setBracketError('')
                          try {
                            await publishBracket(tournament.id)
                            const fresh = await getBracket(tournament.id)
                            setBracket(fresh.bracket)
                            setBracketPublished(Boolean(fresh.bracket?.bracketPublishedAt))
                            setBracketNote('')
                            const played = await listMatches(tournament.id).catch(() => [] as Match[])
                            setMatches(played)
                          } catch (e) {
                            setBracketError(e instanceof Error ? e.message : 'Could not publish the bracket.')
                          } finally {
                            setBusy(false)
                          }
                        }}
                      >
                        Publish bracket
                      </Button>
                      <span className="text-xs text-val-muted">
                        Players cannot see the bracket or the matches until you publish, and redrawing stops after that.
                      </span>
                    </div>
                  )}
'@
if (-not $ok) { $failed += 'page: publish button' }

$ok = Apply-Edit -Path (Join-Path $client 'src/pages/TournamentDetailPage.tsx') -Label 'page: matches empty hint' -Old @'
              <EmptyState title="No matches yet" hint="They show up here once the bracket is drawn." />
'@ -New @'
              <EmptyState title="No matches yet" hint={bracketNote || 'They show up here once the bracket is drawn.'} />
'@
if (-not $ok) { $failed += 'page: matches empty hint' }

$ok = Apply-Edit -Path (Join-Path $client 'src/types.ts') -Label 'types: tournamentStatus' -Old @'
  tournamentId: number
  tournamentName: string
  name: string
'@ -New @'
  tournamentId: number
  tournamentName: string
  tournamentStatus: string
  name: string
'@
if (-not $ok) { $failed += 'types: tournamentStatus' }

$ok = Apply-Edit -Path (Join-Path $client 'src/pages/TeamPage.tsx') -Label 'team page: rosterOpen' -Old @'
        const isCaptain = team.captainUserId === user?.id
'@ -New @'
        const isCaptain = team.captainUserId === user?.id
        // Once the tournament leaves registration the roster is frozen.
        const rosterOpen = team.tournamentStatus === 'Registration'
'@
if (-not $ok) { $failed += 'team page: rosterOpen' }

$ok = Apply-Edit -Path (Join-Path $client 'src/pages/TeamPage.tsx') -Label 'team page: hide member remove' -Old @'
                      {isCaptain && player.userId !== user?.id && (
'@ -New @'
                      {isCaptain && rosterOpen && player.userId !== user?.id && (
'@
if (-not $ok) { $failed += 'team page: hide member remove' }

$ok = Apply-Edit -Path (Join-Path $client 'src/pages/TeamPage.tsx') -Label 'team page: lock note and buttons' -Old @'
              <div className="mt-6 flex flex-wrap gap-2 border-t border-line-soft pt-5">
                {isCaptain ? (
                  <Button
                    size="sm"
                    variant="ghost"
                    disabled={busy}
                    onClick={() => run(() => deleteTeam(team.id), 'Team removed.')}
                  >
                    Remove team
                  </Button>
                ) : (
                  <Button
                    size="sm"
                    variant="ghost"
                    disabled={busy}
                    onClick={() => run(() => leaveTeam(team.id), 'You left the team.')}
                  >
                    Leave team
                  </Button>
                )}
'@ -New @'
              <div className="mt-6 flex flex-wrap gap-2 border-t border-line-soft pt-5">
                {!rosterOpen && (
                  <p className="w-full text-xs text-val-muted">
                    The roster is locked because the tournament has started. No adding, removing or leaving.
                  </p>
                )}
                {isCaptain && rosterOpen && (
                  <Button
                    size="sm"
                    variant="ghost"
                    disabled={busy}
                    onClick={() => run(() => deleteTeam(team.id), 'Team removed.')}
                  >
                    Remove team
                  </Button>
                )}
                {!isCaptain && rosterOpen && (
                  <Button
                    size="sm"
                    variant="ghost"
                    disabled={busy}
                    onClick={() => run(() => leaveTeam(team.id), 'You left the team.')}
                  >
                    Leave team
                  </Button>
                )}
'@
if (-not $ok) { $failed += 'team page: lock note and buttons' }

$ok = Apply-Edit -Path (Join-Path $client 'src/components/BracketView.tsx') -Label 'bracket: grand final round id' -Old @'
function RoundColumn({ round, onSaved }: { round: BracketRound; onSaved: () => void }) {
  const isAdmin = session.isAdmin()
'@ -New @'
function RoundColumn({ round, onSaved }: { round: BracketRound; onSaved: () => void }) {
  const isAdmin = session.isAdmin()
  // The grand final is drawn as its own column with a synthetic id, so its real round id
  // comes from the match itself.
  const roundId = round.id > 0 ? round.id : round.matches[0]?.roundId
'@
if (-not $ok) { $failed += 'bracket: grand final round id' }

$ok = Apply-Edit -Path (Join-Path $client 'src/components/BracketView.tsx') -Label 'bracket: save uses real round id' -Old @'
      await setRoundTime(round.id, next)
'@ -New @'
      await setRoundTime(roundId!, next)
'@
if (-not $ok) { $failed += 'bracket: save uses real round id' }

$ok = Apply-Edit -Path (Join-Path $client 'src/components/BracketView.tsx') -Label 'bracket: editor shows for grand final' -Old @'
        {isAdmin && round.id > 0 && (
'@ -New @'
        {isAdmin && roundId !== undefined && (
'@
if (-not $ok) { $failed += 'bracket: editor shows for grand final' }

Write-Host ''
if ($failed.Count -gt 0) {
    Write-Host 'Some edits did not match:'
    $failed | ForEach-Object { Write-Host "  - $_" }
    Write-Host ''
    Write-Host "Everything else was applied. Send me this list and I will adjust the missing ones. Backups are in .backup-$stamp."
    exit 1
}

Write-Host 'All edits applied. Run npm run build.'
