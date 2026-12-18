# Backup and restore

All Docryx data lives in the one MongoDB server of the Docker stack (`deploy/docker-compose.yml`,
service `mongo`):

| Database | Contents |
|----------|----------|
| `squidex` | Squidex apps, schemas, document metadata, folders, lookup lists, roles, users, event store |
| `docryx`  | Document content (text collections and GridFS buckets for binary files) |

Both are backed up together into one file, so metadata and content always match.
Scripts (Windows PowerShell 5.1 or PowerShell 7) are in `deploy/`:

| Script | Purpose |
|--------|---------|
| `backup.ps1` | Makes one backup and deletes old ones |
| `restore.ps1` | Restores a backup (replaces current data) |
| `install-backup-task.ps1` | Schedules `backup.ps1` once a day in Windows Task Scheduler |

Requirements: Docker Desktop running and the stack started (`docker compose up -d` in `deploy/`).
No MongoDB tools are needed on the host; `mongodump` and `mongorestore` run inside the `mongo`
container.

## Backup

```powershell
cd <path-to-repository>              # the folder where docryx is cloned
.\deploy\backup.ps1
```

- Default folder: `C:\Users\kubaj\OneDrive - ARICOMA\Zalohy\Docryx` (parameter `-BackupDir`).
  Because it is a OneDrive folder, the backups are also copied off the machine.
- File name: `docryx-YYYY-MM-DD_HHmmss.archive.gz` – a gzip-compressed `mongodump` archive of the
  whole server.
- Retention: after a successful backup, backups older than 30 days are deleted
  (parameter `-RetentionDays`). When a backup fails, nothing is deleted.
- Every run appends one line to `backup.log` in the backup folder.

How it works: `mongodump --gzip --archive=/tmp/...` writes the archive inside the container and
`docker cp` copies it to the backup folder. The data is never passed through a PowerShell pipe or
`>` redirection, because Windows PowerShell 5.1 re-encodes such output as text and corrupts binary
files.

If PowerShell refuses to run the script ("running scripts is disabled on this system"), allow
local scripts once for your user:

```powershell
Set-ExecutionPolicy -Scope CurrentUser RemoteSigned
```

## Daily schedule

```powershell
.\deploy\install-backup-task.ps1
```

This registers the task **Docryx backup** in Windows Task Scheduler for the current user
(no administrator rights needed):

- runs every day at 12:00 (parameter `-At`, e.g. `-At 18:30`);
- runs only while you are logged on, because Docker Desktop runs in your session;
- if the computer was off or asleep at that time, runs as soon as possible afterwards;
- passes `-BackupDir` and `-RetentionDays` to `backup.ps1` (same defaults).

Running the script again replaces the task with the new settings. Useful commands:

```powershell
Start-ScheduledTask -TaskName "Docryx backup"        # run a backup now
Get-ScheduledTaskInfo -TaskName "Docryx backup"      # LastRunTime, LastTaskResult (0 = success)
.\deploy\install-backup-task.ps1 -Remove             # delete the task
```

The task can also be viewed in the Task Scheduler app (`taskschd.msc`, Task Scheduler Library).
Check `backup.log` in the backup folder from time to time.

## Restore

**Restore replaces the current data.** Every collection in the backup is dropped and loaded again
(`mongorestore --drop`), so changes made after the backup are lost. Close the Docryx desktop
application first.

```powershell
.\deploy\restore.ps1                      # newest backup from the default folder
.\deploy\restore.ps1 -BackupFile "C:\Users\kubaj\OneDrive - ARICOMA\Zalohy\Docryx\docryx-2026-12-18_120000.archive.gz"
```

The script shows which backup it will use and asks you to type `YES` (skip with `-Force`). Then it
stops the Squidex container, copies the archive into the `mongo` container, runs
`mongorestore --drop --gzip`, and starts Squidex again.

OneDrive may keep older files only online ("Files On-Demand"); opening the file downloads it, so a
restore needs a working connection in that case.

### Test the backup

A backup is only useful if it can be restored. Once in a while, restore into a throw-away copy of
the stack instead of the real one:

```powershell
docker run -d --name docryx-restore-test mongo:7
docker cp "C:\...\docryx-2026-12-18_120000.archive.gz" docryx-restore-test:/tmp/b.archive.gz
docker exec docryx-restore-test mongorestore --gzip --archive=/tmp/b.archive.gz
docker exec docryx-restore-test mongosh --quiet --eval "db.adminCommand('listDatabases').databases.forEach(d => print(d.name, d.sizeOnDisk))"
docker rm -f docryx-restore-test
```

`squidex` and `docryx` should be listed with a non-zero size.
