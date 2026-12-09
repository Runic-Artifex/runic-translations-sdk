- **The language server's protocol names follow the rename, and the former ones
  keep working through 1.0.x** (D096.5). The server advertises `experimental.rax`
  and answers the `rax.*` commands, the `rax/*` requests, `rax-library:` documents
  and the `raxConfigurationSync` option. A client built before the rename, such as
  Runic DevKit 0.24, uses the former names, which the server answers as well; <!-- rax-rename: keep -->
  when its initialization options use only the former spelling, the server's
  capabilities, code-action commands and library document URIs use it too. See
  [Names from before the rename](../../../docs/guides/translations/language-server.md#names-from-before-the-rename).
