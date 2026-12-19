# Localization

Docryx uses two localization mechanisms, chosen by where the text lives:

| Text | Where | Mechanism |
| --- | --- | --- |
| Data in Squidex schemas (document type names, metadata field labels) | Squidex | Localized Squidex fields (one value per app language), translated in the Squidex UI. |
| Everything in the C# / Avalonia code (buttons, labels, messages) | `Docryx.Desktop/Resources` | .NET resx resources with a generated, strongly typed `Strings` class. |
| Sign-in, PIN and document rights screens (DocryxAD) | `DocryxAD/src/Docryx.AD.Desktop/Resources` | Same, class `AdStrings` (`AdStrings.resx`, `AdStrings.cs.resx`). |

Both follow the same UI culture, so a Czech user sees Czech buttons and Czech type names.

## Choosing the language

`Ui:Culture` in `appsettings.json` (or `appsettings.Local.json`):

```json
{ "Ui": { "Culture": "cs" } }
```

Leave it empty to use the operating system language.

## Translating the application UI (resx)

- `Resources/Strings.resx` holds the neutral (English) texts and is the source of truth.
- `Resources/Strings.cs.resx` holds the Czech translation.
- Code and XAML use the generated class: `Strings.SignIn_Button` in C#,
  `{x:Static res:Strings.SignIn_Button}` in XAML.

To **add a language** (for example German):

1. Copy `Strings.resx` to `Strings.de.resx` (and `AdStrings.resx` to `AdStrings.de.resx`).
2. Translate the `<value>` elements. Keep the `name` attributes and the `{0}` placeholders.
3. Build. A satellite assembly `de/Docryx.Desktop.resources.dll` is produced automatically;
   no code changes are needed.

To **add a text**: add it to `Strings.resx` (and its translations), then use the generated property.
Missing translations fall back to English. The resx files are plain XML, so they can be edited in any
editor or in resx tools such as ResXManager.

Library exceptions (DocryxAD, DocryxDMS) keep English messages for logs; the desktop client maps
known errors to localized texts.

## Translating Squidex data

1. In Squidex, open the app → Settings → Languages and add the languages (for example `en` as the
   master language and `cs`).
2. The `name` field of `document-types` and `metadata-fields` is localized, so each entry has a
   value per language. Translate it in the content editor.
3. Docryx picks the text for the UI culture with this fallback: exact culture (`cs-CZ`) → parent
   language (`cs`) → master language (`Dms:MasterLanguage`, default `en`) → any text → the code.

Codes (`code` field) are language-neutral and must not be translated or renamed.
