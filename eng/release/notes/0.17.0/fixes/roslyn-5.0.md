- **The source generator works on .NET SDK 10.0.1xx.** `RunicArtifex.Translations.Build`
  0.16 bundled a generator built against Roslyn 5.9, so the compiler of the
  10.0.1xx SDK band (Roslyn 5.0) skipped it with `CS9057`, and `AppText` and
  `AppTextCatalog` were missing. The generator and its analyzers are now built
  against Roslyn 4.14 and load in every .NET 10 SDK band. A compiler older than
  Roslyn 4.14 fails the build with the new
  [`RAXTR0112`](../../../docs/guides/translations/diagnostics.md#raxtr0112) instead
  of skipping the generator; a project that does not use the generated catalog
  can set `RaxTranslationsSkipCompilerCheck` to `true`.
