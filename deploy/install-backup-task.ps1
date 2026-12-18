<#
.SYNOPSIS
    Registers (or removes) a Windows scheduled task that runs deploy/backup.ps1 once a day.

.DESCRIPTION
    Creates the task "Docryx backup" in Windows Task Scheduler for the current user. The task:
    - runs backup.ps1 every day at -At (default 12:00);
    - runs only while the user is logged on, because Docker Desktop runs in the user's session;
    - starts as soon as possible if the computer was off or asleep at the scheduled time;
    - is stopped if it runs longer than 1 hour.

    Running the script again replaces the task with the new settings. -Remove deletes the task.
    Administrator rights are not needed. See docs/backup.md.

.EXAMPLE
    ./deploy/install-backup-task.ps1

.EXAMPLE
    ./deploy/install-backup-task.ps1 -At 18:30 -RetentionDays 60 -BackupDir D:\Backups\Docryx

.EXAMPLE
    ./deploy/install-backup-task.ps1 -Remove
#>
param(
    [string]$BackupDir = "C:\Users\kubaj\OneDrive - ARICOMA\Zalohy\Docryx",
    [ValidateRange(1, 3650)][int]$RetentionDays = 30,
    [string]$At = "12:00",
    [string]$TaskName = "Docryx backup",
    [switch]$Remove
)

$ErrorActionPreference = "Stop"

if ($Remove) {
    Unregister-ScheduledTask -TaskName $TaskName -Confirm:$false
    Write-Host "Scheduled task '$TaskName' removed."
    return
}

$script = Join-Path $PSScriptRoot "backup.ps1"
if (-not (Test-Path $script)) { throw "backup.ps1 not found next to this script." }
$script = (Resolve-Path $script).ProviderPath
$BackupDir = $BackupDir.TrimEnd("\")

$arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden " +
    "-File `"$script`" -BackupDir `"$BackupDir`" -RetentionDays $RetentionDays"

$action = New-ScheduledTaskAction -Execute "powershell.exe" -Argument $arguments -WorkingDirectory $PSScriptRoot
$trigger = New-ScheduledTaskTrigger -Daily -At $At
$settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries `
    -ExecutionTimeLimit (New-TimeSpan -Hours 1) -MultipleInstances IgnoreNew
$user = [System.Security.Principal.WindowsIdentity]::GetCurrent().Name
$principal = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Limited

Register-ScheduledTask -TaskName $TaskName -Action $action -Trigger $trigger -Settings $settings -Principal $principal `
    -Description "Daily MongoDB backup of Docryx and Squidex (deploy/backup.ps1) to $BackupDir, keeps $RetentionDays days." `
    -Force | Out-Null

Write-Host "Scheduled task '$TaskName' registered: every day at $At, backups in '$BackupDir', kept $RetentionDays days."
Write-Host "Run it now:   Start-ScheduledTask -TaskName '$TaskName'"
Write-Host "Last result:  Get-ScheduledTaskInfo -TaskName '$TaskName'"
