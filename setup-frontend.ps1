$ErrorActionPreference = 'Stop'

$root = (Get-Location).Path
$client = $root
if (-not (Test-Path (Join-Path $client 'src/types.ts'))) {
    $client = Join-Path $root 'client'
}
if (-not (Test-Path (Join-Path $client 'src/types.ts'))) {
    throw 'Run this from the repo root or from the client folder.'
}
if (-not (Test-Path (Join-Path $root '.git'))) {
    throw 'This does not look like the repo root (no .git here).'
}

# ---- 1) drop the stray bracketPublishedAt from the Tournament type ----
$typesPath = Join-Path $client 'src/types.ts'
$text = [System.IO.File]::ReadAllText($typesPath)
$crlf = $text.Contains("`r`n")
$lf = $text.Replace("`r`n", "`n")

$oldBlock = @'
  status: TournamentStatus
  bracketGeneratedAt: string | null
  bracketPublishedAt: string | null
  teamCount: number
  registrationOpen: boolean
'@

$newBlock = @'
  status: TournamentStatus
  bracketGeneratedAt: string | null
  teamCount: number
  registrationOpen: boolean
'@

$oldLf = $oldBlock.Replace("`r`n", "`n")
$newLf = $newBlock.Replace("`r`n", "`n")

if ($lf.Contains($newLf)) {
    Write-Host '  skip types.ts (already clean)'
}
elseif ($lf.Contains($oldLf)) {
    $result = $lf.Replace($oldLf, $newLf)
    if ($crlf) { $result = $result.Replace("`n", "`r`n") }
    [System.IO.File]::WriteAllText($typesPath, $result)
    Write-Host '  fixed types.ts (removed the extra bracketPublishedAt from Tournament)'
}
else {
    Write-Host '  WARN could not find that block in types.ts, left it alone'
}

# ---- 2) delete the backup folders ----
$folders = @()
foreach ($base in @($root, $client)) {
    if (Test-Path $base) {
        $folders += Get-ChildItem -Path $base -Directory -Filter '.backup-*' -ErrorAction SilentlyContinue
    }
}

if ($folders.Count -eq 0) {
    Write-Host '  no backup folders found'
}
else {
    foreach ($folder in $folders) {
        Remove-Item -Path $folder.FullName -Recurse -Force
        Write-Host "  removed $($folder.Name)"
    }
}

# ---- 3) keep them out of git from now on ----
$ignorePath = Join-Path $root '.gitignore'
$entry = '.backup-*/'
$ignoreText = if (Test-Path $ignorePath) { [System.IO.File]::ReadAllText($ignorePath) } else { '' }

if ($ignoreText -split "`r?`n" -contains $entry) {
    Write-Host "  .gitignore already has $entry"
}
else {
    $suffix = if ($ignoreText.Length -gt 0 -and -not $ignoreText.EndsWith("`n")) { "`r`n" } else { '' }
    [System.IO.File]::AppendAllText($ignorePath, "$suffix$entry`r`n")
    Write-Host "  added $entry to .gitignore"
}

# ---- 4) commit the cleanup ----
git -C $root add -A
$pending = git -C $root status --porcelain
if ([string]::IsNullOrWhiteSpace($pending)) {
    Write-Host ''
    Write-Host 'Nothing to commit, the tree was already clean.'
    return
}

git -C $root commit -m 'Drop local backup folders' | Out-Host
Write-Host ''
Write-Host 'Done. Run: git push'
