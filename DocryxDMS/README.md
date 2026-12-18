# DocryxDMS

Document management module of Docryx.

- A document consists of **immutable content** (text such as JSON or Markdown as a row `{ _id, Content }` in the MongoDB
  table named by the document's data dictionary, e.g. `dms_invoices`; binary files in the GridFS
  bucket of the same name; addressed by a generated id that is also the id of the Squidex metadata
  entry) and
  **append-only metadata** (Squidex schema `document-metadata`).
- Every change, including deletion, appends one metadata entry recording who, when and what, and
  one row of the document's ascending version series; the document points to its current row.
- Document types and metadata field labels are Squidex schemas with localized names.
- Structured content (an invoice with items, …) is JSON content defined by a Squidex schema
  `struct-*` and edited in a generated form; see [docs/structures.md](docs/structures.md).

| Path | Content |
| --- | --- |
| `src/Docryx.DMS` | The library (`DocumentService`, stores for MongoDB, Squidex and in-memory). |
| `tests/Docryx.DMS.Tests` | xUnit v3 tests. |
| `squidex/` | Squidex schema definitions and starter data. |
| [`docs/architecture.md`](docs/architecture.md) | Data model, versioning, immutability, content storage. |
| [`docs/metadata.md`](docs/metadata.md) | The metadata entry: fields, audit, integrity hash. |
| [`docs/numbering.md`](docs/numbering.md) | Number series (evidenční řady) and document numbers. |
| [`docs/structures.md`](docs/structures.md) | Structured content (e.g. invoices with items) stored as JSON and edited in generated forms; lookup lists (číselníky). |

Depends on [DocryxAD](../DocryxAD/README.md) for permissions.
