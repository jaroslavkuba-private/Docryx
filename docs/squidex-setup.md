# Squidex setup

These steps prepare a Squidex instance for Docryx. They assume the stack from
`deploy/docker-compose.yml` running at `http://localhost:8080`.

## 1. App

Sign in with the admin account from `deploy/.env` and create an app named **`docryx`**
(or set `Squidex:AppName` accordingly).

## 2. Metadata schema

Create the schema from `deploy/squidex/document-metadata.schema.json`, either in the UI
(Schemas → New → import JSON) or through the API:

```bash
curl -X POST "http://localhost:8080/api/apps/docryx/schemas" \
  -H "Authorization: Bearer $TOKEN" \
  -H "Content-Type: application/json" \
  --data @deploy/squidex/document-metadata.schema.json
```

Fields: `documentId` (string, required), `values` (JSON), `createdBy` (string, required).
All fields are invariant (not localized).

## 3. DMS service client

Create a client (Settings → Clients), for example `dms-service`, which becomes
`docryx:dms-service`. Put the client id and secret into
`src/Docryx.Desktop/appsettings.Local.json`:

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
`document-metadata` schema, but not update or delete them. Check the exact permission names
in the role editor of your Squidex version.

## 4. Users

Each person who uses Docryx gets a client in the app (for example `docryx:alice`) with one of
the built-in roles. DocryxAD maps the role to Docryx permissions:

| Role | Can do |
| --- | --- |
| Owner, Developer | everything |
| Editor | read, create documents, add content versions and metadata |
| Reader | read documents, metadata and content |

The user signs in to the desktop client with the client id and secret.
