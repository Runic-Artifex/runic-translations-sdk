- **npm libraries built with Translations 0.16 or earlier: rebuild them with 0.17**
  (D096.6). The Vite plugin reads a library's catalog from
  `package.json#raxTranslations`, its packed `rax.json` with `*.ramf2` sources
  and a prebuilt manifest in the renamed format. A library built before the
  rename declares its catalog under the former names, <!-- rax-rename: keep -->
  `package.json#runicTranslations` with `runic.json` and `*.rmf2`, so the plugin skips it: <!-- rax-rename: keep -->
  its own prebuilt modules still load, but the application cannot override its
  catalog (`RAXTR0104`) or filter its locales. Rebuild and republish the library
  with Translations 0.17. For a library you cannot rebuild yet, keep its
  former-format catalog as it is and do not list it in `rax.json` `overrides`.
  NuGet packages are not affected: the build reads their former-format catalogs
  with `RAXTR0109` through 1.0.x. Reading npm libraries the same way is planned
  before 1.0 ([#335](https://github.com/Runic-Artifex/translations/issues/335)).
