# Architecture

## Overview

```mermaid
flowchart LR
    UI[Docryx.Desktop<br/>Avalonia] --> AD[DocryxAD<br/>authentication + permissions]
    UI --> DMS[DocryxDMS<br/>DocumentService]
    AD -->|app client + role| SQ[(Squidex)]
    DMS -->|metadata entries, document types, metadata fields| SQ
    DMS -->|headers, versions, content| MG[(MongoDB<br/>database docryx)]
    SQ -->|own database| MG2[(MongoDB<br/>database squidex)]
```

## DocryxAD

DocryxAD answers two questions: *who is the user* and *what may they do*.

- `IDocryxAuthenticator` verifies credentials and returns a `DocryxUser`.
- `SquidexAuthenticator` is the first implementation. A Docryx user is a **client of the Squidex app**
  (Squidex → app → Settings → Clients). Signing in obtains a token with the client id and secret and
  reads the app as that client, which returns the client's Squidex role.
- `RoleMapping` turns the role into Docryx permissions:

  | Squidex role | Permissions |
  | --- | --- |
  | Owner, Developer | all |
  | Editor | `documents.read`, `documents.write`, `metadata.write`, `content.read` |
  | Reader | `documents.read`, `content.read` |

- `IAccessControl.Demand(user, permission)` is called by every DocryxDMS operation.

Because everything goes through `IDocryxAuthenticator`, another identity source (for example Active
Directory or Microsoft Entra ID) can replace Squidex later without changes to DocryxDMS or the UI.

## DocryxDMS

### Data model

```mermaid
erDiagram
    DOCUMENT ||--o{ VERSION : "has series"
    DOCUMENT ||--|| VERSION : "points to current"
    VERSION }o--|| CONTENT : references
    VERSION }o--|| METADATA_ENTRY : references
```

| Entity | Store | Notes |
| --- | --- | --- |
| `DocumentHeader` | MongoDB `documents` | Title, type code (fixed list), `LastVersion` (counter), `CurrentVersion` (pointer to the current row), denormalized `CurrentContentId` / `CurrentMetadataId`. |
| `DocumentVersion` | MongoDB `document_versions` | Immutable row: `Number` (1, 2, 3, …), `ContentId`, `MetadataId`, `Change` (`Created`, `Content`, `Metadata`), author, time, comment. Unique index on (`DocumentId`, `Number`). |
| `ContentInfo` | MongoDB `document_contents` | `_id` = generated content id, file name, MIME type, length, SHA-256. Immutable. |
| content bytes | MongoDB GridFS bucket `document_content` | GridFS file id = the same content id. Immutable. |
| `MetadataEntry` | Squidex schema `document-metadata` | Append-only snapshot of all key/value pairs of a document at that moment. |

Ids are time-ordered GUIDs (version 7) rendered as 32 hex characters.

### Versioning

Every change creates a new row in the document's ascending version series and then moves the
header's pointer to it:

1. **New content** → store content row → new version row (`Change = Content`, metadata carried over).
2. **New metadata** → append metadata entry (previous values + new values) → new version row
   (`Change = Metadata`, content carried over).

The next number is reserved with an atomic `$inc` on `LastVersion`, so concurrent writers never get
the same number. The pointer only moves forward (`CurrentVersion < n` condition).

Write order is content → metadata → number → version row → pointer. If a step fails, the earlier
writes stay as unreferenced rows and the pointer still refers to the last complete version, so readers
always see a consistent document. A cleanup job for orphans can be added later.

### Append-only metadata

Metadata entries are never updated or deleted. Adding metadata writes a new entry that contains the
full resulting set of values; the old entry remains and is still referenced by the older versions,
so the complete history is available (`GetMetadataHistoryAsync`). In Squidex the DMS only calls
*create*; see [squidex-setup.md](squidex-setup.md) for restricting the role so that updates and
deletes are impossible.

### Direct content access

Content is addressed by its generated id. The description row and the GridFS file share that id,
so content can be read without going through the document header.

- `OpenContentAsync(user, contentId)` – streams the bytes (for large files); dispose the result.
- `GetContentInfoAsync(user, contentId)` – name, type, size and hash without the bytes.
- `GetContentAsync(user, contentId)` – loads all bytes into memory (convenient for small files).
- `GetVersionContentAsync(user, documentId, number)` – content of a specific version.
- `GetCurrentContentAsync(user, documentId)` – content the current pointer refers to.

### Content storage and limits

Bytes are stored in GridFS, which splits them into chunks, so the 16 MB limit of a single MongoDB
document does not apply. Uploads are streamed: the size and SHA-256 are computed while the bytes
flow into GridFS, without buffering the whole file in memory. `DmsOptions.MaxContentBytes`
(default 2 GiB) is a safety limit; an upload that exceeds it is aborted and its partial chunks are
deleted, and no version is created.

### Reference lists in Squidex (document types, metadata fields)

Reference lists are Squidex schemas, so they are edited and translated in the Squidex UI:

| Schema | Purpose |
| --- | --- |
| `document-types` | The fixed list of document types. A new document must use an active code from it. |
| `metadata-fields` | Known metadata keys with localized labels (used for display and for the field picker). Metadata keys outside this list are still allowed and shown by their key. |

Both schemas have the same fields: `code` (invariant, unique), `name` (**localized**),
`sortOrder` and `isActive`. The code is stored with documents and must never be renamed; only the
name may change. Inactive entries cannot be chosen for new data, but existing documents still show
their names. `SquidexReferenceDataProvider` reads the lists and caches them for 5 minutes
(`Squidex:ReferenceCacheDuration`). The offline demo and the tests use
`ConfiguredReferenceDataProvider` with the same starter lists that are in `deploy/squidex/*.seed.json`.

Metadata *values* are language-neutral (for example invoice numbers, amounts and partner names) and
are stored in the invariant `values` field of `document-metadata`.

See [localization.md](localization.md) for how texts are translated.

## Desktop client

`Docryx.Desktop` (Avalonia 12, MVVM via CommunityToolkit.Mvvm) offers sign-in with a Squidex client,
an offline demo on in-memory stores, a document list with localized type names, the version series
with download of any version's content, and appending metadata through a picker of known fields.
All UI texts come from resx resources (English and Czech).

## Open decisions

- Squidex is assumed **self-hosted** (see `deploy/docker-compose.yml`); Squidex Cloud works as well by
  changing `Squidex:Url`.
- The DMS writes metadata with one service client and records the acting user in `createdBy`.
