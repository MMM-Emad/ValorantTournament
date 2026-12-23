param([string]$Root = "")

$ErrorActionPreference = "Stop"

# L18 - a ten minute access token must not mean a logged-out session.
# Run from the repo root, or pass -Root "C:\path\to\ValorantTournament".

if (-not $Root) {
    $dir = (Get-Location).Path
    while ($dir -and -not (Test-Path (Join-Path $dir "ValorantTournament.API"))) {
        $parent = Split-Path $dir -Parent
        if (-not $parent -or $parent -eq $dir) { $dir = $null; break }
        $dir = $parent
    }
    if (-not $dir) { throw "Run this from the repo root (the folder holding ValorantTournament.API), or pass -Root." }
    $Root = $dir
}

$path = Join-Path $Root "client\src\lib\session.ts"
if (-not (Test-Path $path)) { throw "Not found: $path" }

$text = [IO.File]::ReadAllText($path)

if ($text.Contains("An expired access token is not a logged-out session")) {
    Write-Host "Already applied - nothing to do."
    exit 0
}

$nl = if ($text.Contains("`r`n")) { "`r`n" } else { "`n" }

$old = @(
    "  get(): AuthUser | null {"
    "    const user = read()"
    "    if (!user) return null"
    "    if (new Date(user.expiresOn).getTime() < Date.now()) {"
    "      session.clear()"
    "      return null"
    "    }"
    "    return user"
    "  },"
) -join $nl

if (-not $text.Contains($old)) { throw "Anchor not found in session.ts - has the get() body changed?" }

$new = @(
    "  get(): AuthUser | null {"
    "    const user = read()"
    "    if (!user) return null"
    "    // An expired access token is not a logged-out session. It lives ten minutes now, and the API"
    "    // client refreshes it silently on the first 401 with the HttpOnly cookie. Only a refresh that"
    "    // fails ends the session, which the interceptor already handles."
    "    return user"
    "  },"
) -join $nl

$backup = Join-Path $env:TEMP ("session.ts." + (Get-Date -Format "yyyyMMdd-HHmmss") + ".bak")
Copy-Item $path $backup
Write-Host ("Backup: " + $backup)

$bytes = [IO.File]::ReadAllBytes($path)
$hasBom = ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF)
[IO.File]::WriteAllText($path, $text.Replace($old, $new), (New-Object System.Text.UTF8Encoding($hasBom)))

Write-Host "Applied to client\src\lib\session.ts"
Write-Host ""
Write-Host "Next: npm run build in the client folder."
