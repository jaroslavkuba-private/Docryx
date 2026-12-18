# Configuration (settings)

Application parameters live in the Squidex schema [`settings`](../DocryxDMS/squidex/settings.schema.json)
(label *Konfigurace*). Connection data (Squidex URL, MongoDB, client secrets) stay in
`appsettings.json` / `appsettings.Local.json`; everything else that an administrator or a user may
change goes here.

## Parameters

Each entry is one parameter:

| Field | Meaning |
|---|---|
| `path` | Place in the tree, parts separated by `/`, e.g. `lookups/pageSize`. |
| `name` | Localized name (cs, en). |
| `type` | `group`, `integer`, `decimal`, `date`, `time`, `text`, `boolean` or `json` (dropdown in Squidex). |
| `value` | The value as text (see below). A group has none. |
| `user` | Empty = applies to the whole application. A Docryx user id (Squidex client, e.g. `docryx:kuba`) = applies only to that user and overrides the global value with the same path. |

The **tree** comes from the paths: `lookups` (type `group`) names the node, `lookups/pageSize` is a
parameter below it. Sort the Squidex list by `path` to see it in tree order.

Values are written as:

| Type | Example | Notes |
|---|---|---|
| integer | `200` | spaces allowed (`1 200`) |
| decimal | `12.5` | a decimal comma is accepted (`12,5`) |
| date | `2026-12-31` | also `31.12.2026` |
| time | `08:30` | also `8:30`, `08:30:15` |
| boolean | `true` / `false` | also `ano`/`ne`, `1`/`0` |
| json | `["a", "b"]` | a list of values or any JSON |
| text | anything | |

A value that does not match its type is ignored and the default applies.

## Parameters in use

| Path | Type | Default | Meaning |
|---|---|---|---|
| `lookups/pageSize` | integer | 200 | Rows the lookup window loads at once (10–5000). Search and sorting always cover the whole list. |
| `windows/<window>` | json | – | Size and position of a window (`MainWindow`, `StructuredFormWindow`, `LookupWindow`): `{"x":120,"y":80,"width":900,"height":600,"maximized":false}`. Saved per user by the application when the window closes. |

## Import

`deploy/import-squidex.ps1` creates the schema and, only while it is empty, the starter parameters
from [`settings.seed.json`](../DocryxDMS/squidex/settings.seed.json). Later runs never overwrite
values changed in Squidex.

The desktop app reads the settings after sign-in (global ones with the user's own values on top).
If the schema is missing, the defaults apply and the status bar says so.
