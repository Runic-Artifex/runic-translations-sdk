# Translation compatibility-retention ledger

This ledger records compatibility that remains readable in the current release
without being part of the current authoring or generation contract. It prevents
retained names from being mistaken for supported new output.

## Current markers and retained surface

| Retained item                                                                                  | Reason it remains                                                                                                                           | Current-writer boundary                                                                                                                                                                                                                                          | Exit criteria                                                                                                                                                                                                               |
| ---------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Generic generated-code ABI marker `RuntimeAbiVersion = 1`                                      | Keep the generated C# registration contract stable across the current package family. This is a current marker, not a legacy snapshot path. | The current C# v5 writer emits `RuntimeAbiVersion = 1` and checks it against `TranslationsCompatibility.RuntimeAbiVersion`. It is independent from the RAMF2 execution ABI.                                                                                       | Change only in a coordinated generated-code/runtime ABI revision with a migration note, updated API/generator baselines, and the full packed-consumer and NativeAOT matrix.                                                 |
| RAMF2 execution ABI marker `Ramf2RuntimeAbiVersion = 5` (.NET) and `3` (ESM, packs)               | Identify the current v5 typed evaluator, pack loader, and generated C#/ESM execution contract.                                              | The ESM writer, external packs and the caller contract emit RAMF2 ABI 3. The C# writer emits ABI 5, which embeds each locale in the binary encoding and the message table as DEFLATE data, and requires `EnsureRamf2RuntimeAbi(5)`; for a referenced 0.14 runtime it emits ABI 4 (each locale's JSON as DEFLATE data, a plain message table), and for one before 0.14, which runs only ABI 3, ABI 3 with the JSON embedded as is and code per message. The runtime runs ABI 3, 4 and 5, so catalogs and libraries built with 0.13 or 0.14 keep running on 0.15; the ABI 4 JSON reader stays for them. No current writer emits an older RAMF2 execution ABI; ABI 2 output and markup contract v1 packs are rejected and must be rebuilt.                                                                                     | Change only with a separately versioned execution contract, cross-runtime corpus update, explicit migration, and full package/NativeAOT/ESM consumer evidence.                                                              |
| Text-reference transport version 1 reader                                                      | Keep references stored or sent by 0.6.0-preview.7 and earlier readable.                                                                    | .NET and generated ESM writers emit only transport version 2; the version 1 writers (`TranslationReference.CreateVersion1`, `createTextReference(..., { version: 1 })`) were removed in 0.8. Version 1 is read by `TranslationReference.Parse`, `TranslationReferenceJsonContext`, `decodeTextReference` and `resolveTextReference`; it is translated only with the writer's exact contract fingerprint and otherwise shows its fallback text. | Remove only in a transport version that drops version 1, after a release that documents the end of version 1 reading; stored references then need rewriting by the application.                                          |

The `CompiledTextMessage`, `CompiledTextMessageNode` and
`CompiledTextMessageVariant` constructors that predate the v5 model, and the
`TextPatternFormatter`, `TextMessageSelector` and `TextRelativeTimeFormatter`
classes, became internal in 0.8: no preview-era construction surface is
retained. A hand-built v5 catalog uses `CompiledRamf2Message`,
`CompiledTextMessage.FromRamf2` and `new CompiledTranslationValue(id, pattern, message)`. The current ABI markers are active contract
identity. They do not permit an older
carrier, selector, artifact, or generated web module to be selected by
`rax.json`, a project option, or a release tool. Unknown or mismatched versions
fail explicitly.

## Current contract

All current writers use the single `ramf2-execution-v2` contract: resource syntax
`ramf2-v1`, grammar and normalized AST 5, locale artifact 5, RAMF2 runtime ABI 3
(markup contract v3; v2 is still read, and written for runtimes before 0.15), and ESM ABI 4 under `web-module-manifest-v3`. Both direct `.mf2` and grouped
`.ramf2` authoring feed this same contract; direct `.mf2` is an active supported
representation, not a compatibility format.

## Markup contract v3 (0.15)

Generated output and packs of 0.15 carry markup contract version 3, version 2
without the message entries of the default shape
([spec](../../../specs/translations/ramf2-execution-v2.md#markup-contract-version-3)).
The 0.15 runtimes (.NET and ESM) read versions 2 and 3 and compare them as one
contract, so an application built with 0.15 also loads the v2 packs written for
it. Runtimes before 0.15 read only version 2: write the packs of an application
released with 0.14 or earlier with `pack --contract <its shipped locale
artifact>`, which keeps that release's v2 contract, also when the catalog's
caller fingerprint has not changed since. The v2 reader stays as long as packs
for releases before 0.15 are supported.

## Migration: markup contract v2 (0.6.0-preview.4)

RAMF2 runtime ABI 3 replaces ABI 2 and the exported markup contract moves from
version 1 to version 2. No reader for markup contract v1 is retained. Output and
packs built with 0.6.0-preview.3 or earlier use ABI 2 and must be rebuilt.

- Rebuild generated C# and ESM output with the matching compiler. Generated code
  from an earlier release fails its `EnsureRamf2RuntimeAbi` check, and the Vite
  plugin rejects a manifest with `ramf2RuntimeAbiVersion` 2.
- Every message entry of the contract gains `content` and `skeletons`, so the
  caller fingerprint, the generated C# `CatalogData` and `Registration`, all
  generated ESM files, the web module manifest and every locale artifact change,
  even in projects without documents.
- Rebuild **every** external pack, including packs for inline-only projects.
  Both pack loaders reject a pack whose `markupContract.version` is not 2 with
  `RAXTR0023/markup-contract-version-mismatch`
  (`TranslationPackFailureReason.MarkupContractVersionMismatch`).
- `rax.json` needs no change. Custom contracts may add
  `"placement": "inline"` and integer options; `markup.structure` is reserved.
- `p`, `h`, `ul`, `ol` and `li` are now built-in aliases for the
  [document profile](../../../specs/translations/ramf2-document-profile-v1.md).
  A project alias with one of these names no longer shadows them and reports
  `RAXTR0060`; rename it. Messages that use none of these elements stay inline
  and format as before, but every message contract gains `content` and
  `skeletons` members. The caller fingerprint, the generated `CatalogData` and
  `Registration`, `runtime.js`, `transport.js` and every locale artifact
  therefore change, so the rebuild above also covers projects without documents.

The ledger is reviewed when a release changes the generated contract or package
baseline. It is not a telemetry promise and does not add a separate release gate;
the ordinary full CI and packed-consumer checks provide the evidence for each
removal decision.
