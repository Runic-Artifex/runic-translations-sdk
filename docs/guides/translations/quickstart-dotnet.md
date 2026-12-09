# .NET consumer quick start

This workflow installs packages into an ordinary .NET application. It requires
the .NET 10 SDK and a published Translations release; it does not require a Translations
source checkout. Replace `<VERSION>` with one exact version available on NuGet.
Use that version for the template, runtime, build package, and compiler tool.

## 1. Create the translations library

Start in an empty application directory:

```sh
dotnet new install RunicArtifex.Translations.Templates@<VERSION>
dotnet new rax-translations-project --name Example.Translations \
  --catalog app --default-locale en --class-name AppText
cd Example.Translations
dotnet tool restore
dotnet build
cd ..
```

The template writes `translations/rax.json`, `translations/en.ramf2`, package
references, and a project-local `.config/dotnet-tools.json`. Its initial resource
is:

```ramf2
application {
  title = AppText
}
```

The build generates `AppText` and `AppTextCatalog` in `Example.Translations`,
the namespace that follows `--name` unless you pass `--namespace`. Add
`--locales de,fr` to declare more locales, then add a `translations/<locale>.ramf2`
file for each. For a web front end that consumes this project's output, pass
`--emit-esm` to also emit the ESM package at
`obj/Debug/net10.0/translations/app.esm-v5/web-module-manifest-v3.json`.
C# belongs to the bundled source generator and is not a file to copy into the
application. See [build integration](https://github.com/Runic-Artifex/translations/blob/main/packages/dotnet/RunicArtifex.Translations.Build/README.md)
for output selection and nondefault source layouts.

## 2. Print the first message

```sh
dotnet new console --name Example.App --framework net10.0
dotnet add Example.App/Example.App.csproj reference Example.Translations/Example.Translations.csproj
```

Replace `Example.App/Program.cs` with:

```csharp
using Example.Translations;
using RunicArtifex.Translations;

ITranslationManager manager = await AppTextCatalog.CreateManagerAsync();
var text = new AppText(manager);
Console.WriteLine(text.Messages.application_title);
```

```sh
dotnet run --project Example.App/Example.App.csproj
```

The program prints `AppText`. `text.Messages` is the readable C# surface. Each
message is a member named by its flattened key, the same name ESM uses
(`m.application_title()`): a property when the message has no inputs, and a
method with one parameter per input otherwise.

- **Encoded members.** The generated class also keeps the encoded members,
  such as `text.r_6170706c69636174696f6e_r_7469746c65` (each path segment is
  `r_` followed by its UTF-8 bytes in hexadecimal). They are the stable
  machine-facing contract and never change; use them where a name must stay
  fixed across SDK releases, such as in generated code. The readable names
  follow a versioned policy (`AppTextMessages.ReadableNameVersion`). Encoded
  members whose message has a readable member are marked
  `[EditorBrowsable(Never)]`, so completion lists show the readable surface;
  they stay callable.
- **Lookup by name.** Integrations that receive message names at run time,
  such as a command-line text resolver, call
  `snapshot.TryGetKey("application.title", out TranslationKey key)` with the
  dotted path (or the flattened key `application_title`), then
  `snapshot.TryGetPlaceholders(key, out var inputs)` to build the arguments
  for `snapshot.Format`. Prefer the typed members for messages your code knows.
- **Non-identifier names.** An input name or slot ID that is not an ASCII
  identifier, such as `user-name` or `café`, keeps its encoded name for that
  parameter only: a message with `$user-name` is called as
  `text.Messages.profile_badge(r_757365722d6e616d65: "ada")`. A key that is
  reserved by the readable-name policy (for example `ToString`, which C# does
  not reserve) stays encoded-only and reports
  [`RAXTR0069`](diagnostics.md#raxtr0069).
- **Rich content.** A message with markup returns
  `LocalizedTextContent<AppTextSlots.key>`. Bind its link, action and icon
  slots with named arguments, because slots of the same kind share a type:

  ```csharp
  BoundLocalizedTextContent help = text.Messages.checkout_help.Bind(new(
      guide: new InlineLinkBinding(guideUri),
      retry: new InlineActionBinding(Retry)));
  var renderer = new Ramf2InlineRenderer(AppTextCatalog.Ramf2MarkupContract);
  string plain = renderer.ToPlainText(help, new Ramf2PlainTextOptions { AllowActionLabels = true });
  ```

  A wrong binding kind, a missing or misspelled slot, or another message's
  slots are compile errors at the `Bind` argument. The
  [consumer example](https://github.com/Runic-Artifex/translations/tree/main/tests/fixtures/translations/readable-consumer)
  shows link, action, icon and conditional slots.
  A structured message without functional slots is bound with `Bind(new())`.

Change the title in `en.ramf2`, rebuild, and the same
typed property prints the new text. Your application's reference to its own
translations library is an ordinary project reference; all Runic Artifex dependencies
come from packages.

### Edit text while the app runs

Under `dotnet watch` (or a debugger with Hot Reload), saving a text-only edit of
a `.ramf2` or `.mf2` file updates the running application without a restart:

```sh
dotnet watch --project Example.App/Example.App.csproj
```

The source generator rebuilds the catalog, Hot Reload applies the new embedded
data, and every `TranslationManager` (and every manager of a `TranslationContext`) republishes its snapshot:
`SnapshotPublished` is raised with `TranslationSnapshotPublishReason.Refresh`, so
WPF bindings and other views that listen to it show the new text; code that
formats again (`text.Messages.application_title`) reads it as well. This works for
a translations library referenced by the app as well as for a catalog in the app
project. A snapshot that code captured earlier keeps its text. Other locales
that were loaded before are built again from the new data when the app next
switches to them, and only the catalogs whose generated code changed are
reloaded.

The edit can also change the generated markup contract (a new translation, or
a document message whose block structure changed). `XCatalog.Registration`
reads the contract again, so overlays are checked against the new one. A
renderer you link yourself follows it when you link the generated property
through a function:

```csharp
// Follows Hot Reload; Link(AppTextCatalog.Ramf2MarkupContract) keeps the startup contract.
Ramf2MarkupContract contract = Ramf2MarkupContract.Link(() => AppTextCatalog.Ramf2MarkupContract);
```

A text-only edit changes a message's text, its translations or its variants, but
not the caller contract: adding or removing a message, an input or a slot changes
`ContractFingerprint` and the generated API, and `dotnet watch` restarts the app
(`ENC0011` with `--verbose`). Hot Reload is off in release, trimmed and native AOT
builds, where nothing is tracked.

Startup code that cannot await, such as a WPF application that opens its window
with `StartupUri`, can call `AppTextCatalog.CreateManager()` instead: the embedded
catalog is ready without I/O. A WPF application can keep this layout. Its XAML
is checked against the referenced `Example.Translations` catalog when it sets
`RaxTranslationsXamlCatalog` (see the
[RunicArtifex.Translations.Wpf README](../../../packages/dotnet/RunicArtifex.Translations.Wpf/README.md#build-time-checks)).

## 3. Restore and build in CI

Commit both projects, the authoring files, and the generated tool manifest. Keep
`bin/` and `obj/` ignored. From the application directory on a fresh checkout:

```sh
dotnet tool restore --tool-manifest Example.Translations/.config/dotnet-tools.json
dotnet restore Example.App/Example.App.csproj
dotnet build Example.App/Example.App.csproj --configuration Release --no-restore
dotnet run --project Example.App/Example.App.csproj --configuration Release --no-build
```

The build validates the catalog and generates current output. Byte-verification
is useful for intentionally retained generated artifacts; ignored `obj/` output
does not exist before the first build.

## Add translations to an existing project

Install the same template package, then run the item template from that
project's directory:

```sh
dotnet new rax-translations --output . --catalog app \
  --default-locale en --namespace Example.App --class-name AppText
dotnet add package RunicArtifex.Translations --version <VERSION>
dotnet add package RunicArtifex.Translations.Build --version <VERSION>
dotnet build
```

The item template creates authoring files. The build package discovers the
conventional `translations/` directory and generates C# without a tool manifest.
If you also enable JSON or ESM output, install the matching project-local
`RunicArtifex.Translations.Tool` tool and restore it before building. See the
[template guide](https://github.com/Runic-Artifex/translations/blob/main/tools/RunicArtifex.Translations.Templates/README.md)
for template parameters, or the [RAMF2 guide](ramf2.md) for additional locales and
message syntax.

## Troubleshooting

- **The build reports `CS8032` and generates no translation code.** The
  generator runs the .NET 10 translations compiler, so it needs a Roslyn host
  on .NET 10: `dotnet build` with the .NET 10 SDK, or an IDE whose language
  server runs on .NET 10. MSBuild or an IDE on .NET Framework or an older .NET
  cannot load it. See the
  [generator README](https://github.com/Runic-Artifex/translations/blob/main/packages/dotnet/RunicArtifex.Translations.Generator/README.md).
- **The build reports an `RAXTR` diagnostic.** The message names the problem,
  and the diagnostic links to its entry in [Diagnostics](diagnostics.md) for
  the release you use.
