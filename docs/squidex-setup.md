# Squidex setup

These steps prepare a Squidex instance for Docryx. They assume the stack from
`deploy/docker-compose.yml` running at `http://localhost:8080`.

## 0. First start and the admin password

The Squidex admin account is created from `deploy/.env` the **first time** Squidex starts with an
empty database.

1. Create `deploy/.env` from the example:

   ```powershell
   # Windows (PowerShell)
   cd deploy
   Copy-Item .env.example .env
   notepad .env
   ```

   ```bash
   # Linux / macOS
   cd deploy && cp .env.example .env
   ```

2. Set the e-mail and password:

   ```
   SQUIDEX_ADMIN_EMAIL=you@example.com
   SQUIDEX_ADMIN_PASSWORD=Your-Strong-Password-1
   ```

   The password must have at least 6 characters and contain an upper-case letter, a lower-case
   letter, a digit and a non-alphanumeric character. Otherwise the admin is not created and sign-in
   fails. `deploy/.env` is ignored by git.

3. Start the stack and open Squidex:

   ```bash
   docker compose up -d
   ```

   Open <http://localhost:8080> and sign in with that e-mail and password.

   The first start builds Squidex with a Czech admin UI (5–10 minutes, see
   [deploy/squidex-cs](../deploy/squidex-cs/README.md)). To switch the admin to Czech: profile (top right) →
   **Language** → **Čeština**; with a Czech browser it is Czech automatically.

If `docker compose up` fails with `Bind for ...:27017 failed: port is already allocated`, another
MongoDB already runs on your machine. Set `MONGO_PORT=27018` in `deploy/.env`, run
`docker compose up -d` again, and point the application to that port in
`Docryx.Desktop/appsettings.Local.json`:

```json
{ "Mongo": { "ConnectionString": "mongodb://localhost:27018" } }
```

The same applies to `Bind for 0.0.0.0:8080 failed`: set `SQUIDEX_PORT=8081` in `deploy/.env`, open
Squidex at `http://localhost:8081`, and set `"Squidex": { "Url": "http://localhost:8081" }` in
`appsettings.Local.json`. Squidex's base URL follows the port automatically.

Changing `.env` later does **not** change an existing password. Either change it in Squidex
(profile → password), or set `SQUIDEX_ADMIN_RECREATE=true` in `.env`, run `docker compose up -d`,
sign in, and set it back to `false`. A completely fresh start (deletes all data) is
`docker compose down -v`.

## 1. App

Sign in with the admin account from `deploy/.env` and create an app named **`docryx`**
(or set `Squidex:AppName` accordingly).

Then add the languages under Settings → Languages: `en` (master) and `cs`. Use exactly `cs`, not `cs-CZ`: the starter lists contain `cs` texts and are rejected otherwise. See
[localization.md](localization.md).

## 2. Schemas and starter data

The easiest way is the PowerShell script, which creates missing schemas, adds new fields to
existing ones (it never deletes fields or data) and upserts the starter lists by code. It is safe to
run again after every `git pull` that changes `DocryxDMS/squidex/`. The client needs the role
Developer or Owner:

```powershell
./deploy/import-squidex.ps1 -Url http://localhost:8080 -ClientId docryx:<client> -ClientSecret <secret>
```

Or create the schemas from `DocryxDMS/squidex/` manually, in the UI (Schemas → New → import JSON)
or through the API:

```bash
for schema in document-metadata document-types metadata-fields dictionaries/dms-*; do
  curl -X POST "http://localhost:8080/api/apps/docryx/schemas" \
    -H "Authorization: Bearer $TOKEN" \
    -H "Content-Type: application/json" \
    --data @DocryxDMS/squidex/$schema.schema.json
done
```

An existing schema is updated with `PUT /api/apps/docryx/schemas/<name>/sync` and the same JSON
plus `"noFieldDeletion": true, "noFieldRecreation": true`.

| Schema | Fields |
| --- | --- |
| `dms-invoices`, `dms-contracts`, … | Data dictionaries: one append-only entry per document version with the base fields (who, when, what, created/edited/deleted, content, hash) and the dictionary's own fields. See [DocryxDMS/docs/metadata.md](../DocryxDMS/docs/metadata.md). |
| `document-metadata` | Generic dictionary for types without `dataDictionary`; business values in a JSON field. |
| `access-roles`, `access-users` | Docryx roles (rules per document type) and their assignment to users; see [DocryxAD/README.md](../DocryxAD/README.md). |
| `folders` | Folder tree written by the app: `name`, `parentId`, `sortOrder`. The DMS service client needs create, update and delete on it. |
| `number-series` | Number series written by the app: `code`, `name` (**localized**), `format`, `reset`, `startNumber`, `documentTypes`, `isDefault`, `isActive`, `sortOrder`. The DMS service client needs create and update on it. See [DocryxDMS/docs/numbering.md](../DocryxDMS/docs/numbering.md). |
| `document-types` | `code` (string, unique), `name` (string, **localized**), `sortOrder` (number), `isActive` (boolean), `dataDictionary` (schema name), `contentStructure` (schema name of a `struct-*` schema, optional). |
| `metadata-fields` | same fields as `document-types`; `name` is the field label. |
| `structure-fields` | same fields as `metadata-fields`; labels of fields of content structures. |
| `struct-invoice`, … | Content structures: definitions of structured content and its generated form (no entries are written). Field tags `formula:…` and `metadata:…`. See [DocryxDMS/docs/structures.md](../DocryxDMS/docs/structures.md). |

## 3. Starter data

Without the script, import the starter document types, metadata fields and structure field labels (English and Czech
names) with the bulk API. The jobs are upserts by code, so running it again updates the entries:

```bash
for schema in document-types metadata-fields structure-fields; do
  curl -X POST "http://localhost:8080/api/content/docryx/$schema/bulk" \
    -H "Authorization: Bearer $TOKEN" \
    -H "Content-Type: application/json" \
    --data @DocryxDMS/squidex/$schema.seed.json
done
```

Afterwards, maintain both lists in the Squidex UI. Deactivate an entry (`isActive = false`) instead
of deleting it when documents already use its code.

## 4. DMS service client

Create a client (Settings → Clients), for example `dms-service`, which becomes
`docryx:dms-service`. Put the client id and secret into
`Docryx.Desktop/appsettings.Local.json`:

```json
{
  "Squidex": {
    "ServiceClientId": "docryx:dms-service",
    "ServiceClientSecret": "..."
  }
}
```

DocryxAD uses the same client to read Docryx roles (`access-roles`) and their assignment to users
(`access-users`); both modules read it from the `Squidex` section.

The service client reads schema definitions (to learn the fields of each data dictionary), so
give it the role **Developer**. To make metadata append-only on the server side as well, give it
instead a custom role (Settings → Roles) that may **read schemas**, may only **create**, **publish**
and **read** contents of the dictionary schemas (`dms-*`, `document-metadata`), but not update or
delete them, that may **read** `document-types`, `metadata-fields`, `access-roles` and `access-users`, and that may
**read, create and update** `folders` (also delete) and `number-series`. Check the exact permission names in the role editor of
your Squidex version.

## 5. Users

Each person who uses Docryx gets a client in the app (for example `docryx:alice`) with one of
the built-in roles. DocryxAD maps the role to Docryx permissions:

| Role | Can do |
| --- | --- |
| Owner, Developer | everything, including managing number series |
| Editor | read, create documents, add content versions and metadata |
| Reader | read documents, metadata and content |

The user signs in to the desktop client with the client id and secret.
