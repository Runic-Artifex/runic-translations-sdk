using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace RunicArtifex.Translations;

/// <summary>An immutable, thread-safe locale snapshot.</summary>
/// <remarks>
/// Applications may implement this interface. A minor release adds members to it only with a default implementation, which
/// may throw <see cref="NotSupportedException"/> or report that the feature is not supported.
/// </remarks>
public interface ITranslationSnapshot
{
    /// <summary>The stable catalog identifier.</summary>
    string Catalog { get; }
    /// <summary>The canonical locale tag.</summary>
    string Locale { get; }
    /// <summary>
    /// The canonical locale tag that was requested before it resolved to <see cref="Locale"/>, such as <c>de-CH</c> for a
    /// <c>de</c> snapshot or <c>fr-CA</c> for an <c>fr</c> one. Messages format numbers, percentages, dates and times in
    /// it when its language matches the message's content locale.
    /// </summary>
    /// <remarks>
    /// Empty when the invariant culture's name was requested; messages then format in their content locale. Snapshots
    /// that do not record the request report <see cref="Locale"/>, as do snapshots created directly for a declared locale.
    /// </remarks>
    string RequestedLocale => Locale;
    /// <summary>How the catalog resolved <see cref="RequestedLocale"/> to <see cref="Locale"/>.</summary>
    /// <remarks>Snapshots that do not record the request report <see cref="LocaleResolution.Exact"/>.</remarks>
    LocaleResolution LocaleResolution => LocaleResolution.Exact;
    /// <summary>Attempts to resolve a resource pattern.</summary>
    bool TryGet(TranslationKey key, out string pattern);
    /// <summary>Resolves a resource pattern under the catalog missing-key policy.</summary>
    string Get(TranslationKey key);
    /// <summary>Formats a resolved resource using closed typed arguments.</summary>
    string Format(TranslationKey key, ReadOnlySpan<TextArgument> arguments);
    /// <summary>Formats safe structured localized content without interpreting it as HTML.</summary>
    LocalizedTextContent FormatContent(TranslationKey key, ReadOnlySpan<TextArgument> arguments) =>
        throw new NotSupportedException("This snapshot does not support structured localized content.");
    /// <summary>Attempts to find a message by name, such as <c>help.usage</c>.</summary>
    /// <remarks>
    /// Compiled snapshots accept the key name (<see cref="TranslationKey.Name"/>) or, for RAMF2 catalogs, the message path with
    /// its segments joined by dots, as written in the source (<c>help.usage</c> for the key name <c>help_usage</c>).
    /// Typed generated members remain the way to reach a known message. Name lookup serves integrations that receive
    /// message names at run time, such as a command-line text resolver. Snapshots that cannot look up names return false.
    /// </remarks>
    bool TryGetKey(string name, out TranslationKey key)
    {
        key = default;
        return false;
    }
    /// <summary>Attempts to get the typed placeholders a message declares, ordered by name.</summary>
    /// <remarks>Use it to build the arguments for a message found by <see cref="TryGetKey"/>. Snapshots that cannot describe messages return false.</remarks>
    bool TryGetPlaceholders(TranslationKey key, out ReadOnlyMemory<TranslationPlaceholderDescriptor> placeholders)
    {
        placeholders = default;
        return false;
    }
    /// <summary>
    /// Attempts to get the effective content locale of a message: the locale whose text it shows, which differs from
    /// <see cref="Locale"/> after a fallback. Use it for the <c>lang</c> of a string message. Snapshots that cannot tell
    /// return false.
    /// </summary>
    bool TryGetContentLocale(TranslationKey key, out string contentLocale)
    {
        contentLocale = string.Empty;
        return false;
    }
}

/// <summary>Process-wide notifications from the translation runtime, intended for development overlays and telemetry.</summary>
public static class TranslationEvents
{
    private static EventHandler<TranslationFallbackEventArgs>? s_fallback;

    /// <summary>
    /// Raised after a snapshot has formatted an RAMF2 message whose text comes from another locale through the catalog's
    /// fallback chain, because the message has no translation in the snapshot's locale. A format call that throws
    /// raises nothing. Without subscribers it costs nothing. Handlers run synchronously on the formatting thread with a
    /// <see langword="null"/> sender; a handler that throws never affects formatting.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The event is raised on every such format call, not once per message, so a view that re-renders reports the same key
    /// again; a telemetry handler that counts missing translations should deduplicate by <see cref="TranslationFallbackEventArgs.Catalog"/>,
    /// <see cref="TranslationFallbackEventArgs.Key"/> and <see cref="TranslationFallbackEventArgs.Locale"/>.
    /// </para>
    /// <para>
    /// The event is static, so it keeps every subscriber reachable for the life of the process. Remove a handler when its
    /// owner goes away, for example when a development overlay or view model is disposed, or it leaks with everything it
    /// references.
    /// </para>
    /// </remarks>
    public static event EventHandler<TranslationFallbackEventArgs>? TranslationFallback
    {
        add { lock (Gate) s_fallback += value; }
        remove { lock (Gate) s_fallback -= value; }
    }

    private static readonly object Gate = new();

    internal static bool HasFallbackListeners => Volatile.Read(ref s_fallback) is not null;

    internal static void RaiseFallback(TranslationFallbackEventArgs notification)
    {
        EventHandler<TranslationFallbackEventArgs>? handlers = Volatile.Read(ref s_fallback);
        if (handlers is null) return;
        foreach (Delegate handler in handlers.GetInvocationList())
        {
            try { ((EventHandler<TranslationFallbackEventArgs>)handler)(null, notification); }
            catch (Exception) { /* The message is already formatted; a listener cannot change it. */ }
        }
    }
}

/// <summary>A message that formatted with the text of a fallback locale.</summary>
public sealed class TranslationFallbackEventArgs : EventArgs
{
    /// <summary>Creates fallback event data.</summary>
    public TranslationFallbackEventArgs(string catalog, string key, string locale, string contentLocale, string requestedLocale)
    {
        Catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        Key = key ?? throw new ArgumentNullException(nameof(key));
        Locale = locale ?? throw new ArgumentNullException(nameof(locale));
        ContentLocale = contentLocale ?? throw new ArgumentNullException(nameof(contentLocale));
        RequestedLocale = requestedLocale ?? throw new ArgumentNullException(nameof(requestedLocale));
    }

    /// <summary>The catalog identifier.</summary>
    public string Catalog { get; }
    /// <summary>The message key name.</summary>
    public string Key { get; }
    /// <summary>The catalog locale the message was requested in, which has no translation of it.</summary>
    public string Locale { get; }
    /// <summary>The locale whose text was shown.</summary>
    public string ContentLocale { get; }
    /// <summary>The canonical tag that was requested before it resolved to <see cref="Locale"/>.</summary>
    public string RequestedLocale { get; }
}

/// <summary>Creates immutable snapshots for requested locales.</summary>
/// <remarks>
/// Applications may implement this interface. A minor release adds members to it only with a default implementation, which
/// may throw <see cref="NotSupportedException"/> or report that the feature is not supported.
/// </remarks>
public interface ITranslationProvider
{
    /// <summary>Gets a fully validated snapshot.</summary>
    /// <remarks>
    /// An empty <paramref name="requestedLocale"/>, the name of the invariant culture, names no locale: the catalog's
    /// <see cref="UnsupportedLocalePolicy"/> resolves it to the default locale, or rejects it under
    /// <see cref="UnsupportedLocalePolicy.Exact"/>.
    /// </remarks>
    ValueTask<ITranslationSnapshot> GetSnapshotAsync(string requestedLocale, CancellationToken cancellationToken = default);
    /// <summary>Chooses the provided locale for an ordered preference list, such as the operating system's user languages.</summary>
    /// <remarks>
    /// <see cref="CompiledTranslationProvider"/> matches with CLDR likely subtags and parent locales
    /// (<see cref="LocaleNegotiation"/>) and returns the default locale when no preference matches. The default
    /// implementation throws <see cref="NotSupportedException"/>.
    /// </remarks>
    /// <param name="preferredLocales">The preferences, most preferred first.</param>
    string NegotiateLocale(IEnumerable<string> preferredLocales) =>
        throw new NotSupportedException("This provider does not negotiate locales.");
}

/// <summary>Owns the currently active immutable locale snapshot.</summary>
public interface ITranslationManager
{
    /// <summary>The canonical locale of <see cref="Current"/>.</summary>
    string CurrentLocale { get; }
    /// <summary>The active snapshot.</summary>
    ITranslationSnapshot Current { get; }
    /// <summary>Raised exactly once after a successful atomic locale swap.</summary>
    event EventHandler<TranslationLocaleChangedEventArgs>? LocaleChanged;
    /// <summary>Builds and atomically activates a locale snapshot.</summary>
    /// <remarks>
    /// The provider resolves <paramref name="locale"/>, so an empty locale (the invariant culture's name) selects the
    /// default locale unless the catalog's <see cref="UnsupportedLocalePolicy"/> is
    /// <see cref="UnsupportedLocalePolicy.Exact"/>. Requesting the active locale completes without composing a snapshot; use
    /// <see cref="RefreshAsync"/> to reload replacement bytes for the active locale. The active locale is the requested tag
    /// (<see cref="ITranslationSnapshot.RequestedLocale"/>): switching from <c>de</c> to <c>de-CH</c> keeps the <c>de</c>
    /// text but formats numbers and dates for Switzerland, so it publishes a snapshot and raises <see cref="LocaleChanged"/>.
    /// </remarks>
    ValueTask SetLocaleAsync(string locale, CancellationToken cancellationToken = default);
    /// <summary>Negotiates a locale for an ordered preference list and activates it as <see cref="SetLocaleAsync"/> does.</summary>
    /// <remarks>
    /// <see cref="TranslationManager"/> asks its provider's <see cref="ITranslationProvider.NegotiateLocale"/>. The default
    /// implementation throws <see cref="NotSupportedException"/>.
    /// </remarks>
    /// <param name="preferredLocales">The preferences, most preferred first, such as the operating system's user languages.</param>
    /// <param name="cancellationToken">Cancels this caller's wait.</param>
    ValueTask SetLocaleFromPreferencesAsync(IEnumerable<string> preferredLocales, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("This manager does not negotiate locales.");
    /// <summary>
    /// Rebuilds and atomically republishes the active locale's snapshot from its sources as if the
    /// locale were being entered fresh, without changing locales.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Refresh recomposes whatever locale is current once an internal transition lock is acquired,
    /// so concurrent callers coalesce into one composition and a refresh racing pending
    /// <see cref="SetLocaleAsync"/> work resolves deterministically: whichever acquires the lock
    /// first runs first, and a refresh that runs after a committed switch recomposes the newly
    /// active locale. <see cref="LocaleChanged"/> is never raised by a refresh because the active
    /// locale is unchanged. <see cref="SnapshotPublished"/> is raised for refreshes and locale switches alike.
    /// </para>
    /// <para>
    /// The replacement publishes only after the same validation gates as
    /// <see cref="SetLocaleAsync"/>. Any failure, including cancellation, preserves
    /// <see cref="Current"/> exactly and surfaces the provider's exception; incompatible external
    /// packs surface the established normalized <c>RAXTR0023</c> rejection identity.
    /// </para>
    /// </remarks>
    ValueTask RefreshAsync(CancellationToken cancellationToken = default);
    /// <summary>
    /// Raised after a snapshot becomes <see cref="Current"/>: once for a successful locale switch
    /// and once for each successful <see cref="RefreshAsync"/>.
    /// </summary>
    /// <remarks>
    /// For a locale switch it is raised after <see cref="LocaleChanged"/>. Handlers run on the
    /// thread that completed the publication, which may be a thread-pool thread, never while the manager holds its
    /// transition lock, so a handler may call <see cref="RefreshAsync"/> or
    /// <see cref="SetLocaleAsync"/>. Notifications of transitions that complete close together
    /// are not serialized and may arrive out of order; read <see cref="Current"/> for the latest
    /// state instead of relying on the event data. A subscriber failure never affects the publishing caller.
    /// </remarks>
    event EventHandler<TranslationSnapshotPublishedEventArgs>? SnapshotPublished;
}

/// <summary>Formats a closed typed argument for a resource locale.</summary>
public interface ITextValueFormatter
{
    /// <summary>Formats <paramref name="value"/> without interpreting arbitrary consumer format strings.</summary>
    string Format(in TextArgument value, string resourceLocale);
}

/// <summary>Optionally supplies caller-owned external pack bytes.</summary>
/// <remarks>
/// Applications may implement this interface. A minor release adds members to it only with a default implementation, which
/// may throw <see cref="NotSupportedException"/> or report that the feature is not supported.
/// </remarks>
public interface IExternalTranslationSource
{
    /// <summary>Loads a pack, or returns <see langword="null"/> when none is available.</summary>
    ValueTask<ExternalTranslationPack?> LoadAsync(string catalog, string locale, CancellationToken cancellationToken);
}

/// <summary>Describes a successful atomic locale transition.</summary>
public sealed class TranslationLocaleChangedEventArgs : EventArgs
{
    /// <summary>Creates transition event data.</summary>
    public TranslationLocaleChangedEventArgs(ITranslationSnapshot oldSnapshot, ITranslationSnapshot newSnapshot)
    {
        OldSnapshot = oldSnapshot ?? throw new ArgumentNullException(nameof(oldSnapshot));
        NewSnapshot = newSnapshot ?? throw new ArgumentNullException(nameof(newSnapshot));
    }

    /// <summary>The previously active snapshot.</summary>
    public ITranslationSnapshot OldSnapshot { get; }
    /// <summary>The newly active snapshot.</summary>
    public ITranslationSnapshot NewSnapshot { get; }
    /// <summary>The previous canonical locale.</summary>
    public string OldLocale => OldSnapshot.Locale;
    /// <summary>The new canonical locale.</summary>
    public string NewLocale => NewSnapshot.Locale;
    /// <summary>The requested locale that the new snapshot resolved (<see cref="ITranslationSnapshot.RequestedLocale"/>).</summary>
    public string RequestedLocale => NewSnapshot.RequestedLocale;
    /// <summary>How the requested locale resolved to <see cref="NewLocale"/>.</summary>
    public LocaleResolution LocaleResolution => NewSnapshot.LocaleResolution;
}

/// <summary>Opaque caller-owned bytes for an external locale pack.</summary>
public sealed class ExternalTranslationPack
{
    /// <summary>Creates a pack from immutable byte memory.</summary>
    public ExternalTranslationPack(ReadOnlyMemory<byte> content) => Content = content;

    /// <summary>The encoded external-pack document.</summary>
    public ReadOnlyMemory<byte> Content { get; }
}


/// <summary>
/// Why a snapshot was published. The values are explicit and stable; there is no "unknown" member because the manager always knows the
/// reason and event data cannot be created without one (as with the other enums here, the first member is a real value).
/// </summary>
public enum TranslationSnapshotPublishReason
{
    /// <summary>A successful locale switch.</summary>
    LocaleChanged = 0,
    /// <summary>A successful refresh of the active locale.</summary>
    Refresh = 1,
}

/// <summary>Describes a published snapshot.</summary>
public sealed class TranslationSnapshotPublishedEventArgs : EventArgs
{
    /// <summary>Creates event data.</summary>
    public TranslationSnapshotPublishedEventArgs(ITranslationSnapshot snapshot, TranslationSnapshotPublishReason reason)
    {
        Snapshot = snapshot ?? throw new ArgumentNullException(nameof(snapshot));
        Reason = reason;
    }

    /// <summary>The newly published snapshot.</summary>
    public ITranslationSnapshot Snapshot { get; }
    /// <summary>Why the snapshot was published.</summary>
    public TranslationSnapshotPublishReason Reason { get; }
    /// <summary>The requested locale that the snapshot resolved (<see cref="ITranslationSnapshot.RequestedLocale"/>).</summary>
    public string RequestedLocale => Snapshot.RequestedLocale;
    /// <summary>How the requested locale resolved to the snapshot's locale.</summary>
    public LocaleResolution LocaleResolution => Snapshot.LocaleResolution;
}

/// <summary>A generated readable message surface, such as <c>new AppText(manager).Messages</c>.</summary>
/// <remarks>The generator implements this interface on every readable surface; it is not meant to be implemented by
/// hand. Adapters such as the WPF <c>TranslationSource</c> take it to resolve messages by their readable names.</remarks>
public interface IReadableMessages
{
    /// <summary>The readable-name scheme the surface was generated with.</summary>
    int ReadableNameVersion { get; }
}
