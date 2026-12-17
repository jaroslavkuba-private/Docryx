# Document metadata

Every change of a document produces exactly one **metadata entry**. Entries are immutable and
append-only, so the list of entries is the complete audit trail of the document: **who** did
**what**, **when**, and what the document looked like afterwards. Deletion is an entry like any
other change. The document **content** itself is immutable: a new content is always a new,
separately stored blob.

Entries are stored in the Squidex schema `document-metadata`
([schema](../squidex/document-metadata.schema.json)); all fields are invariant (language-neutral).

## Fields

### Identification

| Field | Type | Description |
| --- | --- | --- |
| `documentId` | string | The document. |
| `versionNumber` | number | Version this entry belongs to (1, 2, 3, …). One entry per version. |

### Who, when, what (audit)

| Field | Type | Description |
| --- | --- | --- |
| `action` | string | `Created`, `ContentAdded`, `MetadataChanged`, `Deleted`, `Restored`. |
| `occurredAt` | date-time | When it happened (UTC, whole seconds). |
| `actorId` | string | Id of the user (from DocryxAD). |
| `actorName` | string | Display name of the user at that time. |
| `reason` | string | Reason or comment. Required for `Deleted` and `Restored`. |
| `changedFields` | tags | What changed compared to the previous entry: `title`, `documentType`, `content`, `isDeleted`, `values.<key>`. |

### Resulting state (snapshot)

| Field | Type | Description |
| --- | --- | --- |
| `title` | string | Document title. |
| `documentType` | string | Code from the `document-types` schema. |
| `contentId` | string | Current immutable content (MongoDB/GridFS). |
| `contentFileName` | string | Original file name. |
| `contentMediaType` | string | MIME type. |
| `contentLength` | number | Size in bytes. |
| `contentSha256` | string | SHA-256 of the content bytes. |
| `values` | JSON | Business metadata (key → value). Keys preferably from the `metadata-fields` schema. |
| `isDeleted` | boolean | Whether the document is deleted. |

### Integrity

| Field | Type | Description |
| --- | --- | --- |
| `hash` | string | SHA-256 of the canonical form of all fields above. A copy is stored in the MongoDB version row, so an entry edited in Squidex is detected by `VerifyAsync`. |

## Business metadata (`values`)

Starter keys, maintained with localized labels in the `metadata-fields` schema:

| Key | English | Czech |
| --- | --- | --- |
| `number` | Document number | Číslo dokladu |
| `partner` | Business partner | Obchodní partner |
| `issue-date` | Issue date | Datum vystavení |
| `due-date` | Due date | Datum splatnosti |
| `amount` | Amount | Částka |
| `currency` | Currency | Měna |
| `note` | Note | Poznámka |

Values are language-neutral strings. Changing a value appends a new entry; the previous value
stays in the earlier entry.

## Example history

| v | action | actor | changedFields | reason |
| --- | --- | --- | --- | --- |
| 1 | `Created` | alice | `title`, `documentType`, `content`, `values.number` | |
| 2 | `MetadataChanged` | alice | `values.amount`, `values.due-date` | |
| 3 | `ContentAdded` | bob | `content` | better scan |
| 4 | `Deleted` | owner | `isDeleted` | duplicate |
| 5 | `Restored` | owner | `isDeleted` | deleted by mistake |
