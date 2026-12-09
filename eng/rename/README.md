# Old-name guards

The old-name guards (D079.11) fail a build that still uses a name the Runic Artifex rename replaced. They ship in
`build/RunicArtifex.Translations.RenamedNames.targets` of `RunicArtifex.Translations.Build`, which
`build/RunicArtifex.Translations.Build.targets` imports, through 1.0.x, and are removed in 2.0.

| Kind | Reported when | Code |
| --- | --- | --- |
| `packages` | an old package ID is in the package graph: a `PackageReference`, or a package NuGet resolved (`PackageDependencies` after `ResolvePackageAssets`) | `RAXTR0110` |
| `msbuild` | the project, its imports or the command line sets an old public property or item | `RAXTR0086` |
| `environment` | an old environment variable is set | `RAXTR0111` |

Each name is reported once, and the message names the new name; a package error also names `rax migrate`. `RAXTR0086` is
the code that already reports the names from before the `Runic` prefix, so a renamed MSBuild name has one code. The codes
are in [the diagnostics reference](../../docs/guides/translations/diagnostics.md#raxtr0110). 0.16 listed no name.
0.17, the rename release, lists the 8 package IDs of Runic Translations 0.16 (`RAXTR0110`) and 33 of its 34 public build
properties and items (`RAXTR0086`); no environment variable, since 0.16 read none that a user sets. The packed-catalog
item is left out: a library packed before the rename declares it in its `buildTransitive` props, and the build reads it
there as the former item, with `RAXTR0109` (rename plan §6.4). Four of the MSBuild
names are also read by rax-sdk and stay quiet while a project sets both spellings (`whenNewUnset`), as it must while it
still uses SDK 0.24.

## Changing the list

Edit [`old-names.json`](old-names.json), then regenerate and run the tests:

```sh
bun eng/rename/old-names.mjs           # or node
bun eng/rename/old-names.mjs --check   # what the test checks
dotnet run --project tests/dotnet/RunicArtifex.Translations.Build.Tests --configuration Release -- --treenode-filter "/*/*/OldNameGuardsTests/*"
```

The input, version 1:

```jsonc
{
  "version": 1,
  "family": {
    "token": "RaxTranslations",        // prefix of the private items and the guard targets
    "buildName": "Runic Translations",   // "The Runic Translations build property X is renamed to Y."
    // no helpLinkBase: the errors carry the ID as HelpKeyword, as the other RAXTR errors of the build do
    "diagnostics": { "packages": "RAXTR0110", "msbuild": "RAXTR0086", "environment": "RAXTR0111" },
    "skipCondition": "…",                // WPF's temporary markup project reports nothing
    "root": "../..",                     // the repository root, relative to this file; outputs are relative to it
    "outputs": [ "packages/dotnet/RunicArtifex.Translations.Build/build/RunicArtifex.Translations.RenamedNames.targets" ]
  },
  // The entries take the shape of the rename plan's rax-map.json names: old, new and (msbuild) kind.
  "packages":    [ { "old": "Runic.Translations", "new": "RunicArtifex.Translations" } ],
  "msbuild":     [ { "old": "RunicTranslationsEmitEsm", "new": "RaxTranslationsEmitEsm", "kind": "property" },
                   { "old": "RunicTranslationProject", "new": "RaxTranslationProject", "kind": "item",
                     "whenNewUnset": false,      // true: stays quiet when the project also sets the new name
                     "note": "…" } ],            // optional: a comment above the item
  "environment": [ { "old": "RUNIC_TRANSLATIONS_X", "new": "RAX_TRANSLATIONS_X" } ]
}
```

Package IDs compare without case. A family may list the old IDs of another family's packages that its own packages
cannot work beside.

`old-names.mjs` is a copy of rax-sdk's `packages/dotnet/Runic.Application.Views/rename/old-names.mjs`; rax-cli-sdk
has the same copy. Each repository's family settings are in its input, so the copies stay identical: change the script in
rax-sdk first, then copy it here.
