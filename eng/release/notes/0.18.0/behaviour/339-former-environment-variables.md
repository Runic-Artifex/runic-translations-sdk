- Environment variables of former names are reported, for one minor (D079.25):
  while `RUNIC_TRANSLATIONS_OMIT_SOURCE_DIAGNOSTICS` or <!-- rax-rename: keep -->
  `RUNIC_TRANSLATIONS_LSP_SETTLE_DIAGNOSTICS` is set and its `RAX_*` name is <!-- rax-rename: keep -->
  not, the build fails with [`RAXTR0111`](../../../docs/guides/translations/diagnostics.md#raxtr0111),
  and `rax-translations` fails every translations command with that fault and
  exit code 2 (`lsp` and `serve` stop before they start; `--help`, `--version`
  and `support` still run). 0.17 ignored them silently. Set the new name, or
  run `rax migrate --include-scripts`; a variable set beside its new name is not
  reported ([#339](https://github.com/Runic-Artifex/translations/pull/339)).
