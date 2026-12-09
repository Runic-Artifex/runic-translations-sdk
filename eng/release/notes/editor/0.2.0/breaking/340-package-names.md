- **New package, command and file names.** The deb and rpm package is `rax-translations-editor` (was
  `runic-translations-editor`), the executable on the `PATH` is `RunicArtifex.Translations.Editor` (was <!-- rax-rename: keep -->
  `Runic.Translations.Editor`), the launcher in the `.tar.gz` and Windows zip is `rax-translations-editor` <!-- rax-rename: keep -->
  (`rax-translations-editor.cmd`), the release files are named `rax-translations-editor-<version>-…`, and the macOS
  application is `Runic Artifex Translations Editor.app`. The application ID stays `eu.runicartifex.TranslationsEditor`,
  so the new deb and rpm install the same files as 0.1.0's package without replacing it: remove 0.1.0 first with
  `sudo apt remove runic-translations-editor` or `sudo dnf remove runic-translations-editor`, then install 0.2.0. <!-- rax-rename: keep -->
  ([#340](https://github.com/Runic-Artifex/translations/pull/340))
