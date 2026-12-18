<#
.SYNOPSIS
    Backs up the whole MongoDB server of the Docryx stack (Squidex + Docryx DMS) to one file.

.DESCRIPTION
    Runs mongodump inside the "mongo" container of deploy/docker-compose.yml, so no MongoDB tools
    are needed on the host. The dump covers every database on the server: "squidex" (schemas,
    metadata, lookup lists, users) and "docryx" (document content, GridFS files).

    The archive is written inside the container and copied out with "docker cp". It is not piped
    through PowerShell, because Windows PowerShell 5.1 corrupts binary data sent through ">" or "|".

    The result is a gzip-compressed mongodump archive named docryx-YYYY-MM-DD_HHmmss.archive.gz in
    -BackupDir. After a successful backup, files of that name older than -RetentionDays are deleted.
    Nothing is deleted when the backup fails. Each run appends a line to backup.log in -BackupDir.

    Docker (Docker Desktop on Windows) must be running and the stack started (docker compose up -d).

    Restore with deploy/restore.ps1. Schedule a daily run with deploy/install-backup-task.ps1.
    See docs/backup.md.

.EXAMPLE
    ./deploy/backup.ps1

.EXAMPLE
    ./deploy/backup.ps1 -BackupDir D:\Backups\Docryx -RetentionDays 60
#>
param(
    [string]$BackupDir = "C:\Users\kubaj\OneDrive - ARICOMA\Zalohy\Docryx",
    [ValidateRange(1, 3650)][int]$RetentionDays = 30,
    [string]$ComposeFile = (Join-Path $PSScriptRoot "docker-compose.yml"),
    [string]$Service = "mongo"
)

$ErrorActionPreference = "Stop"

$logFile = $null

function Write-Log([string]$Message) {
    $line = "{0:yyyy-MM-dd HH:mm:ss}  {1}" -f (Get-Date), $Message
    Write-Host $line
    if ($script:logFile) { Add-Content -Path $script:logFile -Value $line -Encoding UTF8 }
}

function Invoke-Native([string]$What, [scriptblock]$Command) {
    & $Command
    if ($LASTEXITCODE -ne 0) { throw "$What failed (exit code $LASTEXITCODE)." }
}

if (-not (Test-Path $BackupDir)) { New-Item -ItemType Directory -Path $BackupDir -Force | Out-Null }
$logFile = Join-Path $BackupDir "backup.log"

$stamp = Get-Date -Format "yyyy-MM-dd_HHmmss"
$fileName = "docryx-$stamp.archive.gz"
$target = Join-Path $BackupDir $fileName
$inContainer = "/tmp/$fileName"
$partial = "$target.partial"

try {
    Write-Log "Backup started -> $target"

    $containerId = (docker compose -f $ComposeFile ps -q $Service | Out-String).Trim()
    if ($LASTEXITCODE -ne 0 -or -not $containerId) {
        throw "The '$Service' container is not running. Start Docker Desktop and run 'docker compose up -d' in deploy/."
    }

    Invoke-Native "mongodump" { docker compose -f $ComposeFile exec -T $Service mongodump --quiet --gzip "--archive=$inContainer" }
    try {
        # Copy to a temporary name first, so an interrupted copy never looks like a finished backup.
        Invoke-Native "docker cp" { docker cp "${containerId}:$inContainer" $partial }
    }
    finally {
        docker compose -f $ComposeFile exec -T $Service rm -f $inContainer | Out-Null
    }

    $size = (Get-Item $partial).Length
    if ($size -lt 100) { throw "The backup file is suspiciously small ($size bytes)." }
    Move-Item -Path $partial -Destination $target -Force
    Write-Log ("Backup finished: {0} ({1:N1} MB)" -f $fileName, ($size / 1MB))

    $limit = (Get-Date).AddDays(-$RetentionDays)
    Get-ChildItem -Path $BackupDir -Filter "docryx-*.archive.gz" -File |
        Where-Object { $_.LastWriteTime -lt $limit -and $_.Name -ne $fileName } |
        ForEach-Object {
            Remove-Item -LiteralPath $_.FullName -Force
            Write-Log "Deleted old backup $($_.Name)"
        }
}
catch {
    if (Test-Path $partial) { Remove-Item -LiteralPath $partial -Force -ErrorAction SilentlyContinue }
    Write-Log "Backup FAILED: $($_.Exception.Message)"
    exit 1
}
