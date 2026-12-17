# Squidex setup

These steps prepare a Squidex instance for Docryx. They assume the stack from
`deploy/docker-compose.yml` running at `http://localhost:8080`.

## 1. App

Sign in with the admin account from `deploy/.env` and create an app named **`docryx`**
(or set `Squidex:AppName` accordingly).

Then add the languages under Settings → Languages: `en` (master) and `cs`. See
[localization.md](localization.md).

## 2. Schemas

Create the three DocryxDMS schemas from `DocryxDMS/squidex/`, either in the UI (Schemas → New → import JSON)
or through the API:

```bash
for schema in document-metadata document-types metadata-fields; do
  curl -X POST "http://localhost:8080/api/apps/docryx/schemas" \
    -H "Authorization: Bearer $TOKEN" \
    -H "Content-Type: application/json" \
    --data @DocryxDMS/squidex/$schema.schema.json
done
```

| Schema | Fields |
| --- | --- |
| `document-metadata` | One append-only entry per document version: audit (who, when, what), resulting state and hash; all invariant. See [DocryxDMS/docs/metadata.md](../DocryxDMS/docs/metadata.md). |
| `document-types` | `code` (string, unique), `name` (string, **localized**), `sortOrder` (number), `isActive` (boolean). |
| `metadata-fields` | same fields as `document-types`; `name` is the field label. |

## 3. Starter data

Import the starter document types and metadata fields (English and Czech names) with the bulk API:

```bash
for schema in document-types metadata-fields; do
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

To make metadata append-only on the server side as well, give this client a custom role
(Settings → Roles) that may only **create**, **publish** and **read** contents of the
`document-metadata` schema, but not update or delete them, and that may **read**
`document-types` and `metadata-fields`. Check the exact permission names in the role editor of
your Squidex version.

## 5. Users

Each person who uses Docryx gets a client in the app (for example `docryx:alice`) with one of
the built-in roles. DocryxAD maps the role to Docryx permissions:

| Role | Can do |
| --- | --- |
| Owner, Developer | everything |
| Editor | read, create documents, add content versions and metadata |
| Reader | read documents, metadata and content |

The user signs in to the desktop client with the client id and secret.
