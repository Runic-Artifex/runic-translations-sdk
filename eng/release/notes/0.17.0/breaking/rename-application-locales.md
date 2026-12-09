- **Set both spellings of the application's languages while you build on Runic SDK 0.24**
  (the Runic Artifex rename, D096.3). Translations 0.17 fills `RaxApplicationLocales`
  and the `RaxApplicationLocale` items from `rax.json`, which Runic SDK 0.25 reads for
  packaging and the macOS development bundle. Runic SDK 0.24 reads the former spelling: <!-- rax-rename: keep -->
  `RunicApplicationLocales` and `RunicApplicationLocale`. <!-- rax-rename: keep -->
  A project on Translations 0.17 and SDK 0.24 sets both spellings until it moves to
  SDK 0.25, for example <!-- rax-rename: keep -->
  `<RaxApplicationLocales>en;de</RaxApplicationLocales><RunicApplicationLocales>$(RaxApplicationLocales)</RunicApplicationLocales>`; <!-- rax-rename: keep -->
  the old-name guard stays quiet while both are set, and reports the former one
  (`RAXTR0086`) once the new one is missing.
