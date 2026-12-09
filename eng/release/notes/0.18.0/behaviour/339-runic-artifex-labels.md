- Messages and labels that said "Runic" now name the product as Runic Artifex
  Translations (D100), as in Runic Artifex SDK 0.25.0: the build's errors ("The
  Runic Artifex Translations tool exited with code …"), the old-name guards'
  messages, Hosting's exceptions, the Vite plugin's manifest errors and the
  header of the type declarations it writes, the XLIFF import's messages, the
  language server's name (`Runic Artifex RAMF2`), the package descriptions,
  the schema titles and the templates' names. The project errors (`RAXTR0019`,
  `RAXTR0003`) say "Translations project" instead of "Runic project". The
  templates' classification is "Runic Artifex", so `dotnet new list --tag
  Runic` no longer finds them; use `--tag "Runic Artifex"`. Scripts or tests
  that match the former text need the new text
  ([#339](https://github.com/Runic-Artifex/translations/pull/339)).
