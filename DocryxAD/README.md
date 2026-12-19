# DocryxAD

Authentication and authorization module of Docryx: *who is the user* and *what may they do*.
Everything about users, roles and permissions lives here; other modules (DocryxDMS) only ask
DocryxAD whether a user may do something and store the rights of a document as data.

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
DocryxDMS stores them but does not interpret them: it calls `IDocumentAuthorizer`
(`DocumentAuthorizer`), which loads the user's roles from `IAccessPolicyProvider` and evaluates
the level, validates rights before they are saved (`UnknownAccessRoleException` for a role that
does not exist) and lists the roles. `AccessEntries` (sorting, comparison, the canonical form used
in metadata hashes) and `AccessEntryJson` (the Squidex `access` field) are the shared formats.

Roles are read with the DocryxAD service client (`SquidexServiceClient`), configured in the
`Squidex` section next to the sign-in settings. It reads only `access-roles` and `access-users`;
by default it is the same client as the DMS service client (`ServiceClientId`,
`ServiceClientSecret`), see [docs/squidex-setup.md](../docs/squidex-setup.md).

## Registration

```csharp
services.AddDocryxAD(o => configuration.GetSection(SquidexAuthOptions.SectionName).Bind(o)); // Squidex
services.AddDocryxADInMemory(DemoAccess.Roles);                                              // offline demo, tests
```

Both register `IAccessControl`, `IAccessPolicyProvider` and `IDocumentAuthorizer`; `AddDocryxAD`
also registers `IDocryxAuthenticator`. DocryxDMS requires one of them.

Because everything goes through `IDocryxAuthenticator`, another identity source (for example Active
Directory or Microsoft Entra ID) can replace Squidex later without changes to the other modules.

| Path | Content |
| --- | --- |
| `src/Docryx.AD` | The library: sign-in, permissions, roles, document rights. |
| `src/Docryx.AD.Desktop` | Avalonia screens used by `Docryx.Desktop`: sign-in (`SignInView`, client secret or PIN) and the editor of a document's rights (`DocumentAccessView`). Texts in `Resources/AdStrings.resx` (+ `AdStrings.cs.resx`). |
| `tests/Docryx.AD.Tests` | xUnit v3 tests. |

## Remembered user and PIN sign-in (`Docryx.AD.Local`)

`LocalSignInStore` keeps per-machine sign-in state in `%APPDATA%/Docryx/signin.json`
(`~/.config/Docryx/signin.json` on Linux/macOS):

- **Last signed-in user** – only the client id is stored, so the sign-in screen can be prefilled.
- **PIN** (optional, 4–12 digits) – lets the user sign in again without typing the client secret.
  The secret is encrypted with AES-256-GCM using a key derived from the PIN with
  PBKDF2-SHA256 (600,000 iterations, random salt). On Windows the encrypted blob is additionally
  protected with DPAPI (current Windows user), so the file is useless on another machine or account.
  The secret is never written in plain text.
- **Lockout** – after 5 wrong PIN attempts the stored secret is deleted and the user must sign in
  with the client secret again. "Forget PIN" deletes it immediately.

A PIN is a convenience for a personal workstation; it is only as strong as the machine account it
lives on. The secret itself is still verified against Squidex on every sign-in.
