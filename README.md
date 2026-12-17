# Docryx

A small system for managing documents and other administrative tasks for a small business.

Docryx is written in C# (.NET 10). It uses [Squidex](https://squidex.io) as a headless CMS
for metadata and identity, MongoDB for document content, and an
[Avalonia](https://avaloniaui.net) desktop client.

## Solution layout

| Project | Purpose |
| --- | --- |
| `src/Docryx.AD` | **DocryxAD** – user authentication and authorization. The first identity source is Squidex (app clients and their roles). |
| `src/Docryx.DMS` | **DocryxDMS** – document management: versioned content in MongoDB, append-only metadata in Squidex. |
| `src/Docryx.Desktop` | Avalonia desktop client (sign-in, document list, versions, metadata, content download). |
| `tests/*` | xUnit v3 tests for DocryxAD and DocryxDMS. |
| `deploy/` | `docker-compose.yml` for MongoDB + self-hosted Squidex, and the Squidex schema definition. |
| `docs/` | Architecture and setup documentation. |

## Core ideas

- A **document** consists of **content** and **metadata**.
- **Content** is stored in MongoDB under a generated id (description row + bytes in GridFS) and can be
  read or streamed directly by that id.
- Every document has a **type** from a fixed list maintained as a Squidex schema (`document-types`).
- **Metadata** is append-only: entries are only ever added (stored in Squidex), never changed.
- **Versioning** is an ascending series (1, 2, 3, …) of immutable version rows. Every row points to
  one content and one metadata entry, and every document header points to its **current row**.

- **Localization**: data in Squidex schemas uses Squidex's own localized fields; texts in the C# /
  Avalonia code use resx resources (English and Czech). See [docs/localization.md](docs/localization.md).

See [docs/architecture.md](docs/architecture.md) for details.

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

# 4. Run the desktop client
dotnet run --project src/Docryx.Desktop
```

The desktop client also has an **Offline demo** button that runs on in-memory stores, so the UI can
be tried without MongoDB or Squidex.

Secrets (for example the DMS service client secret) belong in
`src/Docryx.Desktop/appsettings.Local.json`, which is ignored by git:

```json
{
  "Squidex": { "ServiceClientSecret": "..." }
}
```

## License

MIT, see [LICENSE](LICENSE).
