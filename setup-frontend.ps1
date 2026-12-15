# Side heading shows the map name - frontend edits (VetoPage.tsx only)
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
    Write-Host "Run this from the repo folder, or: .\side-mapname-frontend.ps1 -Root C:\path\to\repo" -ForegroundColor Yellow
    exit 1
}

Write-Host ("Repo: " + $root) -ForegroundColor Cyan

$vetoPage = Join-Path $root 'client\src\pages\VetoPage.tsx'
if (-not (Test-Path $vetoPage)) { Write-Host ("Missing file: " + $vetoPage) -ForegroundColor Red; exit 1 }

$backupDir = Join-Path $env:TEMP ("vt-sidemap-backup-" + (Get-Date -Format 'yyyyMMdd-HHmmss'))
New-Item -ItemType Directory -Force -Path $backupDir | Out-Null
Copy-Item $vetoPage (Join-Path $backupDir 'VetoPage.tsx') -Force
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
# client/src/pages/VetoPage.tsx
# ------------------------------------------------------------------
Apply-Edit -Path $vetoPage -Label "VetoPage: work out which map a side step is for" -Old @'
  const canAct = Boolean(running && (myTurn || isAdmin))
'@ -New @'
  const canAct = Boolean(running && (myTurn || isAdmin))

  // A side step has no map of its own: it belongs to the map picked just before it.
  const sideMapName =
    veto?.steps[veto.currentStepNumber - 1]?.mapName ??
    veto?.steps[veto.currentStepNumber - 2]?.mapName ??
    null
'@

Apply-Edit -Path $vetoPage -Label "VetoPage: side heading names the map" -Old @'
                  ? 'Choose the side for this map'
'@ -New @'
                  ? `Choose the side for ${sideMapName ?? 'this map'}`
'@

Write-Host ""
Write-Host ("Done. Applied: " + $script:applied + "   Skipped: " + $script:skipped) -ForegroundColor Cyan
Write-Host "Now:  cd client ; npm run build" -ForegroundColor Yellow
Write-Host ("If anything looks wrong, restore from: " + $backupDir) -ForegroundColor DarkGray
