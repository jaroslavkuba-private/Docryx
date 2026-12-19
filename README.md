# Docryx

A small system for managing documents and other administrative tasks for a small business.

Docryx is written in C# (.NET 10). It uses [Squidex](https://squidex.io) as a headless CMS
for metadata, reference data and identity, MongoDB for document content, and an
[Avalonia](https://avaloniaui.net) desktop client.

## Repository layout

Docryx consists of modules. Each module lives in its own folder with its sources, tests and docs;
the repository root holds only the application that combines all modules, plus shared settings.

| Path | Content |
| --- | --- |
| `Docryx.Desktop/` | Avalonia desktop application combining all modules. |
| [`DocryxDMS/`](DocryxDMS/README.md) | Document management: immutable content, append-only metadata with audit, versioning. |
| [`DocryxAD/`](DocryxAD/README.md) | Authentication and permissions (Squidex app clients for now). |
| `deploy/` | `docker-compose.yml` for MongoDB and self-hosted Squidex (shared infrastructure); [`squidex-cs/`](deploy/squidex-cs/README.md) builds Squidex with a Czech admin UI; `backup.ps1`, `restore.ps1` and `install-backup-task.ps1` for [backups](docs/backup.md). |
| `docs/` | Cross-module docs: [Squidex setup](docs/squidex-setup.md), [localization](docs/localization.md), [backup and restore](docs/backup.md), [configuration](docs/configuration.md). |
| `Docryx.slnx`, `Directory.*.props`, `global.json` | Solution and shared build settings. |

## Getting started

Requirements: .NET 10 SDK, Docker (for MongoDB and Squidex).

```bash
# 1. Start MongoDB and Squidex
cd deploy
cp .env.example .env        # set the Squidex admin e-mail and password
docker compose up -d

# 2. Configure Squidex (app, languages, schemas, starter data, clients) – see docs/squidex-setup.md

# 3. Build and test
cd ..
dotnet build
dotnet test

# 4. Run the desktop application
dotnet run --project Docryx.Desktop

# 5. Back up MongoDB once a day (Windows Task Scheduler) – see docs/backup.md
.\deploy\install-backup-task.ps1
```

The application also has an **Offline demo** button that runs on in-memory stores, so the UI can
be tried without MongoDB or Squidex.

Secrets (for example the DMS service client secret) belong in
`Docryx.Desktop/appsettings.Local.json`, which is ignored by git:

```json
{
  "Squidex": { "ServiceClientSecret": "..." }
}
```

## Localization

Data in Squidex schemas uses Squidex's own localized fields; texts in the C# / Avalonia code use
resx resources (English and Czech). See [docs/localization.md](docs/localization.md).

## License

MIT, see [LICENSE](LICENSE).
