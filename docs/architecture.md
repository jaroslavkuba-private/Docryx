# Architecture

## Overview

```mermaid
flowchart LR
    UI[Docryx.Desktop<br/>Avalonia] --> AD[DocryxAD<br/>authentication + permissions]
    UI --> DMS[DocryxDMS<br/>DocumentService]
    AD -->|app client + role| SQ[(Squidex)]
    DMS -->|metadata entries| SQ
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
| `DocumentHeader` | MongoDB `documents` | Title, type, `LastVersion` (counter), `CurrentVersion` (pointer to the current row), denormalized `CurrentContentId` / `CurrentMetadataId`. |
| `DocumentVersion` | MongoDB `document_versions` | Immutable row: `Number` (1, 2, 3, …), `ContentId`, `MetadataId`, `Change` (`Created`, `Content`, `Metadata`), author, time, comment. Unique index on (`DocumentId`, `Number`). |
| `DocumentContent` | MongoDB `document_contents` | `_id` = generated id, bytes stored inline, file name, MIME type, length, SHA-256. Immutable. |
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

- `GetContentAsync(user, contentId)` – by content id, without going through the document.
- `GetVersionContentAsync(user, documentId, number)` – content of a specific version.
- `GetCurrentContentAsync(user, documentId)` – content the current pointer refers to.

### Limits

Content is stored inline in a MongoDB document, which is limited to 16 MB. `DmsOptions.MaxContentBytes`
(default 15 MB) rejects larger uploads. If larger files are needed, `IContentStore` can be implemented
with MongoDB GridFS without changing the rest of the system.

## Desktop client

`Docryx.Desktop` (Avalonia 12, MVVM via CommunityToolkit.Mvvm) offers sign-in with a Squidex client,
an offline demo on in-memory stores, a document list, the version series with download of any
version's content, and appending metadata.

## Open decisions

- Squidex is assumed **self-hosted** (see `deploy/docker-compose.yml`); Squidex Cloud works as well by
  changing `Squidex:Url`.
- Document types are a free-form string for now (e.g. `invoice`, `contract`).
- The DMS writes metadata with one service client and records the acting user in `createdBy`.
