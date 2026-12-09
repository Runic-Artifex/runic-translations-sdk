; Shipped analyzer releases
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

; Release headers must be System.Version values with four components (eng/release/README.md
; "Release versions"): a plain release x.y.z, which every release
; before 1.0 is (0.8.0 is 0.8.0.1000), ends in 1000; x.y.z-preview.N is x.y.z.N and x.y.z-rc.N is
; x.y.z.(500 + N). The older headers 0.6.0.N are the former 0.6.0-preview.N releases. Headers
; then sort in release order.

## Release 0.6.0.1

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
RAXTR0001 | RunicArtifex.Translations | Error | Translation source is unreadable or malformed
RAXTR0002 | RunicArtifex.Translations | Error | Translation inputs are duplicated or ambiguous
RAXTR0003 | RunicArtifex.Translations | Error | Translation project schema is not supported
RAXTR0004 | RunicArtifex.Translations | Error | Locale is invalid or not declared
RAXTR0006 | RunicArtifex.Translations | Error | Catalog ID or generated code name is invalid
RAXTR0009 | RunicArtifex.Translations | Error | Base locale defines no messages
RAXTR0010 | RunicArtifex.Translations | Error | Locale lacks a translation for a base-locale message
RAXTR0011 | RunicArtifex.Translations | Error | Locale defines a message the base locale does not have
RAXTR0012 | RunicArtifex.Translations | Error | Locale fallback is invalid
RAXTR0013 | RunicArtifex.Translations | Error | Locale fallback does not reach the base locale
RAXTR0014 | RunicArtifex.Translations | Error | Message pattern is malformed
RAXTR0016 | RunicArtifex.Translations | Error | Translation changes the message's caller inputs
RAXTR0018 | RunicArtifex.Translations | Error | Generated name collides or is reserved
RAXTR0019 | RunicArtifex.Translations | Error | Project member or source encoding is invalid
RAXTR0021 | RunicArtifex.Translations | Warning | Message has an empty variant
RAXTR0022 | RunicArtifex.Translations | Error | Compiler limit exceeded
RAXTR0024 | RunicArtifex.Translations | Error | Referenced RunicArtifex.Translations runtime ABI is incompatible
RAXTR0031 | RunicArtifex.Translations | Error | Built-in formatter does not support the content locale
RAXTR0041 | RunicArtifex.Translations | Error | MF2 variable or function is invalid
RAXTR0050 | RunicArtifex.Translations | Error | RAMF2 resource syntax is invalid
RAXTR0051 | RunicArtifex.Translations | Error | Message metadata is invalid or unknown
RAXTR0052 | RunicArtifex.Translations | Error | Translation source layout is invalid
RAXTR0054 | RunicArtifex.Translations | Error | Resource is declared more than once or conflicts
RAXTR0060 | RunicArtifex.Translations | Error | Markup contract is invalid
RAXTR0061 | RunicArtifex.Translations | Error | Inline markup is invalid
RAXTR0062 | RunicArtifex.Translations | Error | Markup slot or project markup reference is invalid
RAXTR0065 | RunicArtifex.Translations | Error | Message is not executable in the RAMF2 profile
RAXTR0066 | RunicArtifex.Translations | Error | MF2 syntax error
RAXTR0067 | RunicArtifex.Translations | Error | MF2 data model is invalid

## Release 0.6.0.3

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
RAXTR0068 | RunicArtifex.Translations | Warning | Referenced runtime lacks the readable C# surface
RAXTR0069 | RunicArtifex.Translations | Warning | Readable C# name is reserved or clashes

## Release 0.6.0.4

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
RAXTR0070 | RunicArtifex.Translations | Error | Message content kind is invalid
RAXTR0071 | RunicArtifex.Translations | Warning | Variant uses another variant's document structure
RAXTR0072 | RunicArtifex.Translations | Error | Document element is in an invalid position
RAXTR0073 | RunicArtifex.Translations | Error | Document exceeds a structure limit
RAXTR0074 | RunicArtifex.Translations | Error | Translated document structure does not match the source
RAXTR0076 | RunicArtifex.Translations | Warning | Document block or list is empty
RAXTR0077 | RunicArtifex.Translations | Warning | Document heading skips a level
RAXTR0078 | RunicArtifex.Translations | Warning | Line break between Southeast Asian characters became a space

## Release 0.6.0.5

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|------
RAXTR0080 | RunicArtifex.Translations | Error | Translation XAML declaration is invalid
RAXTR0081 | RunicArtifex.Translations | Error | Translation XAML message key is unknown
RAXTR0082 | RunicArtifex.Translations | Error | Translation XAML inputs do not match
RAXTR0083 | RunicArtifex.Translations | Error | Translation XAML message kind does not match

## Release 0.6.0.7

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|------
RAXTR0084 | RunicArtifex.Translations | Warning | Translation XAML binds several inputs by position
RAXTR0085 | RunicArtifex.Translations | Info | Translation XAML keys under an explicit source are not checked

## Release 0.9.0.1000

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
RAXTR0094 | RunicArtifex.Translations | Warning | Plural key is never selected in its locale
RAXTR0095 | RunicArtifex.Translations | Warning | Plural categories of the locale fall to the catch-all variant
RAXTR0096 | RunicArtifex.Translations | Warning | Translation drops a placeholder the base displays
RAXTR0097 | RunicArtifex.Translations | Warning | Boolean is formatted as text
RAXTR0098 | RunicArtifex.Translations | Warning | Message is longer than its @maxLength
RAXTR0100 | RunicArtifex.Translations | Info | Message is not referenced from C# code
RAXTR0101 | RunicArtifex.Translations | Error | Currency or unit is not in the pinned CLDR data
RAXTR0102 | RunicArtifex.Translations | Error | Run-time currency or unit has no declared set
RAXTR0103 | RunicArtifex.Translations | Error | Override does not match the library catalog
RAXTR0104 | RunicArtifex.Translations | Error | Library catalog to override is not available

## Release 0.14.0.1000

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
RAXTR0107 | RunicArtifex.Translations | Warning | Message overrides command-line framework text through the deprecated second path
