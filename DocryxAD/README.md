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

- `IAccessControl.Demand(user, permission)` is called by every operation of the other modules.

Because everything goes through `IDocryxAuthenticator`, another identity source (for example Active
Directory or Microsoft Entra ID) can replace Squidex later without changes to the other modules.

| Path | Content |
| --- | --- |
| `src/Docryx.AD` | The library. |
| `tests/Docryx.AD.Tests` | xUnit v3 tests. |
