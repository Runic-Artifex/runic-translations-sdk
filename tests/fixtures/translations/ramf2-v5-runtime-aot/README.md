# Source-local RAMF2 v5 NativeAOT probe

This fixture links the runtime's v5 behavior and hostile-input tests directly to
the current runtime project. It uses no generated catalog, installed package or
reflection-based serialization; the text-reference cases use the runtime's
source-generated `TranslationReferenceJsonContext`.

The probe is a TUnit test application published with NativeAOT. It links the
`Ramf2RuntimeV5Tests`, `TypedSlotBindingsTests` and `TranslationReferenceTests`
cases and the suite's
`Assert` helpers from `tests/dotnet/RunicArtifex.Translations.Runtime.Tests`, and keeps
that suite's assembly name because the cases use runtime internals.

`bun eng/run.mjs native-aot`, which the CI `RAMF2 NativeAOT / linux-x64` job
runs, publishes and runs the probe for `linux-x64`. To run it by hand from the
SDK root, in the locked development environment:

```sh
dotnet publish tests/fixtures/translations/ramf2-v5-runtime-aot/Probe.csproj \
  -c Release -r linux-x64 -p:TreatWarningsAsErrors=true \
  -o artifacts/ramf2-v5-runtime-aot
artifacts/ramf2-v5-runtime-aot/RunicArtifex.Translations.Runtime.Tests
```

The executable accepts the usual TUnit arguments, for example
`--treenode-filter "/*/*/TypedSlotBindingsTests/*"`. The output directory and
fixture `bin`/`obj` directories are disposable. Use the appropriate supported
.NET runtime identifier on other hosts.
