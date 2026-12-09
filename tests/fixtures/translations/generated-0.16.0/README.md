# Output of Runic Translations 0.16.0

The last release before the Runic Artifex rename. `output` is what the published 0.16.0 tool
(`dotnet-runic-translations` 0.16.0 from NuGet) generated for the library catalog in `source`, with every emission (C#,
locale-v5 JSON with its asset manifest, ESM). `pack` is the translation pack the same tool made for that build from
`update`, the catalog with a corrected German text:

```sh
dotnet tool install dotnet-runic-translations --version 0.16.0 --tool-path <tools>
dotnet <tools>/.store/dotnet-runic-translations/0.16.0/dotnet-runic-translations/0.16.0/tools/net10.0/any/dotnet-runic-translations.dll \
  generate --project source --output output
dotnet <same dll> generate --project update --contract output/acme-table.de.locale-v5.json --emit-json --output pack
```

The files are frozen: never regenerate them, and the rename tooling must leave them alone (they are written in the
former names on purpose: `runic.json`, `*.rmf2`, the `runic:` namespace, the execution profile `rmf2-execution-v2` and
the runtimes' shared channel `runic.translations.locale`). They stand for a library or an application release built
before the rename, so tests check what 0.17 keeps working through 1.0.x (D096):

- `Ramf2EsmCompositionTests` runs this catalog's ESM, with its own 0.16 runtime, beside a catalog of the current
  compiler: both follow one shared locale, set from either side (D096.8).
- `Ramf2FormerReleasePackTests` loads `pack/acme-table.de.locale-v5.json` into the current .NET and web runtimes for
  the same catalog compiled by the current compiler: its fingerprint is the current one (D096.1), and its former profile
  and names are read as the current format (D096.10).

The catalog has a plural, markup (`runic:strong`), a link slot (`runic:link`), and a number option in the former
namespace (`runic:notation`).
