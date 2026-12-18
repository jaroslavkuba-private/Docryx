# Document metadata

Every change of a document produces exactly one **metadata entry**. Entries are immutable and
append-only, so the list of entries is the complete audit trail of the document: **who** did
**what**, **when**, and what the document looked like afterwards. Deletion is an entry like any
other change. The document **content** itself is immutable: a new content is always a new,
separately stored blob.

Entries are stored in the **data dictionary** of the document's type: a Squidex schema such as
`dms-invoices` or `dms-contracts` ([dictionaries](../squidex/dictionaries/)). Every dictionary
contains the same **base fields** (below), followed by its own business fields. Document types that
name no dictionary use the generic schema `document-metadata`
([schema](../squidex/document-metadata.schema.json)), which keeps business values in a JSON field.
All fields are invariant (language-neutral).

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
| `changedFields` | tags | What changed compared to the previous entry: `title`, `documentType`, `content`, `isDeleted`, `folderId`, `tags`, `documentNumber`, `values.<key>`. |

### Resulting state (snapshot)

| Field | Type | Description |
| --- | --- | --- |
| `title` | string | Document title. |
| `documentType` | string | Code from the `document-types` schema. |
| `contentId` | string | Current immutable content: `_id` of the row or GridFS file (see `contentStorage`), equal to the id of the entry that added it. |
| `contentFileName` | string | Original file name. |
| `contentMediaType` | string | MIME type. |
| `contentLength` | number | Size in bytes. |
| `contentSha256` | string | SHA-256 of the content bytes. |
| `contentStorage` | string | Where the content is: `table` (row `{ _id, Content }`, text) or `gridfs` (file, binary). Empty for content stored before content tables existed. |
| `contentLocation` | string | Name of that MongoDB collection or GridFS bucket, e.g. `dms_invoices`. |
| `isDeleted` | boolean | Whether the document is deleted. |

### Base audit fields (common to all document types)

| Field | Type | Czech label | Description |
| --- | --- | --- | --- |
| `createdAt` | date-time | Založeno | When the document was created. Copied unchanged into every entry. |
| `createdBy` | string | Založil | Who created it. |
| `modifiedAt` | date-time | Editováno | Last change of content or metadata (deletion and restore do not count). |
| `modifiedBy` | string | Editoval | Who made that change. |
| `deletedAt` | date-time | Smazáno | When the document was deleted; empty while it is not deleted. |
| `deletedBy` | string | Smazal | Who deleted it; empty while it is not deleted. |

Together with `versionNumber`, `contentId` (the content in MongoDB), `folderId`, `tags` (keywords) and the
document number these are the only fields every document type has.

### Folder and keywords

| Field | Type | Description |
| --- | --- | --- |
| `folderId` | string | Folder the document is in (content id from the `folders` schema); empty = no folder. Moving a document is a metadata change (`changedFields` = `folderId`). |
| `tags` | tags | **Keywords**: free words or phrases for finding the document (multi-word allowed, at most 60 characters each). Trimmed, inner spaces collapsed, duplicates removed ignoring case, sorted. There is no list to choose from and no hierarchy; the app suggests keywords already used on other documents. |

### Rights

| Field | Type | Description |
| --- | --- | --- |
| `access` | JSON | Rights on this document: `[{ "kind": "user" \| "role", "principal": "...", "level": "none" \| "read" \| "edit" \| "delete" }]`. Changing it needs the level *delete* and is recorded like any other change. |

Folder, tags and rights are part of the hash only when set, so entries written before folders and keywords existed keep
their hash.

### Document number

| Field | Type | Description |
| --- | --- | --- |
| `documentNumber` | string | Document number issued from a number series, e.g. `FAV2026_00005`; empty while the document has none. Never changes once set; copied into every later entry. |
| `numberSeries` | string | Code of the series (`number-series` schema) the number comes from. |

Both are part of the hash only when a number is set. See [numbering.md](numbering.md).

### Integrity

| Field | Type | Description |
| --- | --- | --- |
| `hash` | string | SHA-256 of the canonical form of all fields above and all business values. A copy is stored in the MongoDB version row, so an entry edited in Squidex is detected by `VerifyAsync`. |

## Business metadata (data dictionaries)

Each document type names its data dictionary in the `dataDictionary` field of `document-types`.
The dictionary's own fields (every schema field that is not a base field) are the metadata fields
of that type; their Squidex field type decides the data type:

| Squidex field type | Docryx type | Stored and hashed as |
| --- | --- | --- |
| String | text | trimmed text |
| Number | number | invariant number without trailing zeros, e.g. `1200.5` |
| DateTime | date | `yyyy-MM-dd` (written to Squidex as midnight UTC) |
| Boolean | yes/no | `true` / `false` |

Input in the user's language is accepted (`1 200,50`, `18.12.2026`). An empty value removes the
value. **Additional values can be added to any document at any time**: values whose key is not a
field of the dictionary are stored as text in the dictionary's `values` JSON field (the app offers
the fields of the `metadata-fields` list for this). A dictionary schema without a `values` field
accepts only its own fields. Labels are localized through the
`metadata-fields` list (by field name), falling back to the Squidex field label.

Starter dictionaries:

| Dictionary | Document types | Fields |
| --- | --- | --- |
| `dms-invoices` | invoice-received, invoice-issued, receipt | number, partner, issue-date, taxable-date, due-date, amount, currency, variable-symbol, note |
| `dms-contracts` | contract, order, quote | number, partner, issue-date, valid-from, valid-to, amount, currency, note |
| `dms-bank-statements` | bank-statement | account-number, period-from, period-to, note |
| `dms-hr` | hr | employee, issue-date, note |
| `dms-general` | delivery-note, correspondence, other | number, partner, subject, issue-date, note |

To add a field, add it to the dictionary schema in Squidex (and its translations to
`metadata-fields`); Docryx picks it up within 5 minutes. A document stays in the dictionary it was
created in, so its type can only change to a type with the same dictionary. Changing a value
appends a new entry; the previous value stays in the earlier entry.

## Example history

| v | action | actor | changedFields | reason |
| --- | --- | --- | --- | --- |
| 1 | `Created` | alice | `title`, `documentType`, `content`, `values.number` | |
| 2 | `MetadataChanged` | alice | `values.amount`, `values.due-date` | |
| 3 | `ContentAdded` | bob | `content` | better scan |
| 4 | `Deleted` | owner | `isDeleted` | duplicate |
| 5 | `Restored` | owner | `isDeleted` | deleted by mistake |

### Search

The document list can be filtered by a search text that matches the title or any keyword as a
"contains", ignoring case and diacritics (`potreby` finds `kancelářské potřeby`). MongoDB keeps a
folded `SearchKey` (title + keywords) on each document header for this; headers written before it
existed get one when the app starts.
