<#
.SYNOPSIS
    Takes a timestamped full backup of the Clutched database and prunes old ones.

.DESCRIPTION
    Runs BACKUP DATABASE through sqlcmd into a new .bak file named
    <Database>-yyyyMMdd-HHmmss.bak inside -BackupDirectory, verifies the file
    exists, is non-empty, and passes RESTORE VERIFYONLY, then deletes this
    database's .bak files in that directory older than -RetentionDays.

    Pruning only happens after a successful, verified backup: if backups start
    failing, the old ones are kept instead of ageing out from under you.

    The .bak path is interpreted by the SQL Server service, not by this
    script, so -BackupDirectory must be a path the SQL Server service account
    can write to (a local path on the SQL Server machine, or a UNC share).

    Authentication: without -SqlUser, sqlcmd uses Windows authentication (-E),
    which is the preferred setup for a scheduled task. With -SqlUser, the
    password is read by sqlcmd itself from the SQLCMDPASSWORD environment
    variable; it is never a script parameter and never hardcoded here.

    Exit codes: 0 = backup taken and verified, 1 = backup or verify failed,
    2 = configuration problem (sqlcmd missing, password env var not set).

.PARAMETER Server
    SQL Server instance, e.g. "localhost", ".\SQLEXPRESS" or "db.example.com,1433".

.PARAMETER Database
    Database name to back up.

.PARAMETER BackupDirectory
    Directory the .bak file is written to. Created if it does not exist.
    Must be writable by the SQL Server service account (see above).

.PARAMETER RetentionDays
    Delete this database's .bak files in -BackupDirectory older than this
    many days. Default 14.

.PARAMETER SqlUser
    Optional SQL login. Omit for Windows authentication. When given, the
    SQLCMDPASSWORD environment variable must be set.

.PARAMETER NoCompression
    Skip WITH COMPRESSION. Needed on SQL Server Express, which does not
    support backup compression.

.EXAMPLE
    .\backup-database.ps1 -Server ".\SQLEXPRESS" -Database "ValorantTournamentDb" -BackupDirectory "D:\Backups\Clutched" -NoCompression

    Windows authentication against a local Express instance, 14-day retention.

.EXAMPLE
    $env:SQLCMDPASSWORD = "<set outside this script>"
    .\backup-database.ps1 -Server "db.example.com,1433" -Database "ValorantTournamentDb" -BackupDirectory "\\nas\backups\clutched" -RetentionDays 30 -SqlUser "backup_login"

    SQL login with the password supplied through the environment.

.NOTES
    Scheduling and restore steps are documented in OPS.md at the repo root.

    Azure SQL Database (PaaS) does not support BACKUP TO DISK at all:
    this script is for a self-managed SQL Server. On Azure SQL use its
    automated backups / point-in-time restore, plus periodic .bacpac
    exports if you want a copy outside Azure.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$Server,

    [Parameter(Mandatory = $true)]
    [string]$Database,

    [Parameter(Mandatory = $true)]
    [string]$BackupDirectory,

    [ValidateRange(1, 3650)]
    [int]$RetentionDays = 14,

    [string]$SqlUser,

    [switch]$NoCompression
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Write-Log {
    param([string]$Message)
    Write-Host ("[{0}] {1}" -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $Message)
}

function Invoke-SqlCmd {
    param([string]$Query)

    # -C trusts the server certificate: modern sqlcmd encrypts by default
    # and fails against Express/self-signed setups without it. -x stops
    # sqlcmd variable substitution mangling paths containing $(...).
    $arguments = @('-S', $Server, '-b', '-C', '-x', '-Q', $Query)
    if ($SqlUser) {
        # No -P: sqlcmd reads the password from SQLCMDPASSWORD itself, so it
        # never appears on a command line other processes can inspect.
        $arguments += @('-U', $SqlUser)
    }
    else {
        $arguments += '-E'
    }

    # Pipe to Write-Host: un-piped native output would become part of this
    # function's return value and corrupt the exit-code check by the caller.
    & sqlcmd @arguments | Write-Host
    return $LASTEXITCODE
}

try {
    if (-not (Get-Command sqlcmd -ErrorAction SilentlyContinue)) {
        Write-Log "ERROR: sqlcmd not found on PATH. Install the SQL Server command line tools."
        exit 2
    }

    if ($SqlUser -and [string]::IsNullOrEmpty([Environment]::GetEnvironmentVariable('SQLCMDPASSWORD'))) {
        Write-Log "ERROR: -SqlUser was given but SQLCMDPASSWORD is not set."
        exit 2
    }

    if (-not (Test-Path -LiteralPath $BackupDirectory)) {
        New-Item -ItemType Directory -Path $BackupDirectory -Force | Out-Null
        Write-Log "Created backup directory $BackupDirectory"
    }

    # SQL Server interprets the .bak path, not this script: a relative
    # -BackupDirectory would resolve against the SQL Server service's
    # working directory, not the caller's. Pin it to an absolute path.
    $BackupDirectory = (Resolve-Path -LiteralPath $BackupDirectory).Path

    # Database names can contain characters that are illegal in file names.
    $safeDatabase = $Database -replace '[\\/:*?"<>|]', '_'
    $timestamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    $backupFileName = "$safeDatabase-$timestamp.bak"
    $backupPath = Join-Path $BackupDirectory $backupFileName

    # Escape for T-SQL: ] inside a bracketed identifier, ' inside a string.
    $escapedDatabase = $Database.Replace(']', ']]')
    $escapedPath = $backupPath.Replace("'", "''")
    # COPY_ONLY so this never disturbs a differential/log backup chain;
    # INIT so a same-second rerun overwrites instead of appending a set.
    $options = if ($NoCompression) { 'COPY_ONLY, INIT, CHECKSUM' } else { 'COPY_ONLY, INIT, COMPRESSION, CHECKSUM' }

    Write-Log "Backing up [$Database] on $Server to $backupPath"
    $backupQuery = "BACKUP DATABASE [$escapedDatabase] TO DISK = N'$escapedPath' WITH $options;"
    if ((Invoke-SqlCmd -Query $backupQuery) -ne 0) {
        Write-Log "ERROR: BACKUP DATABASE failed (see sqlcmd output above)."
        exit 1
    }

    $backupFile = Get-Item -LiteralPath $backupPath -ErrorAction SilentlyContinue
    if (-not $backupFile -or $backupFile.Length -eq 0) {
        Write-Log "ERROR: backup file $backupPath is missing or empty."
        exit 1
    }
    Write-Log ("Backup written: {0} ({1:N1} MB)" -f $backupPath, ($backupFile.Length / 1MB))

    # A .bak that cannot be read back is not a backup. VERIFYONLY checks the
    # header and checksum without restoring anything.
    $verifyQuery = "RESTORE VERIFYONLY FROM DISK = N'$escapedPath' WITH CHECKSUM;"
    if ((Invoke-SqlCmd -Query $verifyQuery) -ne 0) {
        Write-Log "ERROR: RESTORE VERIFYONLY failed for $backupPath. Keeping the file, not pruning."
        exit 1
    }
    Write-Log "Backup verified (RESTORE VERIFYONLY)."

    # Prune only this database's backups, only in this directory, only after
    # a verified backup exists. The file just written is excluded explicitly.
    $cutoff = (Get-Date).AddDays(-$RetentionDays)
    # Exact timestamp shape only: a plain "$safeDatabase-*.bak" filter
    # would also match (and prune) another database whose name merely
    # starts with this one, e.g. Clutched-Archive-20260101-000000.bak.
    $ownBackupPattern = '^' + [regex]::Escape($safeDatabase) + '-\d{8}-\d{6}\.bak$'
    $expired = @(Get-ChildItem -LiteralPath $BackupDirectory -Filter "$safeDatabase-*.bak" -File |
        Where-Object { $_.Name -match $ownBackupPattern -and $_.LastWriteTime -lt $cutoff -and $_.FullName -ne $backupFile.FullName })

    foreach ($file in $expired) {
        Remove-Item -LiteralPath $file.FullName -Force
        Write-Log "Pruned expired backup $($file.Name) (older than $RetentionDays days)."
    }
    if (-not $expired) {
        Write-Log "No expired backups to prune (retention $RetentionDays days)."
    }

    Write-Log "Done."
    exit 0
}
catch {
    Write-Log "ERROR: $($_.Exception.Message)"
    exit 1
}
