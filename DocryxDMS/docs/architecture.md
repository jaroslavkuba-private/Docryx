# DocryxDMS architecture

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

Authentication and permissions are provided by [DocryxAD](../../DocryxAD/README.md).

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
| `DocumentHeader` | MongoDB `documents` | `LastVersion` (counter), `CurrentVersion` (pointer to the current row), `DataDictionary` (Squidex schema with the metadata, fixed at creation), denormalized `CurrentContentId`, `CurrentMetadataId`, title, type code and `IsDeleted` for fast listing. |
| `DocumentVersion` | MongoDB `document_versions` | Immutable row: `Number` (1, 2, 3, …), `Action`, `ContentId` + `ContentSha256`, `MetadataId` + `MetadataHash`, title, type, `IsDeleted`, actor, time, comment. Unique index on (`DocumentId`, `Number`). |
| `ContentInfo` | MongoDB `document_contents` | `_id` = generated content id, file name, MIME type, length, SHA-256, `Table` (where the content is). Immutable. |
| content | MongoDB **content table** of the data dictionary, e.g. `dms_invoices` | Two columns: `_id` = the same content id, which is also the id of the Squidex metadata entry of the version that added it, and `Content`. One row per stored content, never updated. See [Content tables](#content-tables). |
| large content | MongoDB GridFS bucket `document_content` | Content over 15 MB (and older content): GridFS file id = the same content id. Immutable. |
| `MetadataEntry` | Squidex schema of the type's data dictionary (e.g. `dms-invoices`) | Append-only entry per version: base fields (who, when, what, created/edited/deleted) and the type's own fields. See [metadata.md](metadata.md). |

Ids are time-ordered GUIDs (version 7) rendered as 32 hex characters.

### Versioning

Every change, **including deletion**, creates exactly one new metadata entry and one new row in the
document's ascending version series, and then moves the header's pointer to that row:

| Action | Content | Metadata entry |
| --- | --- | --- |
| `Created` | first content | first snapshot |
| `ContentAdded` | new immutable content | snapshot with the new content reference |
| `MetadataChanged` | carried over | snapshot with changed title, type or values |
| `Deleted` | carried over (kept) | snapshot with `isDeleted = true`, reason required |
| `Restored` | carried over | snapshot with `isDeleted = false`, reason required |

The next number is reserved with an atomic `$inc` on `LastVersion`, so concurrent writers never get
the same number. The pointer only moves forward (`CurrentVersion < n` condition).

Write order is content → number → metadata entry → version row → pointer. If a step fails, the
earlier writes stay as unreferenced rows and the pointer still refers to the last complete version,
so readers always see a consistent document.

### Immutability

- **Content** is written once and never changed or removed; the stores have no update or delete
  operation. Its SHA-256 is computed during upload and recorded in the content row, the version row
  and the metadata entry.
- **Metadata** entries are only ever appended. Each entry carries a hash of its canonical form
  (`MetadataHasher`), and the version row in MongoDB keeps a copy of that hash.
- **Deletion** is a soft delete recorded as a metadata entry. Nothing is physically removed; deleted
  documents are hidden from lists by default and can be restored.
- `DocumentService.VerifyAsync` recomputes all hashes and reports any metadata entry or content that
  was changed or removed outside Docryx (for example directly in Squidex or MongoDB).
- In Squidex, the DMS service client should be allowed only to create and read entries; see
  [squidex-setup.md](../../docs/squidex-setup.md).

### Direct content access

Content is addressed by its generated id. The description row and the table row (or GridFS file)
share that id, so content can be read without going through the document header.

- `OpenContentAsync(user, contentId)` – streams the bytes (for large files); dispose the result.
- `GetContentInfoAsync(user, contentId)` – name, type, size and hash without the bytes.
- `GetContentAsync(user, contentId)` – loads all bytes into memory (convenient for small files).
- `GetVersionContentAsync(user, documentId, number)` – content of a specific version.
- `GetCurrentContentAsync(user, documentId)` – content the current pointer refers to.

### Content tables

Every data dictionary names the MongoDB collection that holds the content of its documents: the
Squidex schema tag `table:<name>` (e.g. `table:dms_invoices` on `dms-invoices`; letters, digits and
`_`, not one of the collections above). Each stored content is one row with two columns:

| Column | Value |
| --- | --- |
| `_id` | Content id = id of the Squidex metadata entry of the version that added the content, so the row links straight to Squidex (`/api/content/<app>/<dictionary>/<_id>`). The metadata field `contentId` points back. |
| `Content` | The content in a form that fits its format; the format itself is the metadata field `contentMediaType`. JSON (`application/json`, `*+json`, e.g. structured invoices) is a MongoDB document, so it can be queried (`db.dms_invoices.find({ "Content.partner": "ACME s.r.o." })`; numbers are `Decimal128` and keep their decimal places). Text (`text/*` such as Markdown or plain text, XML, YAML) is a string. Anything else (PDF, images, …) is binary data. |

Immutability stays the same: a new version with new content adds a new row with a new id, and no
row is ever changed or removed, so the table holds the whole history and every metadata entry still
points to its own content. A value is only used when it gives back exactly the uploaded bytes (the
SHA-256 in the metadata must match); otherwise the next simpler form is used (JSON → text →
binary). Content larger than 15 MB (a MongoDB document may have at most 16 MB) and content stored
before the dictionary had a table stay in the GridFS bucket; `ContentInfo.Table` says where each
content is. Versions that do not add content (metadata changes, deletion) get their own entry id.

### Content storage and limits

Content over 15 MB is stored in GridFS, which splits it into chunks, so the 16 MB limit of a single
MongoDB document does not apply. Uploads are streamed: the size and SHA-256 are computed while the
bytes flow into GridFS, without buffering the whole file in memory. `DmsOptions.MaxContentBytes`
(default 2 GiB) is a safety limit; an upload that exceeds it is aborted and its partial chunks are
deleted, and no version is created.

### Reference lists in Squidex (document types, metadata fields)

Reference lists are Squidex schemas, so they are edited and translated in the Squidex UI:

| Schema | Purpose |
| --- | --- |
| `document-types` | The fixed list of document types. A new document must use an active code from it. `dataDictionary` names the schema its metadata is stored in. |
| `metadata-fields` | Localized labels of metadata fields (by field name). |
| `folders` | Folder tree: `name`, `parentId` (content id of the parent), `sortOrder`. Created, renamed and deleted (only when empty) from the app. |
| data dictionaries (`dms-*`) | One schema per dictionary: base fields + the fields of the types that use it. Read by `SquidexDataDictionaryProvider`. |
| content structures (`struct-*`) | Definitions of structured content (e.g. an invoice with items) and its generated form. Read by `SquidexContentStructureProvider`; see [structures.md](structures.md). |
| `structure-fields` | Localized labels of content structure fields (by field name). |
| lookup lists (`lookup-*`, any schema) | Číselníky offered in the generic lookup window (code, localized description, other columns; hidden, never deleted). Read and edited by `SquidexLookupProvider`; see [structures.md](structures.md#lookup-lists-číselníky). |
| `lookups` | Register of lookup lists (rozcestník): code = schema of the list, localized name. |

Both schemas have the same fields: `code` (invariant, unique), `name` (**localized**),
`sortOrder` and `isActive`. The code is stored with documents and must never be renamed; only the
name may change. Inactive entries cannot be chosen for new data, but existing documents still show
their names. `SquidexReferenceDataProvider` reads the lists and caches them for 5 minutes
(`Squidex:ReferenceCacheDuration`). The offline demo and the tests use
`ConfiguredReferenceDataProvider` with the same starter lists that are in `DocryxDMS/squidex/*.seed.json`.

Metadata *values* are language-neutral (for example invoice numbers, amounts and partner names) and
are stored in invariant typed fields of the dictionary schema (see [metadata.md](metadata.md)).

See [localization.md](../../docs/localization.md) for how texts are translated.

## Permissions

Document operations check the user's **level on the document** (see
[DocryxAD/README.md](../../DocryxAD/README.md#document-rights-docryxadaccess)):

| Operation | Required level |
| --- | --- |
| list (documents below *read* are left out), read headers, versions, metadata, content, verify | read |
| create (level on the document type), add content, change title, type, values, folder, keywords | edit |
| delete, restore, change the document's rights | delete |

Folders are guarded by the Squidex role permissions: create and rename need `documents.write`,
deleting an empty folder needs `documents.delete`.

## Open decisions

- Squidex is assumed **self-hosted** (see `deploy/docker-compose.yml`); Squidex Cloud works as well by
  changing `Squidex:Url`.
- The DMS writes metadata with one service client and records the acting user in `actorId` / `actorName`.
