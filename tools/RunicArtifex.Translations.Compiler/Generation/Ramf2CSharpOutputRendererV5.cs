using System;
using System.Collections.Generic;
using System.Linq;

namespace RunicArtifex.Translations.Compiler.Generation;

// Typed generated-code backend over the selected RAMF2 project carrier.
internal static class Ramf2CSharpOutputRendererV5
{
    // From RAMF2 ABI 4 (ramf2Abi >= 4) the keys are created in one loop from the
    // catalog's message table (GeneratedCatalogSupport.CreateKeys) instead of one initializer per key.
    internal static TranslationGeneratedOutput RenderKeys(Ramf2ProjectV5 project, bool readableSurface = true, int ramf2Abi = Ramf2ProjectV5.CSharpRuntimeAbiVersion)
    {
        bool ramf2Abi4 = ramf2Abi >= 4;
        GenerationWriter writer = StartFile(project);
        string visibility = Visibility(project), className = GenerationSupport.CSharpIdentifier(project.ClassName);
        writer.Line("/// <summary>Stable keys for the " + GenerationSupport.XmlDocumentation(project.Id) + " translation catalog.</summary>");
        writer.Line(visibility + " static partial class " + className + "Keys");
        writer.Line("{"); writer.Indent();
        foreach (Ramf2MessageContractV5 message in Canonical(project))
        {
            writer.Line("/// <summary>Key for <c>" + GenerationSupport.XmlDocumentation(string.Join(".", message.Path)) + "</c>.</summary>");
            if (readableSurface && HasReadable(project, message)) writer.Line(HiddenAttribute);
            if (ramf2Abi4) writer.Line("public static global::RunicArtifex.Translations.TranslationKey " + Member(message) + " => __keys[" + message.Id + "];");
            else writer.Line("public static global::RunicArtifex.Translations.TranslationKey " + Member(message) + " { get; } = new global::RunicArtifex.Translations.TranslationKey(" +
                GenerationSupport.CSharpString(project.Id) + ", " + message.Id + ", " + GenerationSupport.CSharpString(message.Key) + ");");
        }
        if (ramf2Abi4)
        {
            string data = className + "CatalogData";
            writer.Blank();
            writer.Line("// Every canonical message's key by ID, created on first use from the catalog's message table.");
            writer.Line("private static readonly global::RunicArtifex.Translations.TranslationKey[] __keys = global::RunicArtifex.Translations.Generated.GeneratedCatalogSupport.CreateKeys(" +
                GenerationSupport.CSharpString(project.Id) + ", " + data + ".MessageTable, " + data + ".CanonicalMessageCount);");
            writer.Line("internal static global::RunicArtifex.Translations.TranslationKey __Key(int id) => __keys[id];");
        }
        writer.Unindent(); writer.Line("}");
        return Output(TranslationGeneratedOutputKind.CSharpKeys, project.ClassName + ".Keys.g.cs", writer);
    }

    // composition: the referenced runtime has the catalog composition surface (TranslationsCompatibility.CompositionVersion),
    // so the accessors get a constructor over an ITranslationContext and the registration class a Registration.
    // ramf2Abi4: each accessor calls a shared __Format or __FormatContent with its message ID, so its own code is a call,
    // and creates its arguments with the typed GeneratedCatalogSupport.CreateArgument overloads (RAMF2 ABI 4). An accessor
    // with one input calls the shared body for its input type (__Format_string and so on); one with several passes its
    // arguments as a collection expression, a span on the stack (D077.16).
    internal static TranslationGeneratedOutput RenderAccessors(Ramf2ProjectV5 project, bool readableSurface = true, bool composition = true, int ramf2Abi = Ramf2ProjectV5.CSharpRuntimeAbiVersion)
    {
        bool ramf2Abi4 = ramf2Abi >= 4;
        GenerationWriter writer = StartFile(project);
        string visibility = Visibility(project), className = GenerationSupport.CSharpIdentifier(project.ClassName);
        writer.Line("/// <summary>Strongly typed RAMF2 accessors for the " + GenerationSupport.XmlDocumentation(project.Id) + " translation catalog.</summary>");
        writer.Line(visibility + " sealed partial class " + className);
        writer.Line("{"); writer.Indent();
        writer.Line("private readonly global::RunicArtifex.Translations.ITranslationManager __translationManager;"); writer.Blank();
        writer.Line("/// <summary>Creates accessors over a locale manager.</summary>");
        // With the context constructor beside it, a null argument (new XText(null)) keeps choosing this constructor.
        if (composition) writer.Line("[global::System.Runtime.CompilerServices.OverloadResolutionPriority(1)]");
        writer.Line("public " + className + "(global::RunicArtifex.Translations.ITranslationManager manager)");
        writer.Line("{"); writer.Indent();
        writer.Line("__translationManager = manager ?? throw new global::System.ArgumentNullException(nameof(manager));");
        writer.Unindent(); writer.Line("}");
        if (composition)
        {
            writer.Blank();
            writer.Line("/// <summary>Creates accessors over this catalog's manager in a translation context that registers it.</summary>");
            writer.Line("/// <exception cref=\"global::System.Collections.Generic.KeyNotFoundException\">The context does not register the catalog.</exception>");
            writer.Line("public " + className + "(global::RunicArtifex.Translations.ITranslationContext context)");
            writer.Line("{"); writer.Indent();
            writer.Line("__translationManager = (context ?? throw new global::System.ArgumentNullException(nameof(context))).GetManager(" + className + "Catalog.CatalogId);");
            writer.Unindent(); writer.Line("}");
        }
        var documentation = new Ramf2MessageDocumentationV5(project);
        if (ramf2Abi4) WriteFormatHelpers(writer, project);
        foreach (Ramf2MessageContractV5 message in Canonical(project)) WriteAccessor(writer, project, message, readableSurface, documentation, ramf2Abi4);
        WriteReferences(writer, project, documentation, ramf2Abi4);
        writer.Unindent(); writer.Line("}");
        return Output(TranslationGeneratedOutputKind.CSharpAccessors, project.ClassName + ".Accessors.g.cs", writer);
    }

    // ramf2Abi: the RAMF2 ABI the referenced runtime runs, the newest of 5, 4 and 3. From ABI 4 (D072.2) generated C# reads
    // its definitions, keys and external-pack contracts from one message table instead of code per message and embeds each
    // locale's JSON as DEFLATE data (GeneratedCatalogSupport.ReadDeflatedValues), about a tenth of the JSON; ABI 5
    // (D077.16) embeds each locale in the binary encoding (Ramf2GeneratedLocaleBinaryV5, ReadDeflatedBinaryValues) and the
    // message table as DEFLATE data too. ABI 3 embeds the JSON itself and writes code per message.

    internal static TranslationGeneratedOutput RenderCatalogData(Ramf2ProjectV5 project, int ramf2Abi = Ramf2ProjectV5.CSharpRuntimeAbiVersion)
    {
        bool ramf2Abi4 = ramf2Abi >= 4;
        GenerationWriter writer = StartFile(project);
        string className = GenerationSupport.CSharpIdentifier(project.ClassName) + "CatalogData";
        Ramf2V5DefinitionTable table = Ramf2V5DefinitionTable.Create(project);
        writer.Line("internal static class " + className);
        writer.Line("{"); writer.Indent();
        writer.Line("internal const int GeneratedRuntimeAbiVersion = 1;");
        writer.Line("internal const int RequiredRamf2RuntimeAbiVersion = " + ramf2Abi + ";");
        if (ramf2Abi4) writer.Line("internal const int CanonicalMessageCount = " + project.CanonicalMessages.Count + ";");
        writer.Blank();
        writer.Line("internal static global::RunicArtifex.Translations.CompiledTranslationCatalog CreateDefinition()");
        writer.Line("{"); writer.Indent();
        writer.Line("return new global::RunicArtifex.Translations.CompiledTranslationCatalog("); writer.Indent();
        writer.Line(GenerationSupport.CSharpString(project.Id) + ",");
        writer.Line(GenerationSupport.CSharpString(project.DefaultLocale) + ",");
        writer.Line(ramf2Abi4 ? "global::RunicArtifex.Translations.Generated.GeneratedCatalogSupport.ReadDefinitions(MessageTable, CanonicalMessageCount)," : "CreateDefinitions(),");
        WriteLocaleList(writer, project, ramf2Abi);
        writer.Line("global::RunicArtifex.Translations.UnsupportedLocalePolicy." + project.UnsupportedLocale + ",");
        writer.Line("global::RunicArtifex.Translations.MissingTranslationPolicy." + project.MissingKey + ");");
        writer.Unindent(); writer.Unindent(); writer.Line("}"); writer.Blank();
        if (ramf2Abi4) WriteMessageTable(writer, table, deflated: ramf2Abi >= 5);
        else WriteDefinitionChunks(writer, table);
        WriteLocaleData(writer, project, table, ramf2Abi);
        if (ramf2Abi4)
        {
            // RAMF2 ABI 5: markup contract version 3 (D077.16); a runtime of 0.14 reads only version 2.
            byte[] contract = System.Text.Encoding.UTF8.GetBytes(ramf2Abi >= 5 ? project.CompactMarkupContract : project.MarkupContract);
            writer.Line("// The markup contract JSON (" + className.Replace("CatalogData", "Catalog") + ".Ramf2MarkupContract) as DEFLATE data, inflated when it is read.");
            writer.Line("internal static int MarkupContractLength => " + contract.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + ";");
            WriteBytes(writer, "MarkupContractData", Deflate(contract), "internal");
            writer.Blank();
            WritePackContractTable(writer, project, table);
        }
        else WritePackContractFactory(writer, project, table);
        writer.Unindent(); writer.Line("}");
        return Output(TranslationGeneratedOutputKind.CSharpCatalogData, project.ClassName + ".CatalogData.g.cs", writer);
    }

    // runtimeAbiCall: the referenced runtime declares the version rule (TranslationsCompatibility.MinimumRuntimeAbiVersion)
    // and with it EnsureRuntimeAbi, so the base ABI is checked with a call.
    // readableSurface: the readable file is generated beside it, so Registration also creates the readable surface
    // (TranslationCatalogRegistration.CreateReadableMessages, used by the WPF TranslationSource.ForCatalog).
    // overlays: the library catalogs of rax.json "overrides", each compiled with this project's override sources
    // (TranslationCompiler.CompileRamf2OverlayV5); rendered as Overlays, which needs a runtime with CompositionVersion 2.
    // An empty list still renders the property: rax.json declares overrides whose catalogs did not compile.
    internal static TranslationGeneratedOutput RenderRegistration(Ramf2ProjectV5 project, bool composition = true, bool runtimeAbiCall = true, bool readableSurface = true,
        IReadOnlyList<Ramf2ProjectV5>? overlays = null, int ramf2Abi = Ramf2ProjectV5.CSharpRuntimeAbiVersion)
    {
        bool ramf2Abi4 = ramf2Abi >= 4;
        GenerationWriter writer = StartFile(project);
        string visibility = Visibility(project), className = GenerationSupport.CSharpIdentifier(project.ClassName);
        writer.Line("/// <summary>Reflection-free registration for the " + GenerationSupport.XmlDocumentation(project.Id) + " catalog.</summary>");
        writer.Line(visibility + " static class " + className + "Catalog");
        writer.Line("{"); writer.Indent();
        writer.Line("public const string CatalogId = " + GenerationSupport.CSharpString(project.Id) + ";");
        writer.Line("public const string DefaultLocale = " + GenerationSupport.CSharpString(project.DefaultLocale) + ";");
        writer.Line("public const string ContractFingerprint = " + GenerationSupport.CSharpString(project.CallerFingerprint) + ";");
        // Properties, not constants: a text-only edit changes them, and .NET Hot Reload can update a property body but
        // not a constant's value (ENC0011), so a constant would force a restart for every catalog edit.
        writer.Line("public static string SourceHash => " + GenerationSupport.CSharpString(project.SourceHash) + ";");
        // RAMF2 ABI 4: the contract's JSON is DEFLATE data in CatalogData (a few kilobytes, mostly default entries) instead of a
        // UTF-16 literal, which Registration's contract lambda keeps in every trimmed or NativeAOT executable (sdk#1109).
        if (ramf2Abi4) writer.Line("public static string Ramf2MarkupContract => global::RunicArtifex.Translations.Generated.GeneratedCatalogSupport.ReadDeflatedText(" +
            className + "CatalogData.MarkupContractData, " + className + "CatalogData.MarkupContractLength);");
        else writer.Line("public static string Ramf2MarkupContract => " + GenerationSupport.CSharpString(project.MarkupContract) + ";");
        writer.Line("public const string Ramf2Profile = " + GenerationSupport.CSharpString(Ramf2ProjectV5.Profile) + ";");
        writer.Line("public const int RuntimeAbiVersion = 1;");
        writer.Line("public const int Ramf2RuntimeAbiVersion = " + ramf2Abi + ";");
        writer.Line("public const int MessageGrammarVersion = 5;");
        writer.Line("public const int GeneratedNameVersion = 1;");
        writer.Line("public const int GeneratorVersion = 1;"); writer.Blank();
        writer.Line("/// <summary>The declared locales in ordinal order.</summary>");
        writer.Line("public static global::System.Collections.Generic.IReadOnlyList<string> SupportedLocales { get; } = global::System.Array.AsReadOnly(new string[] { "
            + string.Join(", ", project.Locales.Select(item => item.Tag).OrderBy(item => item, StringComparer.Ordinal).Select(GenerationSupport.CSharpString)) + " });"); writer.Blank();
        writer.Line("/// <summary>Chooses the declared locale for an ordered preference list with CLDR likely subtags, or <see cref=\"DefaultLocale\"/>; see <see cref=\"global::RunicArtifex.Translations.LocaleNegotiation\"/>.</summary>");
        writer.Line("public static string ResolveLocale(global::System.Collections.Generic.IEnumerable<string> preferredLocales) =>"); writer.Indent();
        writer.Line("global::RunicArtifex.Translations.LocaleNegotiation.Negotiate(preferredLocales, SupportedLocales, DefaultLocale);"); writer.Unindent(); writer.Blank();
        if (composition)
        {
            writer.Line("/// <summary>Describes this catalog to a translation context: its ID, contract and provider factory.</summary>");
            writer.Line("public static global::RunicArtifex.Translations.TranslationCatalogRegistration Registration { get; } = new global::RunicArtifex.Translations.TranslationCatalogRegistration(");
            // The contract through a lambda: Hot Reload changes the property, but never re-runs this static initializer.
            writer.Indent();
            if (readableSurface && Ramf2ReadableNamesV1.SupportsClassName(project.ClassName))
            {
                string text = "global::" + string.Join(".", project.CodeNamespace.Split('.').Select(Verbatim)) + "." + Verbatim(project.ClassName);
                writer.Line("CatalogId, DefaultLocale, ContractFingerprint, static () => Ramf2MarkupContract, CreateProvider,");
                writer.Line("static manager => new " + text + "(manager).Messages);");
            }
            else writer.Line("CatalogId, DefaultLocale, ContractFingerprint, static () => Ramf2MarkupContract, CreateProvider);");
            writer.Unindent();
            writer.Blank();
            if (overlays is not null) RenderOverlays(writer, overlays, compactContract: ramf2Abi >= 5);
        }
        writer.Line("public static global::RunicArtifex.Translations.ITranslationProvider CreateProvider("); writer.Indent();
        writer.Line("global::RunicArtifex.Translations.ITextValueFormatter? valueFormatter = null,");
        writer.Line("global::RunicArtifex.Translations.ITranslationSnapshotFactory? snapshotFactory = null,");
        writer.Line("global::RunicArtifex.Translations.TranslationOptions? options = null)"); writer.Unindent();
        writer.Line("{"); writer.Indent();
        // A runtime with the version rule checks the base ABI with a call, against the runtime that is loaded; the
        // constant comparison of earlier releases is folded at compile time and never fails.
        if (runtimeAbiCall) writer.Line("global::RunicArtifex.Translations.Generated.TranslationsCompatibility.EnsureRuntimeAbi(1);");
        else
        {
            writer.Line("if (global::RunicArtifex.Translations.Generated.TranslationsCompatibility.RuntimeAbiVersion != 1)"); writer.Indent();
            writer.Line("throw new global::System.InvalidOperationException(\"RAXTR0024: Generated translation code is incompatible with the referenced runtime ABI.\");"); writer.Unindent();
        }
        writer.Line("global::RunicArtifex.Translations.Generated.TranslationsCompatibility.EnsureRamf2RuntimeAbi(" + ramf2Abi + ");");
        // runtime.bidiIsolation: a runtime with the composition surface (0.9.0 and later) also has WithBidiIsolation, whose
        // catalogs decide per locale by default.
        string bidi = !composition ? "" : project.BidiIsolation switch
        {
            TranslationBidiIsolation.On => ".WithBidiIsolation(true)",
            TranslationBidiIsolation.Off => ".WithBidiIsolation(false)",
            _ => "",
        };
        writer.Line("return new global::RunicArtifex.Translations.CompiledTranslationProvider(" + className + "CatalogData.CreateDefinition()" + bidi + ".WithOptions(options), valueFormatter, snapshotFactory);");
        writer.Unindent(); writer.Line("}"); writer.Blank();
        writer.Line("public static async global::System.Threading.Tasks.ValueTask<global::RunicArtifex.Translations.ITranslationManager> CreateManagerAsync("); writer.Indent();
        writer.Line("string? initialLocale = null,");
        writer.Line("global::RunicArtifex.Translations.ITextValueFormatter? valueFormatter = null,");
        writer.Line("global::RunicArtifex.Translations.ITranslationSnapshotFactory? snapshotFactory = null,");
        writer.Line("global::System.Threading.CancellationToken cancellationToken = default,");
        writer.Line("global::RunicArtifex.Translations.TranslationOptions? options = null)"); writer.Unindent();
        writer.Line("{"); writer.Indent();
        writer.Line("global::RunicArtifex.Translations.ITranslationProvider provider = CreateProvider(valueFormatter, snapshotFactory, options);");
        writer.Line("global::RunicArtifex.Translations.ITranslationSnapshot snapshot = await provider.GetSnapshotAsync(initialLocale ?? DefaultLocale, cancellationToken).ConfigureAwait(false);");
        writer.Line("return new global::RunicArtifex.Translations.TranslationManager(provider, snapshot);");
        writer.Unindent(); writer.Line("}"); writer.Blank();
        writer.Line("/// <summary>Creates a manager in the declared locale that best matches an ordered preference list (<see cref=\"ResolveLocale\"/>).</summary>");
        writer.Line("public static global::System.Threading.Tasks.ValueTask<global::RunicArtifex.Translations.ITranslationManager> CreateManagerFromPreferencesAsync("); writer.Indent();
        writer.Line("global::System.Collections.Generic.IEnumerable<string> preferredLocales,");
        writer.Line("global::RunicArtifex.Translations.ITextValueFormatter? valueFormatter = null,");
        writer.Line("global::RunicArtifex.Translations.ITranslationSnapshotFactory? snapshotFactory = null,");
        writer.Line("global::System.Threading.CancellationToken cancellationToken = default,");
        writer.Line("global::RunicArtifex.Translations.TranslationOptions? options = null) =>"); writer.Unindent(); writer.Indent();
        writer.Line("CreateManagerAsync(ResolveLocale(preferredLocales), valueFormatter, snapshotFactory, cancellationToken, options);"); writer.Unindent(); writer.Blank();
        // The embedded catalog composes its snapshot without I/O, so startup code that cannot await
        // (a WPF StartupUri application, a constructor) can install the manager before views load.
        writer.Line("/// <summary>Creates a manager for the embedded catalog without awaiting, for startup code that must set it before views load.</summary>");
        writer.Line("public static global::RunicArtifex.Translations.ITranslationManager CreateManager("); writer.Indent();
        writer.Line("string? initialLocale = null,");
        writer.Line("global::RunicArtifex.Translations.ITextValueFormatter? valueFormatter = null,");
        writer.Line("global::RunicArtifex.Translations.TranslationOptions? options = null)"); writer.Unindent();
        writer.Line("{"); writer.Indent();
        writer.Line("global::RunicArtifex.Translations.ITranslationProvider provider = CreateProvider(valueFormatter, null, options);");
        writer.Line("global::RunicArtifex.Translations.ITranslationSnapshot snapshot = provider.GetSnapshotAsync(initialLocale ?? DefaultLocale).AsTask().GetAwaiter().GetResult();");
        writer.Line("return new global::RunicArtifex.Translations.TranslationManager(provider, snapshot);");
        writer.Unindent(); writer.Line("}"); writer.Blank();
        writer.Line("/// <summary>Creates a manager without awaiting, in the declared locale that best matches an ordered preference list (<see cref=\"ResolveLocale\"/>).</summary>");
        writer.Line("public static global::RunicArtifex.Translations.ITranslationManager CreateManagerFromPreferences("); writer.Indent();
        writer.Line("global::System.Collections.Generic.IEnumerable<string> preferredLocales,");
        writer.Line("global::RunicArtifex.Translations.ITextValueFormatter? valueFormatter = null,");
        writer.Line("global::RunicArtifex.Translations.TranslationOptions? options = null) =>"); writer.Unindent(); writer.Indent();
        writer.Line("CreateManager(ResolveLocale(preferredLocales), valueFormatter, options);"); writer.Unindent(); writer.Blank();
        writer.Line("public static global::RunicArtifex.Translations.TranslationPackContract CreateExternalPackContract(string locale) => " + className + "CatalogData.CreateExternalPackContract(locale);"); writer.Blank();
        writer.Line("public static global::RunicArtifex.Translations.ITranslationProvider CreateExternalProvider("); writer.Indent();
        writer.Line("global::RunicArtifex.Translations.IExternalTranslationSource externalSource,");
        writer.Line("global::RunicArtifex.Translations.TranslationOptions? options = null,");
        writer.Line("global::RunicArtifex.Translations.ITextValueFormatter? valueFormatter = null,");
        writer.Line("global::RunicArtifex.Translations.TranslationPackLimits? limits = null,");
        writer.Line("global::RunicArtifex.Translations.TranslationPackIntegrityVerifier? integrityVerifier = null)"); writer.Unindent();
        writer.Line("{"); writer.Indent();
        writer.Line("global::RunicArtifex.Translations.Generated.TranslationsCompatibility.EnsureRamf2RuntimeAbi(" + ramf2Abi + ");");
        writer.Line("var factory = new global::RunicArtifex.Translations.ExternalTranslationSnapshotFactory(externalSource, CatalogId, ContractFingerprint, CreateExternalPackContract, limits, integrityVerifier);");
        writer.Line("return CreateProvider(valueFormatter, factory, options);");
        writer.Unindent(); writer.Line("}"); writer.Blank();
        writer.Line("public static async global::System.Threading.Tasks.ValueTask<global::RunicArtifex.Translations.ITranslationManager> CreateExternalManagerAsync("); writer.Indent();
        writer.Line("global::RunicArtifex.Translations.IExternalTranslationSource externalSource,");
        writer.Line("string? initialLocale = null,");
        writer.Line("global::RunicArtifex.Translations.TranslationOptions? options = null,");
        writer.Line("global::RunicArtifex.Translations.ITextValueFormatter? valueFormatter = null,");
        writer.Line("global::RunicArtifex.Translations.TranslationPackLimits? limits = null,");
        writer.Line("global::RunicArtifex.Translations.TranslationPackIntegrityVerifier? integrityVerifier = null,");
        writer.Line("global::System.Threading.CancellationToken cancellationToken = default)"); writer.Unindent();
        writer.Line("{"); writer.Indent();
        writer.Line("global::RunicArtifex.Translations.ITranslationProvider provider = CreateExternalProvider(externalSource, options, valueFormatter, limits, integrityVerifier);");
        writer.Line("global::RunicArtifex.Translations.ITranslationSnapshot snapshot = await provider.GetSnapshotAsync(initialLocale ?? DefaultLocale, cancellationToken).ConfigureAwait(false);");
        writer.Line("return new global::RunicArtifex.Translations.TranslationManager(provider, snapshot);");
        writer.Unindent(); writer.Line("}"); writer.Blank();
        writer.Line("public static global::System.Threading.Tasks.ValueTask<global::RunicArtifex.Translations.VerifiedExternalTranslationPack?> LoadExternalPackAsync("); writer.Indent();
        writer.Line("global::RunicArtifex.Translations.IExternalTranslationSource source, string locale,");
        writer.Line("global::RunicArtifex.Translations.TranslationPackLimits? limits = null,");
        writer.Line("global::RunicArtifex.Translations.TranslationPackIntegrityVerifier? integrityVerifier = null,");
        writer.Line("global::System.Threading.CancellationToken cancellationToken = default)"); writer.Unindent();
        writer.Line("{"); writer.Indent();
        writer.Line("global::RunicArtifex.Translations.Generated.TranslationsCompatibility.EnsureRamf2RuntimeAbi(" + ramf2Abi + ");");
        writer.Line("return global::RunicArtifex.Translations.TranslationPackLoader.LoadAsync(source, CreateExternalPackContract(locale), limits, integrityVerifier, cancellationToken);");
        writer.Unindent(); writer.Line("}");
        writer.Unindent(); writer.Line("}");
        return Output(TranslationGeneratedOutputKind.CSharpRegistration, project.ClassName + ".Registration.g.cs", writer);
    }

    // rax.json "overrides": one compiled overlay per library catalog. Each locale's overlay pack (a locale artifact v5 with
    // only the overridden messages) is a UTF-8 literal, so loading it is a parse without I/O or allocation of the data.
    private static void RenderOverlays(GenerationWriter writer, IReadOnlyList<Ramf2ProjectV5> overlays, bool compactContract)
    {
        writer.Line("/// <summary>");
        writer.Line("/// The overrides of library catalogs that rax.json declares in <c>overrides</c>, compiled from translations/overrides:");
        if (overlays.Count != 0)
            writer.Line("/// one overlay per catalog (" + string.Join(", ", overlays.Select(overlay => "<c>" + GenerationSupport.XmlDocumentation(overlay.Id) + "</c>")) + ").");
        writer.Line("/// Attach them to the context that registers those catalogs, with <c>TranslationContextBuilder.AddOverlays</c> or Hosting's <c>AddOverlays</c>.");
        writer.Line("/// </summary>");
        writer.Line("public static global::System.Collections.Generic.IReadOnlyList<global::RunicArtifex.Translations.TranslationOverlay> Overlays { get; } = global::System.Array.AsReadOnly(new global::RunicArtifex.Translations.TranslationOverlay[]");
        writer.Line("{"); writer.Indent();
        foreach (Ramf2ProjectV5 overlay in overlays)
        {
            // Each added locale names the fallback the compiler validated it against, so the runtime follows the same chain.
            string added = overlay.OverlayAddedLocales.Count == 0 ? "null" : "new global::RunicArtifex.Translations.TranslationOverlayLocale[] { " +
                string.Join(", ", overlay.OverlayAddedLocales.Select(locale => "new global::RunicArtifex.Translations.TranslationOverlayLocale(" + GenerationSupport.CSharpString(locale) +
                    ", " + GenerationSupport.CSharpString(overlay.Locales.First(item => string.Equals(item.Tag, locale, StringComparison.Ordinal)).FallbackTag ?? overlay.DefaultLocale) + ")")) + " }";
            writer.Line("global::RunicArtifex.Translations.TranslationOverlay.FromCompiled(" + GenerationSupport.CSharpString(overlay.Id) + ", " + added + ", static locale => locale switch");
            writer.Line("{"); writer.Indent();
            foreach (string locale in overlay.OverlayKeys.Keys.OrderBy(locale => locale, StringComparer.Ordinal))
                writer.Line(GenerationSupport.CSharpString(locale) + " => " + GenerationSupport.CSharpString(Ramf2LocaleArtifactV5.RenderOverlay(overlay, locale, compactContract).Text) + "u8,");
            writer.Line("_ => default,");
            writer.Unindent(); writer.Line("}),");
        }
        writer.Unindent(); writer.Line("});");
        writer.Blank();
    }

    // The readable surface (readable-name policy 1) forwards to the encoded accessors, so there is
    // one formatting path. Every user-derived identifier is '@'-prefixed, types are global::-qualified
    // and members this.-qualified, so no key, input or slot name can capture another reference.
    internal static TranslationGeneratedOutput RenderReadable(Ramf2ProjectV5 project)
    {
        GenerationWriter writer = StartFile(project);
        string visibility = Visibility(project);
        string ns = "global::" + string.Join(".", project.CodeNamespace.Split('.').Select(Verbatim)) + ".";
        string className = Verbatim(project.ClassName);
        string messages = Verbatim(Ramf2ReadableNamesV1.MessagesTypeName(project.ClassName));
        string slots = Verbatim(Ramf2ReadableNamesV1.SlotsTypeName(project.ClassName));
        var readable = new List<Ramf2ReadableMessageV1>();
        var documentation = new Ramf2MessageDocumentationV5(project);
        foreach (Ramf2MessageContractV5 message in Canonical(project))
            if (Ramf2ReadableNamesV1.TryCreate(project.ClassName, message, out Ramf2ReadableMessageV1? names, out _)) readable.Add(names!);

        writer.Line(visibility + " sealed partial class " + className);
        writer.Line("{"); writer.Indent();
        writer.Line("private " + ns + messages + "? __readable;"); writer.Blank();
        writer.Line("/// <summary>Readable accessors for the " + GenerationSupport.XmlDocumentation(project.Id) + " translation catalog.</summary>");
        writer.Line("public " + ns + messages + " Messages => this.__readable ??= new " + ns + messages + "(this);");
        writer.Unindent(); writer.Line("}"); writer.Blank();

        writer.Line("/// <summary>Readable accessors for the " + GenerationSupport.XmlDocumentation(project.Id) + " translation catalog. Each member forwards to its encoded accessor.</summary>");
        writer.Line(visibility + " sealed class " + messages + " : global::RunicArtifex.Translations.IReadableMessages");
        writer.Line("{"); writer.Indent();
        writer.Line("/// <summary>The readable C# name policy version of this surface.</summary>");
        writer.Line("public const int ReadableNameVersion = " + Ramf2ReadableNamesV1.Version + ";");
        writer.Line("int global::RunicArtifex.Translations.IReadableMessages.ReadableNameVersion => ReadableNameVersion;");
        writer.Line("private readonly " + ns + className + " __text;"); writer.Blank();
        writer.Line("internal " + messages + "(" + ns + className + " text) => this.__text = text;");
        foreach (Ramf2ReadableMessageV1 message in readable)
        {
            Ramf2MessageContractV5 contract = message.Contract;
            string result = contract.Content == Ramf2DocumentProfileV5.Document
                ? "global::RunicArtifex.Translations.LocalizedDocumentContent<" + ns + slots + "." + Verbatim(message.Member) + ">"
                : contract.Structured
                    ? "global::RunicArtifex.Translations.LocalizedTextContent<" + ns + slots + "." + Verbatim(message.Member) + ">"
                    : "string";
            string encoded = "this.__text." + Member(contract);
            if (contract.Inputs.Count != 0)
            {
                var arguments = new List<string>(contract.Inputs.Count);
                for (int index = 0; index < contract.Inputs.Count; index++)
                    arguments.Add(Ramf2GeneratedNamesV1.Identifier(contract.Inputs[index].Name) + ": " + Verbatim(message.Inputs[index].Identifier));
                encoded += "(" + string.Join(", ", arguments) + ")";
            }
            string body = contract.Structured ? "new(" + encoded + ")" : encoded;
            writer.Blank();
            WriteSummary(writer, contract, documentation);
            if (contract.Inputs.Count == 0)
                writer.Line("public " + result + " " + Verbatim(message.Member) + " => " + body + ";");
            else
            {
                var parameters = new List<string>(contract.Inputs.Count);
                for (int index = 0; index < contract.Inputs.Count; index++)
                {
                    parameters.Add(ParameterType(contract.Inputs[index].Type) + " " + Verbatim(message.Inputs[index].Identifier));
                    WriteParameter(writer, contract, message.Inputs[index].Identifier, contract.Inputs[index].Name, documentation);
                }
                writer.Line("public " + result + " " + Verbatim(message.Member) + "(" + string.Join(", ", parameters) + ") =>"); writer.Indent();
                writer.Line(body + ";"); writer.Unindent();
            }
        }
        writer.Unindent(); writer.Line("}"); writer.Blank();

        writer.Line("/// <summary>Typed slot bindings for the structured messages of the " + GenerationSupport.XmlDocumentation(project.Id) + " translation catalog.</summary>");
        writer.Line(visibility + " static class " + slots);
        writer.Line("{"); writer.Indent();
        bool first = true;
        foreach (Ramf2ReadableMessageV1 message in readable.Where(static item => item.Contract.Structured))
        {
            if (!first) writer.Blank();
            first = false;
            string type = Verbatim(message.Member), self = ns + slots + "." + type;
            string contract = "global::RunicArtifex.Translations.IRamf2SlotBindings<" + self + ">";
            writer.Line("/// <summary>Slot bindings for <c>" + GenerationSupport.XmlDocumentation(string.Join(".", message.Contract.Path)) + "</c>.</summary>");
            writer.Line("public sealed class " + type + " : " + contract);
            writer.Line("{"); writer.Indent();
            if (message.Slots.Count != 0)
            {
                var parameters = message.Slots.Select(slot => SlotType(message.Contract.Slots[slot.Source].Kind) + " " + Verbatim(slot.Identifier));
                writer.Line("/// <summary>Binds every slot. Use named arguments: slots of the same kind share a type.</summary>");
                foreach (Ramf2ReadableNameV1 slot in message.Slots)
                    writer.Line("/// <param name=\"" + slot.Identifier + "\">Binding for slot <c>" + GenerationSupport.XmlDocumentation(slot.Source) + "</c>.</param>");
                writer.Line("public " + type + "(" + string.Join(", ", parameters) + ")");
                writer.Line("{"); writer.Indent();
                foreach (Ramf2ReadableNameV1 slot in message.Slots)
                    writer.Line("this." + Verbatim(slot.Identifier) + " = " + Verbatim(slot.Identifier) + " ?? throw new global::System.ArgumentNullException(" + GenerationSupport.CSharpString(slot.Identifier) + ");");
                writer.Unindent(); writer.Line("}");
                foreach (Ramf2ReadableNameV1 slot in message.Slots)
                {
                    writer.Line("/// <summary>Binding for slot <c>" + GenerationSupport.XmlDocumentation(slot.Source) + "</c>.</summary>");
                    writer.Line("public " + SlotType(message.Contract.Slots[slot.Source].Kind) + " " + Verbatim(slot.Identifier) + " { get; }");
                }
            }
            writer.Line("static string " + contract + ".MessageKey => " + GenerationSupport.CSharpString(message.Contract.Key) + ";");
            writer.Line("void " + contract + ".CopyTo(global::System.Collections.Generic.IDictionary<string, global::RunicArtifex.Translations.MarkupBinding> __destination)");
            writer.Line("{"); writer.Indent();
            foreach (Ramf2ReadableNameV1 slot in message.Slots)
                writer.Line("__destination.Add(" + GenerationSupport.CSharpString(slot.Source) + ", this." + Verbatim(slot.Identifier) + ");");
            writer.Unindent(); writer.Line("}");
            writer.Unindent(); writer.Line("}");
        }
        writer.Unindent(); writer.Line("}");
        return Output(TranslationGeneratedOutputKind.CSharpReadable, project.ClassName + ".Readable.g.cs", writer);
    }

    private const string HiddenAttribute = "[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]";
    private static bool HasReadable(Ramf2ProjectV5 project, Ramf2MessageContractV5 message) =>
        Ramf2ReadableNamesV1.SupportsClassName(project.ClassName) && Ramf2ReadableNamesV1.TryCreate(project.ClassName, message, out _, out _);
    private static string Verbatim(string identifier) => "@" + identifier;
    private static string SlotType(string kind) => kind switch
    {
        "rax:link" => "global::RunicArtifex.Translations.InlineLinkBinding",
        "rax:action" => "global::RunicArtifex.Translations.InlineActionBinding",
        "rax:icon" => "global::RunicArtifex.Translations.InlineIconBinding",
        _ => throw new InvalidOperationException("Unknown functional slot kind '" + kind + "'."),
    };

    // The bodies every accessor shares (RAMF2 ABI 4). Not inlined, so each accessor stays a call with its message ID;
    // only the helpers the catalog's messages use are written.
    private static void WriteFormatHelpers(GenerationWriter writer, Ramf2ProjectV5 project)
    {
        string keys = GenerationSupport.CSharpIdentifier(project.ClassName) + "Keys";
        Ramf2MessageContractV5[] messages = Canonical(project);
        const string NoInlining = "[global::System.Runtime.CompilerServices.MethodImpl(global::System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]";
        const string Arguments = "global::System.ReadOnlySpan<global::RunicArtifex.Translations.TextArgument> arguments";
        if (messages.Any(message => !UsesContent(message)))
        {
            writer.Blank();
            writer.Line("// Formats message <id> of the current snapshot: the shared body of the plain-text accessors below.");
            writer.Line(NoInlining);
            writer.Line("private string __Format(int id, " + Arguments + ") =>"); writer.Indent();
            writer.Line("__translationManager.Current.Format(" + keys + ".__Key(id), arguments);"); writer.Unindent();
        }
        if (messages.Any(UsesContent))
        {
            writer.Blank();
            writer.Line("// Formats message <id> of the current snapshot as content: the shared body of the markup and document accessors below.");
            writer.Line(NoInlining);
            writer.Line("private global::RunicArtifex.Translations.LocalizedTextContent __FormatContent(int id, " + Arguments + ") =>"); writer.Indent();
            writer.Line("__translationManager.Current.FormatContent(" + keys + ".__Key(id), arguments);"); writer.Unindent();
        }
        // One body per format and input type for the accessors with one input (D077.16): an accessor is then a call with
        // its message ID and input name, which inlines at the call site, instead of its own method that builds the
        // argument. The argument is a collection expression, so the span lives on the stack: no array per call.
        foreach ((bool content, string type) in messages.Where(message => message.Inputs.Count == 1)
            .Select(message => (UsesContent(message), message.Inputs[0].Type)).Distinct()
            .OrderBy(item => item.Item1).ThenBy(item => item.Item2, StringComparer.Ordinal))
        {
            string result = content ? "global::RunicArtifex.Translations.LocalizedTextContent" : "string", format = content ? "__FormatContent" : "__Format";
            writer.Blank();
            writer.Line("// Formats message <id> with one " + type + " input: the shared body of the accessors below with that input.");
            writer.Line(NoInlining);
            writer.Line("private " + result + " " + OneInputHelper(content, type) + "(int id, string name, " + ParameterType(type) + " value) =>"); writer.Indent();
            writer.Line(format + "(id, [global::RunicArtifex.Translations.Generated.GeneratedCatalogSupport.CreateArgument(name, value)]);"); writer.Unindent();
        }
    }

    private static string OneInputHelper(bool content, string type) => (content ? "__FormatContent_" : "__Format_") + type;

    private static bool UsesContent(Ramf2MessageContractV5 message) => message.Structured || message.Content == Ramf2DocumentProfileV5.Document;

    private static void WriteAccessor(GenerationWriter writer, Ramf2ProjectV5 project, Ramf2MessageContractV5 message, bool readableSurface, Ramf2MessageDocumentationV5 documentation,
        bool ramf2Abi4)
    {
        bool document = message.Content == Ramf2DocumentProfileV5.Document;
        string member = Member(message), result = document ? "global::RunicArtifex.Translations.LocalizedDocumentContent"
            : message.Structured ? "global::RunicArtifex.Translations.LocalizedTextContent" : "string";
        string format = message.Structured || document ? "FormatContent" : "Format";
        // Document messages wrap the formatted node stream; the renderer checks it against the locked skeletons.
        string open = document ? "new global::RunicArtifex.Translations.LocalizedDocumentContent(" : string.Empty, close = document ? ")" : string.Empty;
        // Encoded members stay callable but leave completion lists to the readable surface when it has the message.
        bool hidden = readableSurface && HasReadable(project, message);
        writer.Blank();
        WriteSummary(writer, message, documentation);
        if (hidden) writer.Line(HiddenAttribute);
        if (ramf2Abi4)
        {
            string call = open + "__" + format + "(" + message.Id + ", ";
            if (message.Inputs.Count == 0) writer.Line("public " + result + " " + member + " => " + call + "default)" + close + ";");
            else
            {
                var parameters = new List<string>(message.Inputs.Count);
                foreach (Ramf2InputV5 input in message.Inputs) parameters.Add(ParameterType(input.Type) + " " + Ramf2GeneratedNamesV1.Identifier(input.Name));
                string signature = "public " + result + " " + member + "(" + string.Join(", ", parameters) + ") => ";
                if (message.Inputs.Count == 1)
                {
                    Ramf2InputV5 input = message.Inputs[0];
                    writer.Line(signature + open + OneInputHelper(message.Structured || document, input.Type) + "(" + message.Id + ", " +
                        GenerationSupport.CSharpString(input.Name) + ", " + Ramf2GeneratedNamesV1.Identifier(input.Name) + ")" + close + ";");
                }
                else
                {
                    // A collection expression: the arguments are a span on the stack, not an array per call.
                    writer.Line(signature + call + "[");
                    writer.Indent();
                    foreach (Ramf2InputV5 input in message.Inputs)
                        writer.Line(TypedArgument(input.Name, Ramf2GeneratedNamesV1.Identifier(input.Name)) + ",");
                    writer.Unindent(); writer.Line("])" + close + ";");
                }
            }
            if (readableSurface) writer.Line(HiddenAttribute);
            writer.Line("public " + result + " r_args_" + member + "(global::System.ReadOnlySpan<global::RunicArtifex.Translations.TextArgument> arguments) => " + call + "arguments)" + close + ";");
            return;
        }
        if (message.Inputs.Count == 0)
            writer.Line("public " + result + " " + member + " => " + open + "__translationManager.Current." + format + "(" + Key(project, message) + ", global::System.ReadOnlySpan<global::RunicArtifex.Translations.TextArgument>.Empty)" + close + ";");
        else
        {
            var parameters = new List<string>(message.Inputs.Count);
            foreach (Ramf2InputV5 input in message.Inputs) parameters.Add(ParameterType(input.Type) + " " + Ramf2GeneratedNamesV1.Identifier(input.Name));
            writer.Line("public " + result + " " + member + "(" + string.Join(", ", parameters) + ")");
            writer.Line("{"); writer.Indent();
            writer.Line("return " + open + "__translationManager.Current." + format + "(" + Key(project, message) + ", new global::RunicArtifex.Translations.TextArgument[]");
            writer.Line("{"); writer.Indent();
            foreach (Ramf2InputV5 input in message.Inputs)
            {
                string parameter = Ramf2GeneratedNamesV1.Identifier(input.Name);
                writer.Line("global::RunicArtifex.Translations.Generated.GeneratedCatalogSupport.CreateArgument(" + GenerationSupport.CSharpString(input.Name) + ", new global::RunicArtifex.Translations.TextArgument(\"_\", " + parameter + ")),");
            }
            writer.Unindent(); writer.Line("})" + close + ";");
            writer.Unindent(); writer.Line("}");
        }
        // Always retain a span-shaped escape hatch. It keeps the generated API
        // usable if a future C# surface cannot faithfully model a caller name.
        // Beside the readable surface it also leaves completion lists.
        if (readableSurface) writer.Line(HiddenAttribute);
        writer.Line("public " + result + " r_args_" + member + "(global::System.ReadOnlySpan<global::RunicArtifex.Translations.TextArgument> arguments) => " + open + "__translationManager.Current." + format + "(" + Key(project, message) + ", arguments)" + close + ";");
    }

    // "base text — description" as the summary, so hovering a member shows what the message says; the key stays in remarks.
    private static void WriteSummary(GenerationWriter writer, Ramf2MessageContractV5 message, Ramf2MessageDocumentationV5 documentation)
    {
        string formats = "Formats <c>" + GenerationSupport.XmlDocumentation(string.Join(".", message.Path)) + "</c>.";
        if (documentation.Summary(message.Key) is not { } summary) { writer.Line("/// <summary>" + formats + "</summary>"); return; }
        writer.Line("/// <summary>" + GenerationSupport.XmlDocumentation(summary) + "</summary>");
        writer.Line("/// <remarks>" + formats + "</remarks>");
    }

    private static void WriteParameter(GenerationWriter writer, Ramf2MessageContractV5 message, string parameter, string input, Ramf2MessageDocumentationV5 documentation) =>
        writer.Line("/// <param name=\"" + parameter + "\">" + (documentation.Parameter(message.Key, input) is { } description
            ? GenerationSupport.XmlDocumentation(description) : "Input <c>" + GenerationSupport.XmlDocumentation(input) + "</c>.") + "</param>");

    private const string ReferencesClass = "References";

    // Class.References.key(inputs): a TranslationReference of a plain-text message with typed parameters, the catalog's
    // contract fingerprint and, unless rax.json sets code.referenceFallbackText to false, the base locale's text with these
    // arguments as fallback text. Values are written in their canonical transport form; times and date-times keep whole
    // seconds, the transport's precision. Members use the readable name (the key) where the readable policy allows it and
    // the encoded name otherwise (see ReadableReferences). Every reference is fully qualified, as no key or input name can
    // capture it.
    private static void WriteReferences(GenerationWriter writer, Ramf2ProjectV5 project, Ramf2MessageDocumentationV5 documentation, bool ramf2Abi4)
    {
        // A nested type cannot share the name of its enclosing class (CS0542).
        if (project.ClassName == ReferencesClass) return;
        string ns = "global::" + string.Join(".", project.CodeNamespace.Split('.').Select(Verbatim)) + ".";
        string self = ns + Verbatim(project.ClassName), keys = ns + Verbatim(project.ClassName + "Keys");
        bool fallback = project.ReferenceFallbackText;
        Dictionary<string, Ramf2ReadableMessageV1> readableNames = ReadableReferences(project.ClassName, project.CanonicalMessages, null);
        const string Reference = "global::RunicArtifex.Translations.TranslationReference", Argument = "global::RunicArtifex.Translations.TranslationReferenceArgument";
        const string Invariant = "global::System.Globalization.CultureInfo.InvariantCulture";
        string catalog = GenerationSupport.CSharpString(project.Id), fingerprint = GenerationSupport.CSharpString(project.CallerFingerprint);
        if (fallback)
        {
            writer.Blank();
            writer.Line("private static global::RunicArtifex.Translations.ITranslationSnapshot? __referenceSnapshot;"); writer.Blank();
            writer.Line("// A reference with the base locale's text as its fallback text, from one snapshot of the embedded catalog created on");
            writer.Line("// first use. The fallback text repeats the arguments' text, so for long arguments it can break a transport limit that");
            writer.Line("// the arguments alone keep; the reference then has no fallback text.");
            writer.Line("private static " + Reference + " __Reference(string key, global::System.Collections.Generic.IReadOnlyDictionary<string, " + Argument + ">? arguments,");
            writer.Line("    global::RunicArtifex.Translations.TranslationKey message, " + (ramf2Abi4 ? "global::System.ReadOnlySpan<global::RunicArtifex.Translations.TextArgument>" : "global::RunicArtifex.Translations.TextArgument[]") + " fallbackArguments)");
            writer.Line("{"); writer.Indent();
            writer.Line("string fallbackText = global::System.Threading.LazyInitializer.EnsureInitialized(ref __referenceSnapshot, static () => " + ns + Verbatim(project.ClassName + "Catalog") + ".CreateProvider()");
            writer.Line("    .GetSnapshotAsync(" + GenerationSupport.CSharpString(project.DefaultLocale) + ").AsTask().GetAwaiter().GetResult()).Format(message, fallbackArguments);");
            writer.Line("if (fallbackText.Length <= global::RunicArtifex.Translations.TranslationTransport.MaximumFallbackLength)");
            writer.Line("{"); writer.Indent();
            writer.Line("try { return new " + Reference + "(" + catalog + ", " + fingerprint + ", key, arguments, fallbackText); }");
            writer.Line("catch (global::System.ArgumentOutOfRangeException) { }");
            writer.Unindent(); writer.Line("}");
            writer.Line("return new " + Reference + "(" + catalog + ", " + fingerprint + ", key, arguments, null);");
            writer.Unindent(); writer.Line("}");
        }
        writer.Blank();
        writer.Line("/// <summary>Typed <see cref=\"" + Reference + "\"/> factories for the plain-text messages of the " + GenerationSupport.XmlDocumentation(project.Id) + " translation catalog.</summary>");
        writer.Line("/// <remarks>A reference names a message and its arguments; a reader shows it in its own locale with <c>TranslationReferenceResolver</c> or the ESM <c>resolveTextReference</c>." +
            (fallback ? " Each reference carries the base locale's text as its fallback text." : "") + "</remarks>");
        writer.Line("public static class " + ReferencesClass);
        writer.Line("{"); writer.Indent();
        bool first = true;
        foreach (Ramf2MessageContractV5 message in Canonical(project).Where(HasReference))
        {
            string member = Member(message);
            string[] parameters = message.Inputs.Select(input => Ramf2GeneratedNamesV1.Identifier(input.Name)).ToArray();
            if (readableNames.TryGetValue(message.Key, out Ramf2ReadableMessageV1? readable))
            {
                member = Verbatim(readable.Member);
                parameters = readable.Inputs.Select(input => Verbatim(input.Identifier)).ToArray();
            }
            if (!first) writer.Blank();
            first = false;
            WriteSummary(writer, message, documentation);
            for (int index = 0; index < parameters.Length; index++)
                WriteParameter(writer, message, parameters[index].TrimStart('@'), message.Inputs[index].Name, documentation);
            writer.Line("public static " + Reference + " " + member + "(" + string.Join(", ", message.Inputs.Select((input, index) => ParameterType(input.Type) + " " + parameters[index])) + ") =>"); writer.Indent();
            writer.Line(fallback ? self + ".__Reference(" + GenerationSupport.CSharpString(message.Key) + ","
                : "new " + Reference + "(" + catalog + ", " + fingerprint + ", " + GenerationSupport.CSharpString(message.Key) + ",");
            if (message.Inputs.Count == 0) writer.Line("null,");
            else
            {
                writer.Line("new global::System.Collections.Generic.Dictionary<string, " + Argument + ">(global::System.StringComparer.Ordinal)");
                writer.Line("{"); writer.Indent();
                for (int index = 0; index < parameters.Length; index++)
                {
                    string parameter = parameters[index], type = message.Inputs[index].Type;
                    string value = type == "list" ? "new " + Argument + "(" + parameter + ")"
                        : "new " + Argument + "(global::RunicArtifex.Translations.TextArgumentType." + Type(type) + ", " + type switch
                        {
                            "string" => parameter,
                            "int64" => parameter + ".ToString(" + Invariant + ")",
                            // decimal.ToString keeps the scale and never writes an exponent; zero has no sign on the wire.
                            "decimal" => "(" + parameter + " == 0m ? 0m : " + parameter + ").ToString(" + Invariant + ")",
                            "boolean" => "(" + parameter + " ? \"true\" : \"false\")",
                            "date" => parameter + ".ToString(\"yyyy-MM-dd\", " + Invariant + ")",
                            "time" => parameter + ".ToString(\"HH:mm:ss\", " + Invariant + ")",
                            "datetime" => parameter + ".ToUniversalTime().ToString(\"yyyy-MM-dd'T'HH:mm:ss'Z'\", " + Invariant + ")",
                            "guid" => parameter + ".ToString(\"D\", " + Invariant + ")",
                            _ => throw new InvalidOperationException("Unknown RAMF2 carrier '" + type + "'."),
                        } + ")";
                    writer.Line("[" + GenerationSupport.CSharpString(message.Inputs[index].Name) + "] = " + value + ",");
                }
                writer.Unindent(); writer.Line("},");
            }
            if (!fallback) writer.Line("null);");
            else if (parameters.Length == 0)
                writer.Line(keys + "." + Member(message) + (ramf2Abi4 ? ", default);" : ", global::System.Array.Empty<global::RunicArtifex.Translations.TextArgument>());"));
            else if (ramf2Abi4)
            {
                // A collection expression: the fallback arguments are a span on the stack (D077.16).
                writer.Line(keys + "." + Member(message) + ", [");
                writer.Indent();
                for (int index = 0; index < parameters.Length; index++)
                    writer.Line(TypedArgument(message.Inputs[index].Name, parameters[index]) + ",");
                writer.Unindent(); writer.Line("]);");
            }
            else
            {
                writer.Line(keys + "." + Member(message) + ", new global::RunicArtifex.Translations.TextArgument[]");
                writer.Line("{"); writer.Indent();
                for (int index = 0; index < parameters.Length; index++)
                    writer.Line("global::RunicArtifex.Translations.Generated.GeneratedCatalogSupport.CreateArgument(" + GenerationSupport.CSharpString(message.Inputs[index].Name) + ", new global::RunicArtifex.Translations.TextArgument(\"_\", " + parameters[index] + "))" + ",");
                writer.Unindent(); writer.Line("});");
            }
            writer.Unindent();
        }
        writer.Unindent(); writer.Line("}");
    }

    // Plain-text messages get a reference factory; markup and document messages resolve to structured content.
    private static bool HasReference(Ramf2MessageContractV5 message) => !message.Structured && message.Content != Ramf2DocumentProfileV5.Document;

    // The factories that use their readable name, by key. The readable policy allows a key that equals another factory's
    // encoded name: key ToString is reserved and keeps r_546f537472696e67, which is also a valid key. A message whose
    // readable name is taken that way keeps its own encoded name instead, repeated until no name is used twice, so the
    // result depends only on the catalog. Each such message is added to problems for an RAXTR0069 warning.
    internal static Dictionary<string, Ramf2ReadableMessageV1> ReadableReferences(string className, IEnumerable<Ramf2MessageContractV5> messages,
        List<(string Key, string Problem)>? problems)
    {
        var readable = new Dictionary<string, Ramf2ReadableMessageV1>(StringComparer.Ordinal);
        if (className == ReferencesClass || !Ramf2ReadableNamesV1.SupportsClassName(className)) return readable;
        Ramf2MessageContractV5[] factories = messages.Where(HasReference).ToArray();
        foreach (Ramf2MessageContractV5 message in factories)
            if (Ramf2ReadableNamesV1.TryCreate(className, message, out Ramf2ReadableMessageV1? names, out _) && names!.Member != ReferencesClass)
                readable.Add(message.Key, names);
        for (bool changed = true; changed;)
        {
            changed = false;
            Dictionary<string, string> encoded = factories.Where(message => !readable.ContainsKey(message.Key))
                .ToDictionary(Member, message => Ramf2MessageKeys.Logical(message.Path), StringComparer.Ordinal);
            foreach (Ramf2ReadableMessageV1 names in readable.Values.OrderBy(item => item.Contract.Key, StringComparer.Ordinal).ToArray())
            {
                if (!encoded.TryGetValue(names.Member, out string? other)) continue;
                readable.Remove(names.Contract.Key); changed = true;
                problems?.Add((names.Contract.Key, "Reference factory name '" + names.Member + "' is the encoded name of message '" + other + "'; " + className + ".References." +
                    Member(names.Contract) + " is the factory of message '" + Ramf2MessageKeys.Logical(names.Contract.Path) + "'."));
            }
        }
        return readable;
    }

    private const int ChunkSize = 32;

    private static void WriteLocaleList(GenerationWriter writer, Ramf2ProjectV5 project, int ramf2Abi)
    {
        writer.Line("new global::RunicArtifex.Translations.CompiledTranslationLocale[]"); writer.Line("{"); writer.Indent();
        int index = 0;
        // A catalog whose messages use :currency, :unit or compact notation reads its embedded CLDR data with them.
        string formats = CatalogFormatData(project) is null ? "" : ", Formats";
        foreach (Ramf2LocaleV5 locale in project.Locales.OrderBy(item => item.Tag, StringComparer.Ordinal))
        {
            writer.Line("global::RunicArtifex.Translations.Generated.GeneratedCatalogSupport.CreateDeferredLocale(" + GenerationSupport.CSharpString(locale.Tag) + ", " +
                (locale.FallbackTag is null ? "null" : GenerationSupport.CSharpString(locale.FallbackTag)) +
                (ramf2Abi >= 5
                    ? ", static () => global::RunicArtifex.Translations.Generated.GeneratedCatalogSupport.ReadDeflatedBinaryValues(Locale" + index + "Data, Locale" + index + "Length" + formats + ")),"
                    : ramf2Abi == 4
                    ? ", static () => global::RunicArtifex.Translations.Generated.GeneratedCatalogSupport.ReadDeflatedValues(Locale" + index + "Data, Locale" + index + "Length" + formats + ")),"
                    : ", static () => global::RunicArtifex.Translations.Generated.GeneratedCatalogSupport.ReadValues(Locale" + index + "Data" + formats + ")),"));
            index++;
        }
        writer.Unindent(); writer.Line("},");
    }

    private static void WriteDefinitionChunks(GenerationWriter writer, Ramf2V5DefinitionTable table)
    {
        int count = table.Definitions.Count;
        writer.Line("private static global::RunicArtifex.Translations.CompiledTranslationDefinition[] CreateDefinitions()");
        writer.Line("{"); writer.Indent();
        writer.Line("var definitions = new global::RunicArtifex.Translations.CompiledTranslationDefinition[" + count + "];");
        for (int chunk = 0; chunk * ChunkSize < count; chunk++) writer.Line("Definitions" + chunk + "(definitions);");
        writer.Line("return definitions;");
        writer.Unindent(); writer.Line("}"); writer.Blank();
        for (int chunk = 0; chunk * ChunkSize < count; chunk++)
        {
            writer.Line("private static void Definitions" + chunk + "(global::RunicArtifex.Translations.CompiledTranslationDefinition[] definitions)");
            writer.Line("{"); writer.Indent();
            for (int i = chunk * ChunkSize; i < Math.Min(count, (chunk + 1) * ChunkSize); i++)
            {
                Ramf2V5Definition definition = table.Definitions[i];
                writer.Line("definitions[" + i + "] = global::RunicArtifex.Translations.Generated.GeneratedCatalogSupport.CreateDefinition(" + GenerationSupport.CSharpString(definition.Contract.Key) + ","); writer.Indent();
                WriteInputs(writer, definition.Contract.Inputs, ", isCanonical: " + (definition.Canonical ? "true" : "false") + ");"); writer.Unindent();
            }
            writer.Unindent(); writer.Line("}"); writer.Blank();
        }
    }

    // The message table (RAMF2 ABI 4, GeneratedCatalogSupport.ReadDefinitions): one UTF-8 line per message in ID order, its
    // key and " name:type" per caller input; the canonical messages first, then the permitted locale extras. A UTF-8
    // literal per line keeps it readable; the C# compiler joins them into one constant, embedded as RVA data.
    private static void WriteMessageTable(GenerationWriter writer, Ramf2V5DefinitionTable table, bool deflated)
    {
        writer.Line("// The message table: one line per message in ID order, its key and \" name:type\" per caller input. The first");
        writer.Line("// CanonicalMessageCount lines are the canonical messages, the rest the permitted locale extras. The definitions, the keys");
        writer.Line("// and the external-pack contracts are read from it (GeneratedCatalogSupport).");
        if (table.Definitions.Count == 0) { writer.Line("internal static global::System.ReadOnlySpan<byte> MessageTable => default;"); writer.Blank(); return; }
        if (deflated)
        {
            // RAMF2 ABI 5: DEFLATE data, inflated once, when the catalog or its keys first read it (D077.16).
            byte[] utf8 = System.Text.Encoding.UTF8.GetBytes(string.Concat(table.Definitions.Select(definition =>
                definition.Contract.Key + string.Concat(definition.Contract.Inputs.Select(input => " " + input.Name + ":" + input.Type)) + "\n")));
            writer.Line("// As DEFLATE data, inflated once, on first use.");
            writer.Line("private static byte[]? __messageTable;");
            writer.Line("internal static global::System.ReadOnlySpan<byte> MessageTable => __messageTable ??= global::RunicArtifex.Translations.Generated.GeneratedCatalogSupport.InflateData(MessageTableData, MessageTableLength);");
            writer.Line("private static int MessageTableLength => " + utf8.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + ";");
            WriteBytes(writer, "MessageTableData", Deflate(utf8));
            writer.Blank();
            return;
        }
        writer.Line("internal static global::System.ReadOnlySpan<byte> MessageTable =>"); writer.Indent();
        for (int index = 0; index < table.Definitions.Count; index++)
        {
            Ramf2MessageContractV5 contract = table.Definitions[index].Contract;
            string line = contract.Key + string.Concat(contract.Inputs.Select(input => " " + input.Name + ":" + input.Type)) + "\n";
            writer.Line(GenerationSupport.CSharpString(line) + "u8" + (index + 1 < table.Definitions.Count ? " +" : ";") + " // " + table.Definitions[index].Id);
        }
        writer.Unindent(); writer.Blank();
    }

    // Each locale's external-pack contract from the message table (RAMF2 ABI 4): every canonical message and the permitted
    // locale extras the locale resolves, by ID.
    private static void WritePackContractTable(GenerationWriter writer, Ramf2ProjectV5 project, Ramf2V5DefinitionTable table)
    {
        string registration = GenerationSupport.CSharpIdentifier(project.ClassName) + "Catalog";
        writer.Line("internal static global::RunicArtifex.Translations.TranslationPackContract CreateExternalPackContract(string locale)");
        writer.Line("{"); writer.Indent();
        writer.Line("if (locale is null) throw new global::System.ArgumentNullException(nameof(locale));");
        foreach (Ramf2LocaleV5 locale in project.Locales.OrderBy(item => item.Tag, StringComparer.Ordinal))
        {
            var resolved = locale.ResolvedResources.Select(item => item.Key).ToHashSet(StringComparer.Ordinal);
            int[] extras = table.Definitions.Where(item => !item.Canonical && resolved.Contains(item.Contract.Key)).Select(item => item.Id).OrderBy(id => id).ToArray();
            writer.Line("if (global::System.String.Equals(locale, " + GenerationSupport.CSharpString(locale.Tag) + ", global::System.StringComparison.Ordinal))"); writer.Indent();
            writer.Line("return global::RunicArtifex.Translations.Generated.GeneratedCatalogSupport.CreatePackContract(" + GenerationSupport.CSharpString(project.Id) + ", " +
                GenerationSupport.CSharpString(locale.Tag) + ", " + GenerationSupport.CSharpString(project.CallerFingerprint) + ", MessageTable, CanonicalMessageCount, " +
                (extras.Length == 0 ? "default" : "new int[] { " + string.Join(", ", extras) + " }") + ", " + registration + ".Ramf2MarkupContract);"); writer.Unindent();
        }
        writer.Line("throw new global::System.ArgumentException(\"The locale is not declared by this generated catalog.\", nameof(locale));");
        writer.Unindent(); writer.Line("}"); writer.Blank();
    }

    // Each locale's direct values are UTF-8 JSON data in the assembly, read when a snapshot first needs the locale:
    // [[id, {"contentLocale": ..., "ast": ...}], ...] with ASTs in the normalized v5 form. Data instead of code keeps the
    // JIT out of catalog creation, and a process builds only the locales it formats.
    private static void WriteLocaleData(GenerationWriter writer, Ramf2ProjectV5 project, Ramf2V5DefinitionTable table, int ramf2Abi)
    {
        if (CatalogFormatData(project) is { } formats)
        {
            writer.Line("private static global::System.ReadOnlySpan<byte> Formats => " + GenerationSupport.CSharpString(formats) + "u8;");
            writer.Blank();
        }
        int index = 0;
        foreach (Ramf2LocaleV5 locale in project.Locales.OrderBy(item => item.Tag, StringComparer.Ordinal))
        {
            if (ramf2Abi >= 5)
            {
                // RAMF2 ABI 5: the binary encoding (Ramf2GeneratedLocaleBinaryV5) as DEFLATE data, read on the locale's first use.
                byte[] binary = LocaleBinary(locale, table);
                writer.Line("// " + GenerationSupport.CSharpString(locale.Tag) + ": the compiler's binary locale data as DEFLATE data, read on the locale's first use.");
                writer.Line("private static int Locale" + index + "Length => " + binary.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + ";");
                WriteBytes(writer, "Locale" + index + "Data", Deflate(binary));
                writer.Blank();
                index++;
                continue;
            }
            byte[] utf8Json = LocaleJson(locale, table);
            if (ramf2Abi == 4)
            {
                // A property, not a constant, for both: .NET Hot Reload updates their bodies after a text-only edit.
                writer.Line("// " + GenerationSupport.CSharpString(locale.Tag) + ": the compiler's locale JSON as DEFLATE data, inflated on the locale's first use.");
                writer.Line("private static int Locale" + index + "Length => " + utf8Json.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + ";");
                WriteBytes(writer, "Locale" + index + "Data", Deflate(utf8Json));
            }
            else
            {
                // Text stays readable UTF-8; the C# literal escapes what a string literal cannot hold.
                writer.Line("private static global::System.ReadOnlySpan<byte> Locale" + index + "Data => " +
                    GenerationSupport.CSharpString(System.Text.Encoding.UTF8.GetString(utf8Json)) + "u8;");
            }
            writer.Blank();
            index++;
        }
    }

    // One locale's direct values as the JSON of RAMF2 ABI 3 and 4: [[id, {"contentLocale": ..., "ast": ...}], ...] in
    // ascending ID order, each AST in the normalized v5 form with its contract's caller inputs.
    internal static byte[] LocaleJson(Ramf2LocaleV5 locale, Ramf2V5DefinitionTable table)
    {
        using var stream = new System.IO.MemoryStream();
        using (var json = new System.Text.Json.Utf8JsonWriter(stream, new System.Text.Json.JsonWriterOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            json.WriteStartArray();
            foreach (Ramf2TranslationV5 resource in locale.DirectResources.OrderBy(item => table.Id(item.Key)))
            {
                Ramf2MessageContractV5 contract = table.Contract(resource.Key);
                json.WriteStartArray();
                json.WriteNumberValue(table.Id(resource.Key));
                json.WriteStartObject();
                json.WriteString("contentLocale", resource.ContentLocale);
                json.WritePropertyName("ast");
                using (var ast = System.Text.Json.JsonDocument.Parse(Ramf2MessageJsonV5.Serialize(resource.Message with { Inputs = contract.Inputs })))
                    ast.RootElement.WriteTo(json);
                json.WriteEndObject();
                json.WriteEndArray();
            }
            json.WriteEndArray();
        }
        return stream.ToArray();
    }

    // One locale's direct values in the binary encoding of RAMF2 ABI 5, in ascending ID order, each message with its
    // contract's caller inputs, as the JSON of ABI 4 has them.
    internal static byte[] LocaleBinary(Ramf2LocaleV5 locale, Ramf2V5DefinitionTable table) =>
        Ramf2GeneratedLocaleBinaryV5.Encode(locale.DirectResources.OrderBy(item => table.Id(item.Key))
            .Select(resource => new Ramf2GeneratedLocaleBinaryV5.Value(table.Id(resource.Key), resource.ContentLocale,
                resource.Message with { Inputs = table.Contract(resource.Key).Inputs }))
            .ToArray());

    // Raw DEFLATE (RFC 1951) at the smallest size. The output is deterministic for one .NET version's zlib; a different
    // zlib may compress the same JSON to other bytes, which inflate to the same JSON.
    internal static byte[] Deflate(byte[] data)
    {
        using var output = new System.IO.MemoryStream();
        using (var deflater = new System.IO.Compression.DeflateStream(output, System.IO.Compression.CompressionLevel.SmallestSize, leaveOpen: true))
            deflater.Write(data, 0, data.Length);
        return output.ToArray();
    }

    // A ReadOnlySpan<byte> property over a constant byte array, which the C# compiler embeds as RVA data: no allocation
    // and no copy at run time. 32 bytes per line.
    private static void WriteBytes(GenerationWriter writer, string name, byte[] bytes, string visibility = "private")
    {
        writer.Line(visibility + " static global::System.ReadOnlySpan<byte> " + name + " => new byte[]");
        writer.Line("{"); writer.Indent();
        var line = new System.Text.StringBuilder();
        for (int offset = 0; offset < bytes.Length; offset += 32)
        {
            line.Clear();
            for (int index = offset; index < Math.Min(bytes.Length, offset + 32); index++)
                line.Append("0x").Append(bytes[index].ToString("X2", System.Globalization.CultureInfo.InvariantCulture)).Append(',');
            writer.Line(line.ToString());
        }
        writer.Unindent(); writer.Line("};");
    }

    // The CLDR currency, unit and compact data of the catalog's messages for its languages (D055.4), as the ESM runtime
    // embeds it: one selection for every locale, which a pack or overlay without its own borrows.
    internal static string? CatalogFormatData(Ramf2ProjectV5 project) =>
        project.FormatData(project.Locales.Select(item => item.Tag), project.Locales.SelectMany(item => item.DirectResources).Select(resource => resource.Message));

    private static void WriteMessage(GenerationWriter writer, Ramf2MessageV5 message, string contentLocale, string suffix)
    {
        writer.Line("new global::RunicArtifex.Translations.Generated.CompiledRamf2Message("); writer.Indent();
        WriteInputs(writer, message.Inputs, ",");
        WriteDeclarations(writer, message.Declarations, ",");
        WriteSelectors(writer, message.Selectors, ",");
        WriteVariants(writer, message.Variants, ",");
        writer.Line(GenerationSupport.CSharpString(contentLocale) + suffix); writer.Unindent();
    }

    private static void WriteInputs(GenerationWriter writer, IReadOnlyList<Ramf2InputV5> inputs, string suffix)
    {
        writer.Line("new global::RunicArtifex.Translations.Generated.CompiledRamf2Input[]"); writer.Line("{"); writer.Indent();
        foreach (Ramf2InputV5 input in inputs)
            writer.Line("new global::RunicArtifex.Translations.Generated.CompiledRamf2Input(" + GenerationSupport.CSharpString(input.Name) + ", global::RunicArtifex.Translations.TextArgumentType." + Type(input.Type) + "),");
        writer.Unindent(); writer.Line("}" + suffix);
    }

    private static void WriteDeclarations(GenerationWriter writer, IReadOnlyList<Ramf2DeclarationV5> declarations, string suffix)
    {
        writer.Line("new global::RunicArtifex.Translations.Generated.CompiledRamf2Declaration[]"); writer.Line("{"); writer.Indent();
        foreach (Ramf2DeclarationV5 declaration in declarations)
        {
            writer.Line("new global::RunicArtifex.Translations.Generated.CompiledRamf2Declaration(" + GenerationSupport.CSharpString(declaration.Kind) + ", " + GenerationSupport.CSharpString(declaration.Name) + ","); writer.Indent();
            WriteExpression(writer, declaration.Expression, ")),"); writer.Unindent();
        }
        writer.Unindent(); writer.Line("}" + suffix);
    }

    private static void WriteSelectors(GenerationWriter writer, IReadOnlyList<Ramf2SelectorV5> selectors, string suffix)
    {
        writer.Line("new global::RunicArtifex.Translations.Generated.CompiledRamf2Selector[]"); writer.Line("{"); writer.Indent();
        foreach (Ramf2SelectorV5 selector in selectors)
            writer.Line("new global::RunicArtifex.Translations.Generated.CompiledRamf2Selector(" + Value(selector.Value) + ", global::RunicArtifex.Translations.TextArgumentType." + Type(selector.Type) + ", " + GenerationSupport.CSharpString(selector.Function) + "),");
        writer.Unindent(); writer.Line("}" + suffix);
    }

    private static void WriteVariants(GenerationWriter writer, IReadOnlyList<Ramf2VariantV5> variants, string suffix)
    {
        writer.Line("new global::RunicArtifex.Translations.Generated.CompiledRamf2Variant[]"); writer.Line("{"); writer.Indent();
        foreach (Ramf2VariantV5 variant in variants)
        {
            writer.Line("new global::RunicArtifex.Translations.Generated.CompiledRamf2Variant("); writer.Indent();
            writer.Line("new global::RunicArtifex.Translations.Generated.CompiledRamf2Key[]"); writer.Line("{"); writer.Indent();
            foreach (Ramf2KeyV5 key in variant.Keys)
                writer.Line(key.Kind == "wildcard" ? "new global::RunicArtifex.Translations.Generated.CompiledRamf2Key()," : "new global::RunicArtifex.Translations.Generated.CompiledRamf2Key(" + GenerationSupport.CSharpString(key.Value!) + ", " + (key.Canonical is null ? "null" : GenerationSupport.CSharpString(key.Canonical)) + "),");
            writer.Unindent(); writer.Line("},");
            writer.Line("new global::RunicArtifex.Translations.Generated.CompiledRamf2Node[]"); writer.Line("{"); writer.Indent();
            foreach (Ramf2NodeV5 node in variant.Nodes) WriteNode(writer, node);
            writer.Unindent(); writer.Line("}),"); writer.Unindent();
        }
        writer.Unindent(); writer.Line("}" + suffix);
    }

    private static void WriteNode(GenerationWriter writer, Ramf2NodeV5 node)
    {
        switch (node)
        {
            case Ramf2TextV5 text:
                writer.Line("new global::RunicArtifex.Translations.Generated.CompiledRamf2Node(" + GenerationSupport.CSharpString(text.Value) + "),");
                break;
            case Ramf2ExpressionNodeV5 expression:
                writer.Line("new global::RunicArtifex.Translations.Generated.CompiledRamf2Node("); writer.Indent();
                WriteExpression(writer, expression.Expression, ")),"); writer.Unindent();
                break;
            case Ramf2MarkupV5 markup:
                writer.Line("new global::RunicArtifex.Translations.Generated.CompiledRamf2Node(" + GenerationSupport.CSharpString(markup.Name) + ", " + GenerationSupport.CSharpString(markup.MarkupKind) + ","); writer.Indent();
                WriteOptions(writer, markup.Options, ",");
                WriteAnnotations(writer, markup.Annotations, "),"); writer.Unindent();
                break;
            default: throw new InvalidOperationException("Unknown v5 node.");
        }
    }

    private static void WriteExpression(GenerationWriter writer, Ramf2ExpressionV5 expression, string suffix)
    {
        writer.Line("new global::RunicArtifex.Translations.Generated.CompiledRamf2Expression("); writer.Indent();
        writer.Line(Value(expression.Operand) + ",");
        writer.Line("global::RunicArtifex.Translations.TextArgumentType." + Type(expression.ValueType) + ",");
        writer.Line((expression.Function is null ? "null" : GenerationSupport.CSharpString(expression.Function)) + ",");
        WriteOptions(writer, expression.Options, ",");
        WriteAnnotations(writer, expression.Annotations, suffix); writer.Unindent();
    }

    private static void WriteOptions(GenerationWriter writer, IReadOnlyList<Ramf2OptionV5> options, string suffix)
    {
        writer.Line("new global::RunicArtifex.Translations.Generated.CompiledRamf2Option[]"); writer.Line("{"); writer.Indent();
        foreach (Ramf2OptionV5 option in options)
            writer.Line("new global::RunicArtifex.Translations.Generated.CompiledRamf2Option(" + GenerationSupport.CSharpString(option.Name) + ", " + Value(option.Value) + "),");
        writer.Unindent(); writer.Line("}" + suffix);
    }

    private static void WriteAnnotations(GenerationWriter writer, IReadOnlyList<Ramf2AnnotationV5> annotations, string suffix)
    {
        writer.Line("new global::RunicArtifex.Translations.Generated.CompiledRamf2Annotation[]"); writer.Line("{"); writer.Indent();
        foreach (Ramf2AnnotationV5 annotation in annotations)
            writer.Line("new global::RunicArtifex.Translations.Generated.CompiledRamf2Annotation(" + GenerationSupport.CSharpString(annotation.Name) + ", " + (annotation.Value is null ? "null" : Value(annotation.Value)) + "),");
        writer.Unindent(); writer.Line("}" + suffix);
    }

    private static void WritePackContractFactory(GenerationWriter writer, Ramf2ProjectV5 project, Ramf2V5DefinitionTable table)
    {
        Ramf2LocaleV5[] locales = project.Locales.OrderBy(item => item.Tag, StringComparer.Ordinal).ToArray();
        writer.Line("internal static global::RunicArtifex.Translations.TranslationPackContract CreateExternalPackContract(string locale)");
        writer.Line("{"); writer.Indent();
        writer.Line("if (locale is null) throw new global::System.ArgumentNullException(nameof(locale));");
        for (int index = 0; index < locales.Length; index++)
        {
            writer.Line("if (global::System.String.Equals(locale, " + GenerationSupport.CSharpString(locales[index].Tag) + ", global::System.StringComparison.Ordinal))");
            writer.Indent(); writer.Line("return CreateExternalPackContract" + index + "();"); writer.Unindent();
        }
        writer.Line("throw new global::System.ArgumentException(\"The locale is not declared by this generated catalog.\", nameof(locale));");
        writer.Unindent(); writer.Line("}"); writer.Blank();
        for (int index = 0; index < locales.Length; index++)
        {
            Ramf2LocaleV5 locale = locales[index];
            var resolved = locale.ResolvedResources.Select(item => item.Key).ToHashSet(StringComparer.Ordinal);
            Ramf2V5Definition[] definitions = table.Definitions.Where(item => item.Canonical || resolved.Contains(item.Contract.Key)).OrderBy(item => item.Contract.Key, StringComparer.Ordinal).ToArray();
            string name = "ExternalPackContract" + index;
            writer.Line("private static global::RunicArtifex.Translations.TranslationPackContract Create" + name + "()");
            writer.Line("{"); writer.Indent();
            writer.Line("var messages = new global::RunicArtifex.Translations.TranslationPackMessageContract[" + definitions.Length + "];");
            for (int chunk = 0; chunk * ChunkSize < definitions.Length; chunk++) writer.Line(name + "Messages" + chunk + "(messages);");
            writer.Line("return global::RunicArtifex.Translations.Generated.GeneratedCatalogSupport.CreatePackContract("); writer.Indent();
            writer.Line(GenerationSupport.CSharpString(project.Id) + ", " + GenerationSupport.CSharpString(locale.Tag) + ", " + GenerationSupport.CSharpString(project.CallerFingerprint) + ", messages, " +
                GenerationSupport.CSharpString(project.MarkupContract) + ");"); writer.Unindent();
            writer.Unindent(); writer.Line("}"); writer.Blank();
            for (int chunk = 0; chunk * ChunkSize < definitions.Length; chunk++)
            {
                writer.Line("private static void " + name + "Messages" + chunk + "(global::RunicArtifex.Translations.TranslationPackMessageContract[] messages)");
                writer.Line("{"); writer.Indent();
                for (int i = chunk * ChunkSize; i < Math.Min(definitions.Length, (chunk + 1) * ChunkSize); i++)
                {
                    Ramf2V5Definition definition = definitions[i];
                    writer.Line("messages[" + i + "] = global::RunicArtifex.Translations.Generated.GeneratedCatalogSupport.CreatePackMessageContract("); writer.Indent();
                    writer.Line("new global::RunicArtifex.Translations.TranslationKey(" + GenerationSupport.CSharpString(project.Id) + ", " + definition.Id + ", " + GenerationSupport.CSharpString(definition.Contract.Key) + "),");
                    WriteInputs(writer, definition.Contract.Inputs, ");"); writer.Unindent();
                }
                writer.Unindent(); writer.Line("}"); writer.Blank();
            }
        }
    }

    // An RAMF2 ABI 4 argument: GeneratedCatalogSupport.CreateArgument(name, value) with the carrier's default format.
    private static string TypedArgument(string input, string parameter) =>
        "global::RunicArtifex.Translations.Generated.GeneratedCatalogSupport.CreateArgument(" + GenerationSupport.CSharpString(input) + ", " + parameter + ")";

    private static string Value(Ramf2ValueV5 value) => "new global::RunicArtifex.Translations.Generated.CompiledRamf2Value(" + GenerationSupport.CSharpString(value.Kind) + ", " + GenerationSupport.CSharpString(value.Value) + ", " + (value.Canonical is null ? "null" : GenerationSupport.CSharpString(value.Canonical)) + ")";
    private static string Type(string type) => type switch { "string" => "String", "int64" => "Int", "decimal" => "Number", "boolean" => "Bool", "date" => "Date", "time" => "Time", "datetime" => "DateTime", "guid" => "Guid", "list" => "List", _ => throw new InvalidOperationException("Unknown RAMF2 carrier '" + type + "'.") };
    private static string ParameterType(string type) => type switch { "string" => "string", "int64" => "long", "decimal" => "decimal", "boolean" => "bool", "date" => "global::System.DateOnly", "time" => "global::System.TimeOnly", "datetime" => "global::System.DateTimeOffset", "guid" => "global::System.Guid", "list" => "global::System.Collections.Generic.IReadOnlyList<string>", _ => throw new InvalidOperationException("Unknown RAMF2 carrier '" + type + "'.") };
    private static string Member(Ramf2MessageContractV5 message) => Ramf2GeneratedNamesV1.Path(message.Path);
    private static string Key(Ramf2ProjectV5 project, Ramf2MessageContractV5 message) => GenerationSupport.CSharpIdentifier(project.ClassName) + "Keys." + Member(message);
    private static Ramf2MessageContractV5[] Canonical(Ramf2ProjectV5 project) => project.CanonicalMessages.OrderBy(item => item.Id).ToArray();
    private static string Visibility(Ramf2ProjectV5 project) => project.Visibility == TranslationVisibility.Public ? "public" : "internal";
    private static GenerationWriter StartFile(Ramf2ProjectV5 project) { var writer = new GenerationWriter(); writer.Line("// <auto-generated />"); writer.Line("#nullable enable"); writer.Line("#pragma warning disable CS1591"); writer.Blank(); writer.Line("namespace " + GenerationSupport.CSharpNamespace(project.CodeNamespace) + ";"); writer.Blank(); return writer; }
    private static TranslationGeneratedOutput Output(TranslationGeneratedOutputKind kind, string path, GenerationWriter writer) => new(kind, path, "text/x-csharp", writer.ToString());

}
