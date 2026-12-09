using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace RunicArtifex.Translations.Compiler.Generation;

// RAMF2 emission consumes the typed v5 project carrier directly rather than a
// reduced catalog projection that would erase execution-v2 semantics.
internal static class Ramf2LocaleArtifactV5
{
    internal const int ArtifactVersion = 5;

    /// <summary>The <c>formatData</c> of a locale's artifact (<see cref="Ramf2ProjectV5.FormatData"/> with number records), or null.</summary>
    internal static string? FormatData(Ramf2ProjectV5 project, Ramf2LocaleV5 locale, IEnumerable<Ramf2TranslationV5>? resources = null)
    {
        IReadOnlyList<Ramf2TranslationV5> items = (resources ?? locale.ResolvedResources).ToList();
        return project.FormatData(items.Select(item => item.ContentLocale).Append(locale.Tag), items.Select(item => item.Message), numbers: true);
    }

    // compactContract: markup contract version 3, which runtimes of this release read; false writes version 2 for an earlier
    // runtime, such as the overlays generated C# of RAMF2 ABI 3 and 4 embeds.
    internal static TranslationGeneratedOutput Render(Ramf2ProjectV5 project, string localeTag, bool compactContract = true) => Render(project, localeTag, null, compactContract);

    /// <summary>
    /// Renders the overlay pack of one locale of a library catalog compiled with override sources
    /// (<c>TranslationCompiler.CompileRamf2OverlayV5</c>): a locale artifact v5 with only the overridden messages, which the
    /// runtimes load as an overlay (.NET <c>TranslationOverlay</c>, ESM <c>installOverlay</c>) and check key by key.
    /// </summary>
    internal static TranslationGeneratedOutput RenderOverlay(Ramf2ProjectV5 project, string localeTag, bool compactContract = true)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (!project.OverlayKeys.TryGetValue(localeTag, out IReadOnlyList<string>? keys))
            throw new ArgumentException("Locale '" + localeTag + "' has no override messages in catalog '" + project.Id + "'.", nameof(localeTag));
        return Render(project, localeTag, new HashSet<string>(keys, StringComparer.Ordinal), compactContract);
    }

    private static TranslationGeneratedOutput Render(Ramf2ProjectV5 project, string localeTag, HashSet<string>? only, bool compactContract)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(localeTag);
        Ramf2LocaleV5 locale = project.Locales.SingleOrDefault(item => item.Tag == localeTag)
            ?? throw new ArgumentException("Locale '" + localeTag + "' is not declared by catalog '" + project.Id + "'.", nameof(localeTag));
        var contracts = new Dictionary<string, Ramf2MessageContractV5>(
            project.CanonicalMessages.Count + project.ExtraMessages.Count, StringComparer.Ordinal);
        foreach (Ramf2MessageContractV5 contract in project.CanonicalMessages.Concat(project.ExtraMessages))
            if (!contracts.TryAdd(contract.Key, contract))
                throw new InvalidOperationException("Duplicate v5 message contract '" + contract.Key + "'.");
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteNumber("artifactVersion", ArtifactVersion);
            writer.WriteNumber("messageGrammarVersion", Ramf2ProjectV5.MessageGrammarVersion);
            writer.WriteString("profile", Ramf2ProjectV5.Profile);
            writer.WriteString("catalog", project.Id);
            writer.WriteString("locale", locale.Tag);
            writer.WriteString("contractFingerprint", project.CallerFingerprint);
            writer.WriteStartObject("messages");
            foreach (Ramf2TranslationV5 resource in locale.ResolvedResources.OrderBy(item => item.Key, StringComparer.Ordinal))
            {
                if (only is not null && !only.Contains(resource.Key)) continue;
                if (!contracts.TryGetValue(resource.Key, out Ramf2MessageContractV5? contract))
                    throw new InvalidOperationException("Resolved v5 resource '" + resource.Key + "' has no message contract.");
                writer.WriteStartObject(resource.Key);
                writer.WriteString("contentLocale", resource.ContentLocale);
                writer.WritePropertyName("ast");
                // Every locale artifact carries the canonical caller surface.
                // Unused locale inputs remain inert but keep snapshot invocation
                // independent of which locale supplied the resolved message.
                using JsonDocument ast = JsonDocument.Parse(Ramf2MessageJsonV5.Serialize(resource.Message with { Inputs = contract.Inputs }));
                ast.RootElement.WriteTo(writer);
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
            writer.WritePropertyName("markupContract");
            // Markup contract version 3, which runtimes of this release read (D077.16); version 2 for an earlier runtime.
            using (JsonDocument markup = JsonDocument.Parse(compactContract ? project.CompactMarkupContract : project.MarkupContract)) markup.RootElement.WriteTo(writer);
            // The CLDR data the messages need (D055.4): number records when they format numbers, dates or times, so an
            // overlay that adds a language formats correctly on a catalog without it, and currency, unit and compact data
            // when they use those functions.
            // An overlay pack carries only the data of its own messages.
            if (FormatData(project, locale, only is null ? null : locale.ResolvedResources.Where(item => only.Contains(item.Key))) is { } formats)
            {
                writer.WritePropertyName("formatData");
                using JsonDocument data = JsonDocument.Parse(formats);
                data.RootElement.WriteTo(writer);
            }
            writer.WriteEndObject();
        }
        return new TranslationGeneratedOutput(TranslationGeneratedOutputKind.LocaleJson,
            project.Id + "." + locale.Tag + ".locale-v5.json", "application/json", Encoding.UTF8.GetString(stream.ToArray()));
    }
}
