# Old-name guards

The old-name guards (D079.11) fail a build that still uses a name the Runic Artifex rename replaced. They ship in
`build/RunicArtifex.Translations.RenamedNames.targets` of `RunicArtifex.Translations.Build`, which
`build/RunicArtifex.Translations.Build.targets` imports, through 1.0.x, and are removed in 2.0.

| Kind | Reported when | Code |
| --- | --- | --- |
| `packages` | an old package ID is in the package graph: a `PackageReference`, or a package NuGet resolved (`PackageDependencies` after `ResolvePackageAssets`) | `RAXTR0110` |
| `msbuild` | the project, its imports or the command line sets an old public property or item | `RAXTR0086` |
| `environment` | an old environment variable is set, and its new name is not | `RAXTR0111` |

Each name is reported once, and the message names the new name; a package error also names `rax migrate`. `RAXTR0086` is
the code that already reports the names from before the `Runic` prefix, so a renamed MSBuild name has one code. The codes
are in [the diagnostics reference](../../docs/guides/translations/diagnostics.md#raxtr0110). 0.16 listed no name.
0.17, the rename release, lists the 8 package IDs of Translations 0.16 (`RAXTR0110`) and 33 of its 34 public build
properties and items (`RAXTR0086`). The packed-catalog item is left out: a library packed before the rename declares
it in its `buildTransitive` props, and the build reads it there as the former item, with `RAXTR0109` (rename plan
§6.4). Four of the MSBuild names are also read by sdk and stay quiet while a project sets both spellings
(`whenNewUnset`), as it must while it still uses SDK 0.24. 0.18 lists the 2 environment variables that 0.16 read and
0.17 reads only by their new names (D079.25, D099.4; the review is below).

### The environment at run time

The environment list is also generated as `tools/RunicArtifex.Translations.Tool/RenamedEnvironmentVariables.g.cs`
(`family.environmentSource`), which the tool compiles, so the build and the tool report the same names (D099.1):

| Where | A former variable that is set, and its new name is not |
| --- | --- |
| The build | `RAXTR0111`, an error |
| `rax-translations` (every translations command; `--help`, `--version`, `--extension-info` and `support` still run) | the `RAXTR0111` fault, exit code 2, as human or JSON output; the message names the new variable and `rax migrate --include-scripts` |
| `rax-translations lsp` and `serve` | `rax-translations: error RAXTR0111: …` on standard error and exit code 2, before the server starts; standard output is the protocol |

A variable set beside its new name is not reported: a launcher that serves releases of both names sets both, and the
new one applies. Empty counts as unset. The Translations packages that run inside an application read none of these
variables, so no host reports them.

The review: every `RUNIC_TRANSLATIONS_*` variable that 0.16's packages and tools read. 0.17 reads none of them under its <!-- rax-rename: keep -->
former name except the removed `RUNIC_TRANSLATIONS_EDIT_ALLOW`, on purpose. <!-- rax-rename: keep -->

| 0.16 name (now `RAX_…`) | Read by (0.16) | Set by | Decision |
| --- | --- | --- | --- |
| `RUNIC_TRANSLATIONS_OMIT_SOURCE_DIAGNOSTICS` | the tool (`generate`, `verify`) | `RunicArtifex.Translations.Build` for its own tool run; a 0.16 build runs the 0.16 tool (`runic-translations`), never `rax-translations` | guard: only a user sets it under that name now <!-- rax-rename: keep --> |
| `RUNIC_TRANSLATIONS_LSP_SETTLE_DIAGNOSTICS` | the tool's language server | tests; neither DevKit 0.24 nor a later one sets it | guard <!-- rax-rename: keep --> |
| `RUNIC_TRANSLATIONS_EDIT_ALLOW` | the Vite plugin, only to warn that 0.13 removed it | users of 0.12 and earlier | **no guard:** the Vite plugin still reads it under this name to warn that it was removed (D090.1); its successor is `RAX_DEV_ALLOW`, which sdk's guard covers as `RUNIC_DEV_ALLOW` <!-- rax-rename: keep --> |
| `RUNIC_TRANSLATIONS_MANIFEST` | the Translations Editor's frontend build only | this repository's `eng/run.mjs` | **no guard:** no package or tool reads it; the Editor is built here only <!-- rax-rename: keep --> |

Not environment variables, so no guard: `RUNIC_TRANSLATIONS_BUILD` and `RUNIC_TRANSLATIONS_COMPILER` (compile <!-- rax-rename: keep -->
constants). Other families' variables are in their own lists: `RUNIC_COMMANDLINE_*` (Command Line, which every tool <!-- rax-rename: keep -->
reads through `CommandApp`) and `RUNIC_DEV_ALLOW` (sdk). <!-- rax-rename: keep -->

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
    "buildName": "Runic Artifex Translations",   // "The Runic Artifex Translations build property X is renamed to Y."
    // no helpLinkBase: the errors carry the ID as HelpKeyword, as the other RAXTR errors of the build do
    "diagnostics": { "packages": "RAXTR0110", "msbuild": "RAXTR0086", "environment": "RAXTR0111" },
    "skipCondition": "…",                // WPF's temporary markup project reports nothing
    "root": "../..",                     // the repository root, relative to this file; outputs are relative to it
    "outputs": [ "packages/dotnet/RunicArtifex.Translations.Build/build/RunicArtifex.Translations.RenamedNames.targets" ],
    // optional: the environment list as C# too, for the family's tools and hosts
    "environmentSource": { "path": "tools/RunicArtifex.Translations.Tool/RenamedEnvironmentVariables.g.cs",
                           "namespace": "RunicArtifex.Translations.Tool", "class": "RenamedEnvironmentVariables" }
  },
  // The entries take the shape of the rename plan's rax-map.json names: old, new and (msbuild) kind.
  "packages":    [ { "old": "Runic.Translations", "new": "RunicArtifex.Translations" } ],
  "msbuild":     [ { "old": "RunicTranslationsEmitEsm", "new": "RaxTranslationsEmitEsm", "kind": "property" },
                   { "old": "RunicTranslationProject", "new": "RaxTranslationProject", "kind": "item",
                     "whenNewUnset": false,      // true: stays quiet when the project also sets the new name
                     "note": "…" } ],            // optional: a comment above the item
  "environment": [ { "old": "RUNIC_TRANSLATIONS_LSP_SETTLE_DIAGNOSTICS", "new": "RAX_TRANSLATIONS_LSP_SETTLE_DIAGNOSTICS" } ]
}
```

Package IDs compare without case. A family may list the old IDs of another family's packages that its own packages
cannot work beside.

`old-names.mjs` is a copy of sdk's `packages/dotnet/RunicArtifex.Application.Views/rename/old-names.mjs` (as of sdk
0.25.0, with `environmentSource` and the quiet case of a variable set beside its new name); Command Line has the same
copy. Each repository's family settings are in its input, so the copies stay identical: change the script in sdk first,
then copy it here.
