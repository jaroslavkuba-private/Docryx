# Czech for the Squidex admin

Squidex has no Czech translation of its admin UI yet. This folder contains one (machine translated, waiting for a review)
and builds a custom Squidex Docker image that shows it. `deploy/docker-compose.yml` uses this image, so the Docryx Squidex
admin can be switched to Czech. The translation is shared with the MyTripMoto project (same files); after the review the
same files can be contributed to the [official Squidex](https://github.com/Squidex/squidex).

This only translates the Squidex admin itself (menus, buttons, dialogs, server messages). Docryx's own texts are in
resx files and Squidex schema labels, see [docs/localization.md](../../docs/localization.md).

## Contents

| File | Content |
| --- | --- |
| `frontend_cs.json` | admin UI texts (menu, buttons, dialogs, errors), about 1,400 strings |
| `backend_cs.json` | server texts (sign-in, setup, validation, history), about 450 strings |
| `en/` | English originals for comparison, **same order and line numbers** |
| `Dockerfile` | builds Squidex 7.24.0 with Czech (used by `deploy/docker-compose.yml`) |

## Editing the texts

1. Open `frontend_cs.json` in VS Code and `en/frontend_en.json` next to it (*Split Right*); line 100 matches line 100.
2. Change only the text **after the colon**: `"common.save": "Uložit"`.
3. Keep **placeholders** `{user}`, `{count}`, `{field|upper}`, `{[Name]}` exactly (they may move in the sentence; in
   `backend_cs.json` keep the order of `annotations_…` placeholders), keep **markup** (`**bold**`, `` `code` ``, links,
   `<code>`, `\n`), write quotes inside texts as `\"` or Czech „ “.
4. Save, rebuild the image (below) and check the admin.

Terminology (keep it consistent): App = aplikace, Asset = soubor, Content item = položka obsahu, Schema/Field = schéma/pole,
Client Secret = tajný klíč klienta, Contributor = spolupracovník, Rule/Trigger/Step/Flow = pravidlo/spouštěč/krok/tok,
Plan/Subscription = tarif/předplatné, Tag = štítek, Publish/Unpublish = publikovat/zrušit publikování, Draft = koncept,
Localizable = lokalizovatelné, Master language/Fallback = hlavní/záložní jazyk, Job/Backup/Restore = úloha/záloha/obnovení.
The admin uses the formal "vy".

## Seeing it locally

`deploy/docker-compose.yml` builds Squidex from this folder, so Czech is always available: `docker compose up -d` in `deploy/`.

- The first build takes about **5–10 minutes** (it downloads the Squidex sources and rebuilds the server).
  **After editing texts** add `--build`: `docker compose up -d --build`.
- Data in MongoDB stays, only the Squidex program changes.
- Open <http://localhost:8080>, profile (top right) → **Language** → **Čeština** (automatic with a Czech browser).
  Hard refresh with **Ctrl+F5** if you do not see a change.

A failed build is usually broken JSON (missing comma or quote). Check it in PowerShell:
`Get-Content deploy\squidex-cs\frontend_cs.json -Raw | ConvertFrom-Json | Out-Null` (no output = OK).

If Docker Desktop runs out of memory during the build, give it more memory (Settings → Resources); the Dockerfile
already builds with a single process to keep memory low.

## Upgrading Squidex

The version is pinned to `7.24.0` in `deploy/docker-compose.yml` (image tag and `SQUIDEX_VERSION`). To upgrade, change
both, compare `en/*.json` with `backend/i18n/source/*_en.json` of the new Squidex version, translate new keys and
rebuild.

## How it works

Squidex keeps texts in `backend/i18n/source/`; its *Squidex.Translator* produces the file embedded in the server and
`Texts.xx.resx` for server messages. The `Dockerfile` downloads the Squidex 7.24.0 sources, adds `cs`, copies these
translations, runs the translator and rebuilds the server; the web UI is taken from the official image with "Čeština" added
to the language menu.

## Contributing upstream (after the review)

Like [the Polish translation](https://github.com/Squidex/squidex/pull/1377): a pull request to `Squidex/squidex` adding
`backend/i18n/source/frontend_cs.json`, `backend_cs.json`, the generated `backend/i18n/frontend_cs.json`,
`backend/src/Squidex.Shared/Texts.cs.resx` and `cs` in `WebExtensions.cs`, the translator's `Commands.cs`, `Squidex.csproj`
and `frontend/src/app/shared/state/ui-languages.ts`.
