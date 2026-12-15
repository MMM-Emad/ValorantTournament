# Veto side pick - frontend edits (veto.ts, types.ts, VetoPage.tsx)
# Safe to run more than once: edits already applied are skipped.
# Backups go to %TEMP%, never inside the repo.

param([string]$Root = "")

$ErrorActionPreference = 'Stop'

function Find-RepoRoot {
    param([string]$Hint)
    $candidates = @()
    if ($Hint) { $candidates += $Hint }
    $candidates += (Get-Location).Path
    if ($PSScriptRoot) { $candidates += $PSScriptRoot }
    foreach ($c in $candidates) {
        if (Test-Path (Join-Path $c 'client\src\pages\VetoPage.tsx')) { return (Resolve-Path $c).Path }
    }
    return $null
}

$root = Find-RepoRoot $Root
if (-not $root) {
    Write-Host "Could not find the repo (client\src\pages\VetoPage.tsx)." -ForegroundColor Red
    Write-Host "Run this from the repo folder, or: .\veto-sides-frontend.ps1 -Root C:\path\to\repo" -ForegroundColor Yellow
    exit 1
}

Write-Host ("Repo: " + $root) -ForegroundColor Cyan

$vetoApi   = Join-Path $root 'client\src\api\veto.ts'
$typesFile = Join-Path $root 'client\src\types.ts'
$vetoPage  = Join-Path $root 'client\src\pages\VetoPage.tsx'

foreach ($p in @($vetoApi, $typesFile, $vetoPage)) {
    if (-not (Test-Path $p)) { Write-Host ("Missing file: " + $p) -ForegroundColor Red; exit 1 }
}

$backupDir = Join-Path $env:TEMP ("vt-veto-backup-" + (Get-Date -Format 'yyyyMMdd-HHmmss'))
New-Item -ItemType Directory -Force -Path $backupDir | Out-Null
Copy-Item $vetoApi   (Join-Path $backupDir 'veto.ts')      -Force
Copy-Item $typesFile (Join-Path $backupDir 'types.ts')     -Force
Copy-Item $vetoPage  (Join-Path $backupDir 'VetoPage.tsx') -Force
Write-Host ("Backup: " + $backupDir) -ForegroundColor DarkGray
Write-Host ""

function Read-Norm {
    param([string]$Path)
    $raw = [System.IO.File]::ReadAllText($Path)
    return @{ Text = ($raw -replace "`r`n", "`n"); CRLF = $raw.Contains("`r`n") }
}

function Write-Norm {
    param([string]$Path, [string]$Text, [bool]$CRLF)
    $out = if ($CRLF) { $Text -replace "`n", "`r`n" } else { $Text }
    [System.IO.File]::WriteAllText($Path, $out, (New-Object System.Text.UTF8Encoding($false)))
}

$script:applied = 0
$script:skipped = 0

function Apply-Edit {
    param([string]$Path, [string]$Old, [string]$New, [string]$Label)

    $Old = $Old -replace "`r`n", "`n"
    $New = $New -replace "`r`n", "`n"

    $f = Read-Norm $Path

    if ($f.Text.Contains($New)) {
        Write-Host ("SKIP  " + $Label + " (already applied)") -ForegroundColor DarkGray
        $script:skipped++
        return
    }

    $count = ([regex]::Matches($f.Text, [regex]::Escape($Old))).Count
    if ($count -ne 1) {
        Write-Host ("FAILED  " + $Label + " -> found " + $count + " matching blocks in " + (Split-Path $Path -Leaf)) -ForegroundColor Red
        Write-Host "Stop here and send me this line. Your file is untouched." -ForegroundColor Yellow
        exit 1
    }

    Write-Norm $Path ($f.Text.Replace($Old, $New)) $f.CRLF
    Write-Host ("OK    " + $Label) -ForegroundColor Green
    $script:applied++
}

# ------------------------------------------------------------------
# 1) client/src/api/veto.ts
# ------------------------------------------------------------------
Apply-Edit -Path $vetoApi -Label "veto.ts: actVeto takes an optional side" -Old @'
export async function actVeto(matchId: number, stepNumber: number, mapId: number) {
  const { data } = await api.post<ApiEnvelope<VetoResponse>>(`/api/veto/${matchId}/steps/${stepNumber}`, {
    mapId,
  })
  return data
}
'@ -New @'
export async function actVeto(matchId: number, stepNumber: number, mapId: number, side?: 'Attack' | 'Defense') {
  const { data } = await api.post<ApiEnvelope<VetoResponse>>(`/api/veto/${matchId}/steps/${stepNumber}`, {
    mapId,
    side,
  })
  return data
}
'@

# ------------------------------------------------------------------
# 2) client/src/types.ts
# ------------------------------------------------------------------
Apply-Edit -Path $typesFile -Label "types.ts: MatchMap.pickedSide" -Old @'
  sidePickedByTeamId: number | null
  winnerTeamId: number | null
'@ -New @'
  sidePickedByTeamId: number | null
  pickedSide: 'Attack' | 'Defense' | null
  winnerTeamId: number | null
'@

Apply-Edit -Path $typesFile -Label "types.ts: VetoStep side + SidePick" -Old @'
  action: 'Ban' | 'Pick'
  mapId: number | null
  mapName: string | null
  actedAt: string | null
'@ -New @'
  action: 'Ban' | 'Pick' | 'SidePick'
  mapId: number | null
  mapName: string | null
  side: 'Attack' | 'Defense' | null
  actedAt: string | null
'@

Apply-Edit -Path $typesFile -Label "types.ts: VetoMapResult.pickedSide" -Old @'
  sidePickedByTeamId: number | null
}
'@ -New @'
  sidePickedByTeamId: number | null
  pickedSide: 'Attack' | 'Defense' | null
}
'@

Apply-Edit -Path $typesFile -Label "types.ts: Veto.currentStepAction" -Old @'
  currentStepAction: 'Ban' | 'Pick' | null
'@ -New @'
  currentStepAction: 'Ban' | 'Pick' | 'SidePick' | null
'@

# ------------------------------------------------------------------
# 3) client/src/pages/VetoPage.tsx
# ------------------------------------------------------------------
Apply-Edit -Path $vetoPage -Label "VetoPage: act() passes the side" -Old @'
  async function act(mapId: number) {
    if (!veto) return
    setBusy(true)
    setError('')
    try {
      await actVeto(matchId, veto.currentStepNumber, mapId)
'@ -New @'
  async function act(mapId: number, side?: 'Attack' | 'Defense') {
    if (!veto) return
    setBusy(true)
    setError('')
    try {
      await actVeto(matchId, veto.currentStepNumber, mapId, side)
'@

Apply-Edit -Path $vetoPage -Label "VetoPage: step label says chooses a side" -Old @'
                <span className="text-val-red">
                  {veto.currentStepAction === 'Ban' ? 'bans a map' : 'picks a map'}
                </span>
'@ -New @'
                <span className="text-val-red">
                  {veto.currentStepAction === 'Ban'
                    ? 'bans a map'
                    : veto.currentStepAction === 'SidePick'
                      ? 'chooses a side'
                      : 'picks a map'}
                </span>
'@

Apply-Edit -Path $vetoPage -Label "VetoPage: Attack/Defense buttons" -Old @'
          <SectionTitle
            label={running ? 'Map pool' : 'Final maps'}
            title={running ? 'Click a map to act' : 'In play order'}
          />

          {running ? (
'@ -New @'
          <SectionTitle
            label={running ? (veto.currentStepAction === 'SidePick' ? 'Side' : 'Map pool') : 'Final maps'}
            title={
              running
                ? veto.currentStepAction === 'SidePick'
                  ? 'Choose the side for this map'
                  : 'Click a map to act'
                : 'In play order'
            }
          />

          {running && veto.currentStepAction === 'SidePick' ? (
            <div className="mt-4 grid gap-3 sm:grid-cols-2">
              {(['Attack', 'Defense'] as const).map((side) => (
                <button
                  key={side}
                  disabled={!canAct || busy}
                  onClick={() => act(0, side)}
                  className={[
                    'h-24 border border-line bg-surface/60 font-display text-xl uppercase tracking-[0.15em] transition-all duration-200',
                    canAct ? 'hover:-translate-y-0.5 hover:border-val-red' : 'cursor-not-allowed opacity-60',
                  ].join(' ')}
                >
                  {side}
                </button>
              ))}
            </div>
          ) : running ? (
'@

Apply-Edit -Path $vetoPage -Label "VetoPage: final maps show the chosen side" -Old @'
                  <span className="text-[10px] uppercase tracking-[0.16em] text-val-muted">
                    {map.sidePickedByTeamId === match.teamAId
                      ? `${match.teamAName} picks side`
                      : map.sidePickedByTeamId === match.teamBId
                        ? `${match.teamBName} picks side`
                        : 'Side to be picked'}
                  </span>
'@ -New @'
                  <span className="text-[10px] uppercase tracking-[0.16em] text-val-muted">
                    {map.pickedSide
                      ? `${map.pickedSide} - ${
                          map.sidePickedByTeamId === match.teamAId
                            ? match.teamAName
                            : map.sidePickedByTeamId === match.teamBId
                              ? match.teamBName
                              : 'picked'
                        }`
                      : map.sidePickedByTeamId === match.teamAId
                        ? `${match.teamAName} picks side`
                        : map.sidePickedByTeamId === match.teamBId
                          ? `${match.teamBName} picks side`
                          : 'Side to be picked'}
                  </span>
'@

Apply-Edit -Path $vetoPage -Label "VetoPage: history shows the side" -Old @'
                <span className={step.mapName ? 'text-val-white' : 'text-val-muted/60'}>
                  {step.mapName ?? 'waiting'}
                </span>
'@ -New @'
                <span className={step.mapName || step.side ? 'text-val-white' : 'text-val-muted/60'}>
                  {step.action === 'SidePick' ? step.side ?? 'waiting' : step.mapName ?? 'waiting'}
                </span>
'@

Write-Host ""
Write-Host ("Done. Applied: " + $script:applied + "   Skipped: " + $script:skipped) -ForegroundColor Cyan
Write-Host "Now:  cd client ; npm run build" -ForegroundColor Yellow
Write-Host ("If anything looks wrong, restore from: " + $backupDir) -ForegroundColor DarkGray
