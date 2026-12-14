$ErrorActionPreference = 'Stop'
$root = (Get-Location).Path

$client = $root
if (-not (Test-Path (Join-Path $client 'src/pages/TournamentDetailPage.tsx'))) {
    $client = Join-Path $root 'client'
}
if (-not (Test-Path (Join-Path $client 'src/pages/TournamentDetailPage.tsx'))) {
    throw 'Run this from the repo root or from the client folder.'
}

$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$backup = Join-Path $client ".backup-$stamp"
foreach ($relative in @('src/types.ts', 'src/api/bracket.ts', 'src/pages/TournamentDetailPage.tsx')) {
    $destination = Join-Path $backup $relative
    New-Item -ItemType Directory -Force -Path (Split-Path $destination) | Out-Null
    Copy-Item (Join-Path $client $relative) $destination
}
Write-Host "Originals saved in .backup-$stamp"
Write-Host ''
$old = @'
  bracketGeneratedAt: string | null
  teamCount: number
'@
$new = @'
  bracketGeneratedAt: string | null
  bracketPublishedAt: string | null
  teamCount: number
'@
$path = Join-Path $client 'src/types.ts'
$text = [System.IO.File]::ReadAllText($path)
if (-not $text.Contains($old)) {
    throw "Edit 1 no longer matches src/types.ts. Nothing else was changed, restore from .backup-$stamp."
}
[System.IO.File]::WriteAllText($path, $text.Replace($old, $new))
Write-Host '  edit 1 applied to src/types.ts'

$old = @'
export async function setRoundTime(
'@
$new = @'
export async function publishBracket(tournamentId: number) {
  const { data } = await api.post<ApiEnvelope<BracketResponse>>(`/api/bracket/${tournamentId}/publish`)
  return data
}

export async function setRoundTime(
'@
$path = Join-Path $client 'src/api/bracket.ts'
$text = [System.IO.File]::ReadAllText($path)
if (-not $text.Contains($old)) {
    throw "Edit 2 no longer matches src/api/bracket.ts. Nothing else was changed, restore from .backup-$stamp."
}
[System.IO.File]::WriteAllText($path, $text.Replace($old, $new))
Write-Host '  edit 2 applied to src/api/bracket.ts'

$old = @'
import { generateBracket, getBracket, getStandings } from '../api/bracket'
'@
$new = @'
import { generateBracket, getBracket, getStandings, publishBracket } from '../api/bracket'
'@
$path = Join-Path $client 'src/pages/TournamentDetailPage.tsx'
$text = [System.IO.File]::ReadAllText($path)
if (-not $text.Contains($old)) {
    throw "Edit 3 no longer matches src/pages/TournamentDetailPage.tsx. Nothing else was changed, restore from .backup-$stamp."
}
[System.IO.File]::WriteAllText($path, $text.Replace($old, $new))
Write-Host '  edit 3 applied to src/pages/TournamentDetailPage.tsx'

$old = @'
  const [bracketError, setBracketError] = useState('')
'@
$new = @'
  const [bracketError, setBracketError] = useState('')
  const [bracketNote, setBracketNote] = useState('')
  const [bracketPublished, setBracketPublished] = useState(true)
'@
$path = Join-Path $client 'src/pages/TournamentDetailPage.tsx'
$text = [System.IO.File]::ReadAllText($path)
if (-not $text.Contains($old)) {
    throw "Edit 4 no longer matches src/pages/TournamentDetailPage.tsx. Nothing else was changed, restore from .backup-$stamp."
}
[System.IO.File]::WriteAllText($path, $text.Replace($old, $new))
Write-Host '  edit 4 applied to src/pages/TournamentDetailPage.tsx'

$old = @'
          const drawn = await getBracket(found.id).catch(() => null)
          if (alive) setBracket(drawn?.bracket ?? null)
'@
$new = @'
          const drawn = await getBracket(found.id).catch(() => null)
          if (alive) {
            setBracket(drawn?.bracket ?? null)
            setBracketNote(drawn?.bracket ? '' : drawn?.message ?? '')
            setBracketPublished(Boolean(drawn?.bracket?.bracketPublishedAt))
          }
'@
$path = Join-Path $client 'src/pages/TournamentDetailPage.tsx'
$text = [System.IO.File]::ReadAllText($path)
if (-not $text.Contains($old)) {
    throw "Edit 5 no longer matches src/pages/TournamentDetailPage.tsx. Nothing else was changed, restore from .backup-$stamp."
}
[System.IO.File]::WriteAllText($path, $text.Replace($old, $new))
Write-Host '  edit 5 applied to src/pages/TournamentDetailPage.tsx'

$old = @'
                  <EmptyState
                    title="Not drawn yet"
                    hint="The bracket is drawn at random once registration closes."
                  />
'@
$new = @'
                  <EmptyState
                    title={bracketNote ? 'Not published yet' : 'Not drawn yet'}
                    hint={bracketNote || 'The bracket is drawn at random once registration closes.'}
                  />
'@
$path = Join-Path $client 'src/pages/TournamentDetailPage.tsx'
$text = [System.IO.File]::ReadAllText($path)
if (-not $text.Contains($old)) {
    throw "Edit 6 no longer matches src/pages/TournamentDetailPage.tsx. Nothing else was changed, restore from .backup-$stamp."
}
[System.IO.File]::WriteAllText($path, $text.Replace($old, $new))
Write-Host '  edit 6 applied to src/pages/TournamentDetailPage.tsx'

$old = @'
                  {isAdmin && (
                    <div className="flex flex-wrap items-center gap-3">
                      <Button
                        size="sm"
                        variant="ghost"
                        disabled={busy}
                        onClick={async () => {
                          if (!window.confirm('Redraw the whole bracket? This only works while no match has been played.')) return
'@
$new = @'
                  {isAdmin && !bracketPublished && (
                    <div className="flex flex-wrap items-center gap-3">
                      <Button
                        size="sm"
                        variant="ghost"
                        disabled={busy}
                        onClick={async () => {
                          if (!window.confirm('Redraw the whole bracket? This only works while no match has been played.')) return
'@
$path = Join-Path $client 'src/pages/TournamentDetailPage.tsx'
$text = [System.IO.File]::ReadAllText($path)
if (-not $text.Contains($old)) {
    throw "Edit 7 no longer matches src/pages/TournamentDetailPage.tsx. Nothing else was changed, restore from .backup-$stamp."
}
[System.IO.File]::WriteAllText($path, $text.Replace($old, $new))
Write-Host '  edit 7 applied to src/pages/TournamentDetailPage.tsx'

$old = @'
                      <span className="text-xs text-val-muted">
                        Redrawing is refused once a match has been played.
                      </span>
                    </div>
                  )}
'@
$new = @'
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
$path = Join-Path $client 'src/pages/TournamentDetailPage.tsx'
$text = [System.IO.File]::ReadAllText($path)
if (-not $text.Contains($old)) {
    throw "Edit 8 no longer matches src/pages/TournamentDetailPage.tsx. Nothing else was changed, restore from .backup-$stamp."
}
[System.IO.File]::WriteAllText($path, $text.Replace($old, $new))
Write-Host '  edit 8 applied to src/pages/TournamentDetailPage.tsx'

$old = @'
              <EmptyState title="No matches yet" hint="They show up here once the bracket is drawn." />
'@
$new = @'
              <EmptyState title="No matches yet" hint={bracketNote || 'They show up here once the bracket is drawn.'} />
'@
$path = Join-Path $client 'src/pages/TournamentDetailPage.tsx'
$text = [System.IO.File]::ReadAllText($path)
if (-not $text.Contains($old)) {
    throw "Edit 9 no longer matches src/pages/TournamentDetailPage.tsx. Nothing else was changed, restore from .backup-$stamp."
}
[System.IO.File]::WriteAllText($path, $text.Replace($old, $new))
Write-Host '  edit 9 applied to src/pages/TournamentDetailPage.tsx'

Write-Host ''
Write-Host 'Done. Run npm run build, then restart the dev server if it is running.'
