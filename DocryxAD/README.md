# DocryxAD

Authentication and authorization module of Docryx: *who is the user* and *what may they do*.

- `IDocryxAuthenticator` verifies credentials and returns a `DocryxUser`.
- `SquidexAuthenticator` is the first implementation. A Docryx user is a **client of the Squidex app**
  (Squidex → app → Settings → Clients). Signing in obtains a token with the client id and secret and
  reads the app as that client, which returns the client's Squidex role.
- `RoleMapping` turns the role into Docryx permissions:

  | Squidex role | Permissions |
  | --- | --- |
  | Owner, Developer | all (`documents.read`, `documents.write`, `documents.delete`, `metadata.write`, `content.read`) |
  | Editor | `documents.read`, `documents.write`, `metadata.write`, `content.read` |
  | Reader | `documents.read`, `content.read` |

- `IAccessControl.Demand(user, permission)` guards general operations (folders, reference data).

## Document rights (`Docryx.AD.Access`)

Access to a document has four ordered levels: **none < read < edit < delete** (delete also allows
changing the document's rights). The level of a user is computed by `DocumentAccess.Evaluate`:

1. Squidex **Owner/Developer** (permission `access.manage`) always have *delete*.
2. A right on the document granted to the **user** decides (it can also deny with *none*).
3. Otherwise rights on the document granted to the user's **roles** decide (highest wins).
4. Otherwise the **rules of the user's roles for the document type** decide (a rule for the type
   beats the role's `*` rule; highest across roles wins).
5. A user without any Docryx role falls back to the Squidex role: Editor = *edit*, Reader = *read*.

So every user can have different rights to the same document. Roles and their assignment live in
Squidex (schemas in [squidex/](squidex/)), read by `SquidexAccessPolicyProvider`:

| Schema | Fields |
| --- | --- |
| `access-roles` | `code`, `name` (localized), `isActive`, `rules` (array of `documentType` + `level`; `*` = any type) |
| `access-users` | `principal` (client id, e.g. `docryx:alice` or `alice`), `roles` (role codes) |

Rights on a single document are a list of `AccessEntry` (user or role + level) stored with the
document's metadata in DocryxDMS, so every change of rights is a new version with who and when.

Because everything goes through `IDocryxAuthenticator`, another identity source (for example Active
Directory or Microsoft Entra ID) can replace Squidex later without changes to the other modules.

| Path | Content |
| --- | --- |
| `src/Docryx.AD` | The library. |
| `tests/Docryx.AD.Tests` | xUnit v3 tests. |
