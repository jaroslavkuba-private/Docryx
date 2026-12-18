<#
.SYNOPSIS
    Restores the Docryx MongoDB server (Squidex + Docryx DMS) from a backup made by backup.ps1.

.DESCRIPTION
    WARNING: this replaces the current data. Every collection contained in the backup is dropped
    and loaded again from the backup (mongorestore --drop), so changes made after the backup are lost.

    Steps:
    1. stops the Squidex container, so nothing writes to MongoDB during the restore;
    2. copies the archive into the "mongo" container with "docker cp" (no binary data goes through
       PowerShell pipes, which Windows PowerShell 5.1 would corrupt);
    3. runs mongorestore --drop --gzip inside the container;
    4. starts Squidex again.

    Close the Docryx desktop application before restoring.
    Without -BackupFile the newest docryx-*.archive.gz in -BackupDir is used.
    See docs/backup.md.

.EXAMPLE
    ./deploy/restore.ps1
    Restores the newest backup from the default backup folder (asks for confirmation).

.EXAMPLE
    ./deploy/restore.ps1 -BackupFile "C:\Users\kubaj\OneDrive - ARICOMA\Zalohy\Docryx\docryx-2026-12-18_120000.archive.gz"
#>
param(
    [string]$BackupFile,
    [string]$BackupDir = "C:\Users\kubaj\OneDrive - ARICOMA\Zalohy\Docryx",
    [switch]$Force,
    [string]$ComposeFile = (Join-Path $PSScriptRoot "docker-compose.yml"),
    [string]$Service = "mongo"
)

$ErrorActionPreference = "Stop"

function Invoke-Native([string]$What, [scriptblock]$Command) {
    & $Command
    if ($LASTEXITCODE -ne 0) { throw "$What failed (exit code $LASTEXITCODE)." }
}

if (-not $BackupFile) {
    $newest = Get-ChildItem -Path $BackupDir -Filter "docryx-*.archive.gz" -File -ErrorAction SilentlyContinue |
        Sort-Object Name -Descending | Select-Object -First 1
    if (-not $newest) { throw "No docryx-*.archive.gz backup found in '$BackupDir'." }
    $BackupFile = $newest.FullName
}
if (-not (Test-Path -LiteralPath $BackupFile -PathType Leaf)) { throw "Backup file '$BackupFile' does not exist." }
$BackupFile = (Resolve-Path -LiteralPath $BackupFile).ProviderPath

$info = Get-Item -LiteralPath $BackupFile
Write-Host ("Backup: {0}  ({1:N1} MB, {2:yyyy-MM-dd HH:mm})" -f $info.FullName, ($info.Length / 1MB), $info.LastWriteTime)
Write-Host "All current Squidex and Docryx data in MongoDB will be REPLACED by this backup." -ForegroundColor Yellow
if (-not $Force) {
    $answer = Read-Host "Type YES to continue"
    if ($answer -cne "YES") { Write-Host "Restore cancelled."; exit 1 }
}

$containerId = (docker compose -f $ComposeFile ps -q $Service | Out-String).Trim()
if ($LASTEXITCODE -ne 0 -or -not $containerId) {
    throw "The '$Service' container is not running. Start Docker Desktop and run 'docker compose up -d' in deploy/."
}

$inContainer = "/tmp/restore.archive.gz"
Write-Host "Stopping Squidex..."
Invoke-Native "docker compose stop squidex" { docker compose -f $ComposeFile stop squidex }
try {
    Invoke-Native "docker cp" { docker cp $BackupFile "${containerId}:$inContainer" }
    try {
        Write-Host "Restoring (this can take a few minutes)..."
        Invoke-Native "mongorestore" { docker compose -f $ComposeFile exec -T $Service mongorestore --drop --gzip "--nsExclude=config.*" "--archive=$inContainer" }
    }
    finally {
        docker compose -f $ComposeFile exec -T $Service rm -f $inContainer | Out-Null
    }
}
finally {
    Write-Host "Starting Squidex..."
    docker compose -f $ComposeFile start squidex | Out-Null
}

Write-Host "Restore finished." -ForegroundColor Green
