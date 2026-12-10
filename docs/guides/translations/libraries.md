# Ship translations in a library

A component library can bring its own text in its own catalog: a grid's
column menu, a date picker's labels, a framework's error messages. An
application that uses the library then gets, without code in the library:

- **one locale** for its own catalog and every library catalog, switched once;
- **overrides** of single library messages, and locales the library lacks,
  checked at build time;
- **updates** of library text at run time, through the same overlay packs as
  its own ([Ship translation updates without a release](ota.md)).

This guide covers what a library author does for .NET (a NuGet package) and for
the web (an npm package), and what the application does in return. The
[component-library example](../../../examples/component-library/README.md)
does all of it, with a library shipped both ways, a .NET application and a
SvelteKit application; CI builds and runs it. The .NET API is described in
[Catalogs from libraries](composition.md), and the web side in
[Several catalogs on one page](esm.md#several-catalogs-on-one-page) and the
[Vite plugin's README](../../../packages/web/vite-plugin-rax-translations/README.md#library-catalogs-from-dependencies).

## The catalog

A library's catalog is an ordinary Runic Artifex Translations project
(`translations/rax.json` and its `.ramf2` sources), with three rules:

- **Name the catalog after the package, in lower case:** `acme.widgets` for the
  NuGet package `Acme.Widgets`. Applications name overrides and packs by catalog
  ID, so it must be unique among the libraries an application uses. A .NET
  library whose catalog ID differs from its package ID gets warning `RAXTR0105`
  when it packs it. Catalog IDs that start with `rax-` or the former `runic-` are reserved for the <!-- rax-rename: keep -->
  Runic Artifex packages (`RAXTR0106`; for npm, for the `@runic-artifex` packages).
- **Make the generated code public** for .NET: `"code": { "namespace": "Acme.Widgets", "className": "WidgetsText", "visibility": "public" }`,
  so the application can register `WidgetsTextCatalog.Registration`.
- **Treat keys and inputs as API.** An application's overrides and packs are
  checked key by key against the library's catalog. Removing a key, renaming
  an input, changing its type, or adding markup to a plain-text message breaks
  the overrides that applications wrote for it: their build fails
  (`RAXTR0103`, `RAXTR0016`, `RAXTR0065`) until they change them, and packs skip the
  message at run time. Adding messages and changing wording break nothing.
  Give a message a new key when its meaning changes, and list removed or
  changed keys in the library's release notes.

Comments and `@param` lines on messages are worth writing: they reach the
application's translators through the generated documentation comments, the
editor and XLIFF exports of the overrides.

## .NET: the NuGet package

```xml
<PropertyGroup>
  <PackageId>Acme.Widgets</PackageId>
  <RaxTranslationsPackCatalog>true</RaxTranslationsPackCatalog>
</PropertyGroup>
<ItemGroup>
  <PackageReference Include="RunicArtifex.Translations" Version="0.17.0" />
  <PackageReference Include="RunicArtifex.Translations.Build" Version="0.17.0" PrivateAssets="all" />
</ItemGroup>
```

`dotnet pack` then:

- compiles the catalog into the library's assembly, as for an application;
- adds `rax/acme.widgets/` with the catalog's `rax.json`, its sources and
  `contract.json`, and `buildTransitive/Acme.Widgets.props`, which declares the
  packed catalog to every project that references the package, so the
  application's build can check overrides against it;
- depends on `RunicArtifex.Translations` `[0.17.0, 0.18.0-0.0)` (see [Versions](#versions)),
  and not on `RunicArtifex.Translations.Build`, a development dependency.

The library's code takes the application's `ITranslationContext` and never
creates a manager or switches a locale:

```csharp
public sealed class StorageMeter(ITranslationContext translations)
{
    private readonly WidgetsText _text = new(translations);

    public string Title => _text.Messages.storage_title;
    public string Usage(decimal used, decimal total) => _text.Messages.storage_usage(used: used, total: total);
}
```

`new WidgetsText(context)` throws `KeyNotFoundException` when the application did
not register the catalog. With dependency injection, register it in the
library's own extension method; only the application passes options:

```csharp
public static IServiceCollection AddAcmeWidgets(this IServiceCollection services)
{
    services.AddRaxTranslations().AddCatalog(WidgetsTextCatalog.Registration, context => new WidgetsText(context));
    return services;
}
```

A WPF control library names its catalog in XAML
(`{rt:Message storage_title, Catalog=acme.widgets}`); see
[WPF control libraries](composition.md#wpf-control-libraries). A library that
packs its own `build/` or `buildTransitive/` props, or targets several
frameworks, is covered in [The library](composition.md#the-library).

### Library catalog formats

The Runic Artifex rename (0.17) renamed the packed catalog: a package packs
`rax/<catalog>/rax.json` with `*.ramf2` sources, which spell Translations' MF2
namespace `rax:` (`:rax:uuid`, `{#rax:link}`), and declares it as a
`RaxTranslationsPackedCatalog` item. A package built before the rename ships
the former names: <!-- rax-rename: keep -->
`runic/<catalog>/runic.json`, `*.rmf2` sources, the `runic:` namespace and a `RunicTranslationsPackedCatalog` item. <!-- rax-rename: keep -->
The build, the editor, the language server and `rax-translations overrides`
read a package's catalog in either format. The format follows the names: the
former namespace is read only in former-format sources, and an application's
own catalog and its override sources use the current format (a function or
markup name in the former namespace there is an error that names its `rax:`
replacement; an override seeded from a former-format library spells it in
`rax:`). When a package ships both, the `rax` one is used. A catalog in
the former format warns with [`RAXTR0109`](diagnostics.md#raxtr0109), through
1.0.x.

An npm package built before the rename declares its catalog under the former
names as well: <!-- rax-rename: keep -->
`package.json#runicTranslations`, `exports["./runic-translations"]` and a packed `runic.json` with `*.rmf2` sources. <!-- rax-rename: keep -->
The Vite plugin's `dependencies: "auto"`, the editor, the language server and
`rax-translations overrides` read it the same way when the package has no
`raxTranslations`, with `RAXTR0109`. The plugin regenerates it with the
application's overrides and locales over the shared runtime, and its contract
fingerprint stays the one of the library's prebuilt catalog, whose manifest
spells the execution contract in the former names too.

Reading the former format does not spare a library its rebuild. A library
packed with Translations 0.16 or earlier depends on the former
`Runic.Translations` package, and a package of a former ID in an application's <!-- rax-rename: keep -->
package graph fails the build with [`RAXTR0110`](diagnostics.md#raxtr0110):
packages of the former and the new IDs do not work together. Rebuild such a
library with the current release and republish it before an application on
0.17 or later uses it. An npm library built with 0.16 or earlier depends on no
Translations package, so an application can keep using it until it is rebuilt
(read with `RAXTR0109` from 0.18; Translations 0.17 skipped it, see
[Upgrading from 0.16](../../../eng/release/notes/0.17.0.md#upgrading-from-016)).

## The web: the npm package

An npm package ships the same catalog twice: prebuilt, so that it works in any
bundler, and as sources, so that an application's Vite build can regenerate it
with its overrides and locales.

```json
{
  "name": "@acme/widgets",
  "type": "module",
  "exports": {
    ".": { "types": "./index.d.ts", "default": "./index.js" },
    "./rax-translations": "./dist/translations/acme.widgets.esm-v5/web-module-manifest-v3.json"
  },
  "raxTranslations": { "catalog": "acme.widgets", "project": "./translations/rax.json" },
  "files": ["index.js", "index.d.ts", "dist/translations", "translations"],
  "scripts": {
    "build": "dotnet tool run rax-translations -- generate --project translations --output dist/translations --emit-esm"
  }
}
```

- Build the prebuilt catalog before packing (`rax-translations generate
  --emit-esm`), and export its web module manifest as `./rax-translations`.
- `raxTranslations.project` names the packed `rax.json`; its sources must be
  in the package.
- The library imports its catalog by a relative path, never by a
  `virtual:rax-translations/...` ID, so it builds without the Vite plugin:

  ```js
  import { m } from "./dist/translations/acme.widgets.esm-v5/messages.js";

  export const storageTitle = () => m.storage_title();
  ```

- The library needs no dependency on a Runic Artifex package: the generated modules
  are self-contained. It sets no locale: its runtime reads the page's shared
  locale channel and, on a server, the request's locale (both since 0.9; see
  [Several catalogs on one page](esm.md#several-catalogs-on-one-page)). A
  component that calls `m.*()` while it renders, such as a Svelte component,
  renders again on a switch when the application's resolver reads reactive
  state, as `useMessageLocale` does.

One package, one catalog ID: two packages with one catalog, or two versions of
one library in an application, fail the application's build with
`dependencies: "auto"` (install one version).

## The application

**.NET.** Register the application's catalog and the library's in one context,
and switch it once:

```csharp
TranslationContext translations = TranslationContext.CreateBuilder()
    .AddCatalog(ShopTextCatalog.Registration)
    .AddCatalog(WidgetsTextCatalog.Registration)
    .AddOverlays(ShopTextCatalog.Overlays)      // the build-time overrides below
    .Build(settings.Language);

await translations.SetLocaleAsync("fr");
```

**Web.** Turn on discovery in the Vite plugin, and set the locale once in the
root component; on the server, pass the application's `runWithLocale` to
SvelteKit's `createLocaleHandle`:

```ts
raxTranslations({ dependencies: 'auto' })
```

```svelte
<script lang="ts">
  import { useMessageLocale } from '@runic-artifex/translations-svelte';
  useMessageLocale(locale);   // the application's catalog and every library catalog
</script>
```

**Overrides and added locales.** Both builds read the same layout, and one
`translations/` directory can serve both, as in the example, where the .NET
application and the SvelteKit application share it:

```text
translations/
  rax.json                         "overrides": [{ "catalog": "acme.widgets", "from": ["Acme.Widgets", "@acme/widgets"] }]
  overrides/acme.widgets/en.ramf2     the application's wording of single messages
  overrides/acme.widgets/fr.ramf2     a locale the library lacks
```

`from` names the package that ships the catalog: the NuGet package ID for a
.NET build, the npm package name for a Vite build, or both in an array. Each
build matches the packages of its own kind (NuGet IDs never contain `@` or
`/`), and reports `RAXTR0104` only when none of them ships the catalog. Each
override is validated against that package's catalog. Overrides apply
**locale-first**: a German user sees the library's German text even where the
application overrides the English one. A locale the overrides add falls back
to its nearest CLDR parent among the library's locales and the added ones
(`de-CH` to `de`), else to the library locale that CLDR likely subtags match,
else to the library's base locale; the same chain applies in .NET and on the
web. Details: [Build-time overrides](composition.md#build-time-overrides).

**Run-time updates.** An application can also install packs for a library's
catalog at run time (`TranslationOverlay.FromPacks("acme.widgets", …)` in .NET,
`installLocalePack` from `virtual:rax-translations/acme.widgets/dynamic` on
the web). They follow the same per-key and locale-first rules; see
[Ship translation updates without a release](ota.md).

## Versions

Code generated by release N runs on the runtime of release N or later within
the same minor before 1.0, and within the same major from 1.0. A library packed
with `RunicArtifex.Translations.Build` 0.17.0 therefore depends on
`[0.17.0, 0.18.0-0.0)`; an application may use a later 0.17 runtime, and gets NuGet
warning `NU1608` with a runtime outside the range. Release a library update for
each breaking Translations release. Don't pack with
`RunicArtifex.Translations.Build` 0.9.0: it wrote the upper bound `0.10.0-0`, and
nuget.org rejects a package with that bound.

On the web, a library's prebuilt modules carry their own runtime. A catalog
generated before 0.9 keeps its own locale state and does not read the shared
locale channel; [Several catalogs on one page](esm.md#several-catalogs-on-one-page)
shows how an application drives it. With `dependencies: "auto"`, the
application's compiler regenerates every library catalog over one shared
runtime, and the regenerated catalog must keep the contract fingerprint of the
prebuilt one, so the package's sources and prebuilt modules must come from one
build.

## Test the library

- Run `rax-translations validate` (and `status`, for translation coverage) in
  the library's CI, as for an application.
- Test the text through a context with the catalog registered, the way an
  application uses it, in every locale the library ships:

  ```csharp
  TranslationContext translations = TranslationContext.CreateBuilder().AddCatalog(WidgetsTextCatalog.Registration).Build("de");
  Assert.Equal("Speicher", new StorageMeter(translations).Title);
  ```

- Check the packages: the `.nupkg` contains `rax/<catalog>/contract.json`, and
  `npm pack --dry-run` lists the prebuilt manifest and the `rax.json` that
  `raxTranslations.project` names.

## Limits

- An application overrides a library it references as a package. A library in
  the same solution, referenced with `ProjectReference`, cannot be overridden
  yet (`RAXTR0104`).
- On the web, discovery needs `node_modules`: Yarn Plug'n'Play is not supported
  by `dependencies: "auto"`, and a catalog library that the application reaches
  only through a package without `raxTranslations` is not found; add it to the
  application's dependencies.
- After changing an installed package, restart the Vite development server;
  Vite does not watch `node_modules`.
