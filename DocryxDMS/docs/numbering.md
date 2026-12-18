# Number series and document numbers

A **number series** (Czech *evidenční řada*) defines how documents get their **document number**
(*číslo dokladu*), for example `FAV2026_00005` for the fifth issued invoice of 2026.

## Series

Series are stored in the Squidex schema `number-series` and created and changed in the desktop app
(tab *Number series*). Changing them needs the permission `number-series.manage` (Squidex roles
Owner and Developer).

| Field | Description |
| --- | --- |
| `code` | Language-neutral code, e.g. `FAV`. Letters, digits, `-`, `_`; at most 32 characters. Fixed once created; documents record it. |
| `name` | Localized name. |
| `format` | Number format, see below. |
| `reset` | When the counter starts again: `Never`, `Yearly` or `Monthly`. |
| `startNumber` | First number of every counter period (default 1). |
| `documentTypes` | Codes of the document types the series is for (at least one). |
| `isDefault` | New documents of these types are numbered from this series automatically. A document type can have only one active default series. |
| `isActive` | Inactive series issue no new numbers. Series are never deleted. |
| `sortOrder` | Position in lists. |

### Format

Literal text with placeholders:

| Placeholder | Meaning | Example (5 March 2026, 7th number) |
| --- | --- | --- |
| `{YYYY}` | year | `2026` |
| `{YY}` | two-digit year | `26` |
| `{MM}` | month | `03` |
| `{N}` | the counter | `7` |
| `{N:5}` | the counter, zero-padded to 5 digits (1–12) | `00007` |

The format must contain the counter exactly once. A yearly series must contain the year and a
monthly series the year and the month, otherwise numbers of different periods would be equal.

Examples:

| Format | Reset | Numbers |
| --- | --- | --- |
| `FAV{YYYY}_{N:5}` | Yearly | `FAV2026_00001`, `FAV2026_00002`, … `FAV2027_00001` |
| `OBJ/{YY}/{MM}/{N:3}` | Monthly | `OBJ/26/03/001`, … `OBJ/26/04/001` |
| `SML-{N:4}` | Never | `SML-0001`, `SML-0002`, … |

The year and month are taken from the date the number is issued, in the time zone
`Dms:NumberingTimeZone` (default `Europe/Prague`).

## Counters

Counters are rows of the MongoDB collection `number_series_counters`, one per series and period
(`_id` = `FAV|2026`, `last` = last issued value). A number is allocated with one atomic upsert:

```
last = max(last, startNumber - 1) + 1
```

so concurrent users never receive the same value. Raising `startNumber` makes the counter jump to
it (to continue numbering taken over from another system); lowering it never reuses numbers.

## Document numbers

- **On creation** a document gets a number from the series chosen in the app; by default this is
  the default series of its type. A type without a default series gets no number unless one is chosen.
- **Later**: a document without a number can be numbered once (*Assign number*); this is recorded
  as a metadata change with `changedFields` = `documentNumber`.
- The number is part of the metadata entry (base fields `documentNumber` and `numberSeries`, see
  [metadata.md](metadata.md)) and of its hash, is copied into every later entry and **never changes**.
- The number is unique: the service checks it before writing and MongoDB has a unique index on
  `documents.DocumentNumber` (documents without a number are not indexed). A duplicate can only
  appear when a format or start number is changed so that it repeats old numbers; it is refused.
- A number is issued after the content has been stored, so a failed upload does not use a number.
  If a later step fails (e.g. Squidex is not reachable), the number stays used and the series has a
  gap; the counter is never moved back.
