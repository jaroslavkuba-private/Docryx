# Structured content and generated forms

Some documents are not just files but **data**: an invoice with its lines, an order, a delivery
note. DocryxDMS stores such data as **structured content**: a JSON document that is the document's
content, immutable like any other content. The data are edited in a **form generated from the
content structure**, so a new kind of structured document needs no code, only a Squidex schema.

```mermaid
flowchart LR
    S[Squidex schema struct-invoice<br/>fields, items, formulas] -->|defines| F[Generated form<br/>Docryx.Desktop]
    F -->|JSON data| SVC[StructuredDocumentService]
    SVC -->|new immutable content<br/>application/vnd.docryx.structured+json| C[(content table, e.g. dms_invoices)]
    SVC -->|mapped values, same version| M[(metadata entry<br/>dms-invoices)]
```

## Content structure

A content structure is a Squidex schema named `struct-*` (for example
[`struct-invoice`](../squidex/structures/struct-invoice.schema.json)). It only *defines* the data; no
Squidex content items are written to it. A document type names its structure in the
`contentStructure` field of `document-types`.

| Starter structure | Document types | Content |
| --- | --- | --- |
| [`struct-invoice`](../squidex/structures/struct-invoice.schema.json) | `invoice-issued`, `invoice-received` | Partner, dates, VS, currency, items (quantity × price, VAT) and totals. |
| [`struct-person`](../squidex/structures/struct-person.schema.json) | `person` | One name (titles, first and last name); a list of positions (position from `lookup-positions`, company, IČO, since, until, primary); lists of addresses (type, street, postal code, city, country, all linked to lookup lists), phones, e-mails, websites and messengers. |
| [`struct-partner`](../squidex/structures/struct-partner.schema.json) | `partner` | Name, IČO, DIČ, VAT payer, legal form, registry court and file number, established on, registered capital, business activities, data box; lists of addresses, persons with their positions (from `lookup-positions`, since, until), phones, e-mails and websites. |

| Squidex field | Structure field | Form editor |
| --- | --- | --- |
| String | text | text box; `TextArea` editor = multi-line; `allowedValues` = drop-down; `pattern` = required format (e.g. e-mail, IČO) |
| Number | number (`minValue`, `maxValue`, tags `decimals:`, `digits:`) | right-aligned text box, typed in the user's culture (`1 200,50`) |
| DateTime | date (stored `yyyy-MM-dd`) | calendar picker |
| Boolean | yes/no | check box |
| References (to a lookup list, max 1 item; tags `lookup:`, `default:`) | text picked from the list | text box with **…** (lookup window); in Squidex a drop-down showing "code - description" |
| Array | collection of items with the nested fields (`maxItems`) | editable table with add/remove |

- Field names must start with a letter and contain only letters and digits (camelCase, e.g.
  `unitPrice`), so formulas can use them.
- `isRequired` makes a value required; on a collection it requires at least one item.
- `defaultValue` fills a value that is missing (new data, new item); a value cleared by the user stays empty.
- Hidden fields are ignored.
- Drop-down values are stored as language-neutral codes (`mobile`); their names come from
  `structure-fields` entries `<field>:<value>` (e.g. `status:open` → *Otevřeno*), falling back to the code.
- Labels come from the `structure-fields` list (code = field name, **localized** `name`), falling back
  to the Squidex field label and then to the field name.

### Groups

Fields are grouped in the form by Squidex **UI fields with the Separator editor** (*Add field → UI →
Separator* in the schema editor). A separator starts a titled, collapsible box; the fields after it
belong to it until the next separator. Fields before the first separator are shown without a box.

| Separator tag | Meaning |
| --- | --- |
| `columns:<n>` | The group's fields are laid out in *n* columns (1–6), row by row; collections always take the full width. |
| `collapsed` | The group starts collapsed. |

- The group title comes from `structure-fields` (code = the separator's name, e.g. `groupContacts`),
  falling back to the Squidex label.
- Groups hold no data and only exist at the top level (not inside a collection).
- A group with a single collection shows only the group title.
- Tab order still follows the schema: left to right, row by row, group by group; group headers are
  not tab stops.

Behaviour that Squidex has no setting for is given by **field tags**:

| Tag | Meaning |
| --- | --- |
| `formula:<expression>` | The number is computed and read-only, e.g. `formula:round(quantity * unitPrice, 2)`. |
| `decimals:<n>` | Number fields: decimal places (0–10). Input with more decimals is rejected, computed values are rounded to it, the form shows exactly *n* decimals with group separators (`1 200,50`). `decimals:0` = whole numbers. |
| `digits:<n>` | Number fields: largest number of digits in total, decimals included (1–28, more than `decimals`), like SQL `decimal(digits, decimals)`; `digits:12` + `decimals:2` allows up to 9 999 999 999,99. Too long input or computed values are reported. |
| `metadata:<code>` | Top-level fields only: whenever the data are saved, the value is written to the metadata field `<code>` of the document (e.g. `metadata:amount`), so lists and search show it. |

### Formulas

`+ - * /`, parentheses, decimal numbers (`0.21`), field names and the functions `sum(items.total)`,
`count(items)`, `round(x)` / `round(x, decimals)`, `min(…)`, `max(…)`, `abs(x)`.

- Item fields are computed first (for every item, in field order), then the top-level fields.
- In an item, a name refers to the item's field first, then to a top-level field that is not computed.
- A formula may use a computed field only if that field is defined before it.
- Empty values count as 0; division by zero leaves the value empty.
- Values typed into computed fields are ignored; the stored value is always recomputed.
- A computed field with `decimals:<n>` is rounded to *n* places (half away from zero) before later
  formulas use it, so `round()` is only needed for other rounding.

The structure is checked when it is loaded (`StructuredData.Check`); a bad name or formula is
reported as `InvalidContentStructureException`.

### Lookup lists (číselníky)

A lookup list is **any Squidex schema** whose entries are offered in the generic lookup window. A
field gets one with the tag `lookup:<schema>/<column>`: the value of `<column>` of the picked entry is
put into the field (`lookup:<schema>` alone means column `code`). Tags `fill:<field>=<column>` copy
other columns of the same entry into other fields on the same level (top level, or the same item),
e.g. `fill:countryCode=code`. A typed value **must exist in the list** when the data are saved: the
form marks it red ("not in the lookup list") and `StructuredDocumentService` rejects it with
`StructuredDataProblem.NotInLookup`. Hidden entries still count, so older documents stay valid.
Add the tag `lookup-open` when the list should only suggest values and any text may be saved.
In the starter structures such fields are Squidex **References** fields pointing to the list schema
(editor *Dropdown*, *Tags* for postal codes), so the Squidex schema editor also offers the list.
`deploy/import-squidex.ps1` creates the lookup schemas first and replaces the schema names in
`schemaIds` with their ids; fields of `struct-*` schemas whose type changed are recreated (those
schemas hold no content).

| Starter list | Columns | Used by |
| --- | --- | --- |
| [`lookup-currencies`](../squidex/lookups/lookup-currencies.schema.json) | code, description | invoice `currency` |
| [`lookup-units`](../squidex/lookups/lookup-units.schema.json) | code, description | invoice item `unit` |
| [`lookup-vat-rates`](../squidex/lookups/lookup-vat-rates.schema.json) | code, description, rate (%) | invoice item `vatRate` (column `rate`) |
| [`lookup-countries`](../squidex/lookups/lookup-countries.schema.json) | code, description | address `country` of persons and partners |
| [`lookup-contact-types`](../squidex/lookups/lookup-contact-types.schema.json) | code, description | `kind` of phones and e-mails of persons and partners |
| [`lookup-address-types`](../squidex/lookups/lookup-address-types.schema.json) | code, description | address `description` of persons and partners (column `description`: the text is copied) |
| [`lookup-postal-codes`](../squidex/lookups/lookup-postal-codes.schema.json) | postal code (PSČ, not unique), part of municipality, municipality, district, region | address `zip` of persons and partners; picking fills `city` (`fill:city=municipality`). Address `city` offers the same list by municipality (`lookup:lookup-postal-codes/municipality`, `lookup-open`: foreign cities can be typed) and fills `zip`. |
| [`lookup-positions`](../squidex/lookups/lookup-positions.schema.json) | code, description | `position` in the positions of persons and in the persons of partners (column `description`: the text is copied) |

**Postal codes.** [`lookup-postal-codes.csv`](../squidex/lookups/lookup-postal-codes.csv) holds every
combination of PSČ and part of municipality (část obce) in the Czech Republic: about 15 800 rows,
2 677 postal codes. Source: the address points of the official register
[RÚIAN](https://vdp.cuzk.gov.cz/) by ČÚZK (data as of 30 Nov 2026), licensed under
[CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) (attribution: ČÚZK). Columns
`code;description;municipality;district;region`: code formatted `NNN NN`, description = part of
municipality, municipality = obec; district and region names. To refresh it, download the address
points ("Adresní místa", CSV, whole country) and the structure links (`strukturovane-CSV/vazby-cr.csv`)
from vdp.cuzk.gov.cz and take the unique `PSČ`, `Název části obce`, `Název obce` of all address
points. The import script keeps the Squidex list in sync with the file on every run: rows that are
missing are created, entries that are no longer in the file (e.g. from an older source) are hidden,
never deleted, so documents that use them stay valid. In Squidex
the field `search` (filled by the schema script with the code with and without the space, the
place, municipality, district and region, in lower case without diacritics) makes the list
searchable, e.g. `50601` or `jicin`. A postal code shared by several places shows no
"code - description" caption in the form; the municipality goes into `city`.

**Large lists and paging.** Squidex returns at most **200 entries per request**, whatever `$top`
asks for, so every reader pages until it has `total` entries (`SquidexPaging.GetAllAsync`, and
`Get-AllContent` in the import script). A list with at most 1 000 entries is loaded whole. A larger
one (postal codes) is loaded **partially**: only its first page, and

- the lookup window shows the entries page by page (setting `lookups/pageSize`, default 200,
  *Load more* adds the next page) while **search and sorting go to Squidex over the whole list**:
  every typed word must be in `search` (`contains`, ignoring case; the word is folded the same way),
  or, for a list without that field, in some text column; hidden entries are left out unless shown;
- values that a form or a document refers to are looked up by their code (`FindAsync`, an `eq`
  filter), so captions and the existence check on save work for entries outside the first page.

Small lists stay in memory and are searched there.

**Register (rozcestník).** Each list is its own schema; the schema
[`lookups`](../squidex/lookups.schema.json) lists them (code = schema name, localized name, sort
order, active). The desktop section **Lookup lists** (hamburger menu ☰, Ctrl+2) shows the register and opens the chosen list to add,
correct and hide entries. A new list appears there once it is added to the register.

- **Columns** are the visible String, Number, DateTime and Boolean fields in schema order; fields
  partitioned by language are localized. Column labels come from `structure-fields` (by field name),
  falling back to the Squidex field label.
- Every list has a `code` and a `description` (usually localized), plus any other fields (e.g. `rate`).
  The code must be unique when the Squidex field is marked unique (all starter lists except postal codes).
- Column labels can be set for one list with the `structure-fields` code `<schema>:<column>`
  (e.g. `lookup-postal-codes:description` → *Obec*).
- `sortOrder` orders the entries and `isActive` = false **hides** an entry. Entries are never
  deleted: documents keep the values they were saved with, and a hidden entry still shows its
  description next to the value in older documents.
- `title` is filled by the schema script as **"code - description"** in every language and is set as
  the field shown in references, so a Squidex reference field to the list shows e.g.
  *CZK - Česká koruna*. Nobody edits it by hand.
- Documents store the value (the code), not the description. The form shows *code - description*
  under the field.
- `deploy/import-squidex.ps1` imports the starter entries only while a list is empty; afterwards the
  lists are edited in Squidex or in the lookup window.

## Stored form

```json
{
  "$structure": "struct-invoice",
  "partner": "ACME s.r.o.",
  "issueDate": "2026-12-18",
  "currency": "CZK",
  "items": [
    { "description": "Consulting", "quantity": 8, "unit": "h", "unitPrice": 1200, "vatRate": 21,
      "amount": 9600, "vat": 2016, "total": 11616 }
  ],
  "amount": 9600,
  "vat": 2016,
  "total": 11616
}
```

- Media type `application/vnd.docryx.structured+json`, file name `<title>.json` (saving a version
  gives a readable JSON file).
- Numbers are JSON numbers without trailing zeros, dates `yyyy-MM-dd` strings, booleans JSON booleans.
- Properties follow the structure's field order. Properties that are not fields (for example from an
  older version of the structure) are kept, so changing a structure never loses data.

## Versions and metadata

`StructuredDocumentService` (registered with `AddDocryxDms` / `AddDocryxDmsInMemory`):

| Method | What it does |
| --- | --- |
| `GetStructureAsync(type)` | Structure of a document type with localized labels, or null. |
| `CreateAsync(user, NewStructuredDocument)` | Checks the data, computes formulas, stores them as version 1 together with the mapped metadata values (and the document number, as for any document). |
| `SaveAsync(user, documentId, data)` | Stores changed data as a **new content version**; mapped metadata values change **in the same version** (`changedFields` = `content`, `values.amount`, …). Returns null and creates nothing when the data are the same as the current content. |
| `GetAsync(user, documentId, version?)` | Data of the current or an older version, or null when that content is a file. |

Earlier versions keep their content; nothing is overwritten. A document whose current content is a
file (for example a scanned received invoice) can get structured content later; it becomes the next
version. Invalid data are rejected with `StructuredDataException` (each problem with its place, e.g.
`items[2].quantity`) before anything is stored. Permissions are those of the document: reading needs
*read*, creating and saving need *edit*.

## Desktop

- The sections (**Documents**, **Lookup lists**, **Number series**) are in the hamburger menu (☰,
  top left); **Ctrl+1**, **Ctrl+2** and **Ctrl+3** switch between them directly.
- **New from form…** appears when the chosen document type has a structure: enter the title, pick
  the type, fill the form, save.
- **Fill in form…** in the version pane opens the form of the selected document (filled with the
  current data, or empty when the content is a file). Saving creates a new version; the reason box
  is used as the version comment.
- **Tab order** follows the field order of the schema (change it by reordering fields in Squidex):
  top-level fields, then the items row by row, cell by cell, then *+ Add item* and the fields after
  the collection. Computed values and the remove buttons are skipped. The cursor starts in the first
  field, and a newly added item takes the focus.
- **Large lookup lists** (postal codes) open with the current value as the search text; the count
  under the list says how many entries match (e.g. *50 z 411 položek*) and *Načíst další* shows more.
- **Window size and position** are saved for each user when a window closes (setting
  `windows/<window>`) and restored when it opens again.
- **Lookup lists**: a field with a list has a **…** button right after it (Tab reaches it), or press
  **F4**, **Ctrl+↓** or **Alt+↓** in the field. The
  lookup window is the same for every list: type to search in all columns (case and diacritics are
  ignored), click a column header to sort (again to reverse), arrows move, **Enter** or a double click
  picks the entry, **Esc** closes. **New**, **Edit** and **Hide** / **Show again** change the list
  (with *Show hidden entries* the hidden ones appear dimmed); the code must be unique. Changing a
  list needs a Squidex client allowed to edit its content.
- Totals are recomputed while typing. Problems are shown after **Save**: the fields are marked red
  and listed under the form.

## Adding a structure

1. Create a schema `struct-<name>` in Squidex (or add a JSON file to `DocryxDMS/squidex/structures`
   and run `deploy/import-squidex.ps1`).
2. Add labels of new field names to `structure-fields` (English and Czech).
3. Set `contentStructure` of the document types that use it.

## Adding a lookup list

1. Create a schema (e.g. `lookup-payment-methods`) with fields `code` (String, unique), `description`
   (String, localized), any other columns, `display` (String), `sortOrder` (Number) and
   `isActive` (Boolean); a list that may grow past 1 000 entries also gets `search` (String). Copy the `scripts` and `fieldsInReferences` from a starter list, or add a
   JSON file to `DocryxDMS/squidex/lookups` and run `deploy/import-squidex.ps1`.
2. Add it to the register `lookups` (code = schema name, localized name).
3. Add labels of new column names to `structure-fields`.
4. Tag the structure fields that use it: `lookup:lookup-payment-methods`.
