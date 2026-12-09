using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using System.Threading.Tasks.Sources;
using TUnit.Core;

namespace RunicArtifex.Translations.Runtime.Tests;

internal sealed class RuntimeTests
{
    // Bounds the wait for a step that cannot happen when the manager deadlocks. A correct manager does not depend on
    // it: the cases that use it are driven by gates, not by timers, so it only limits how long a real deadlock takes
    // to fail.
    private static readonly TimeSpan DeadlockGuard = TimeSpan.FromSeconds(30);

    [Test, DisplayName("manager exposes initial immutable reference")]
    public void InitialState()
    {
        FakeSnapshot initial = new("app", "en-US");
        TranslationManager manager = new(new ImmediateProvider(locale => new FakeSnapshot("app", locale)), initial);
        Assert.Same(initial, manager.Current);
        Assert.Equal("en-US", manager.CurrentLocale);
    }

    [Test, DisplayName("manager validates initial snapshot")]
    public void InitialValidation()
    {
        ImmediateProvider provider = new(locale => new FakeSnapshot("app", locale));
        Assert.Throws<ArgumentNullException>(() => _ = new TranslationManager(null!, new FakeSnapshot("app", "en-US")));
        Assert.Throws<ArgumentNullException>(() => _ = new TranslationManager(provider, null!));
        Assert.Throws<ArgumentException>(() => _ = new TranslationManager(provider, new FakeSnapshot("", "en-US")));
        Assert.Throws<ArgumentException>(() => _ = new TranslationManager(provider, new FakeSnapshot("app", "")));
        Assert.Throws<ArgumentException>(() => _ = new TranslationManager(provider, new FakeSnapshot("app", "EN-us")));
    }

    [Test, DisplayName("manager same locale is no-op")]
    public async Task SameLocaleNoOp()
    {
        ImmediateProvider provider = new(locale => new FakeSnapshot("app", locale));
        TranslationManager manager = new(provider, new FakeSnapshot("app", "en-US"));
        await manager.SetLocaleAsync("EN-us");
        Assert.Equal(0, provider.CallCount);
    }

    [Test, DisplayName("manager swaps atomically and raises exactly once")]
    public async Task SuccessfulSwap()
    {
        FakeSnapshot initial = new("app", "en-US");
        FakeSnapshot replacement = new("app", "de-DE");
        TranslationManager manager = new(new ImmediateProvider(_ => replacement), initial);
        int events = 0;
        manager.LocaleChanged += (sender, args) =>
        {
            events++;
            Assert.Same(manager, sender!);
            Assert.Same(initial, args.OldSnapshot);
            Assert.Same(replacement, args.NewSnapshot);
            Assert.Same(replacement, manager.Current, "Swap must happen before notification.");
        };
        await manager.SetLocaleAsync("de-DE");
        Assert.Same(replacement, manager.Current);
        Assert.Equal(1, events);
    }

    [Test, DisplayName("manager provider failure preserves old snapshot")]
    public async Task FailurePreservesCurrent()
    {
        FakeSnapshot initial = new("app", "en-US");
        TranslationManager manager = new(new ThrowingProvider(new InvalidOperationException("load failed")), initial);
        await Assert.ThrowsAsync<InvalidOperationException>(() => manager.SetLocaleAsync("de-DE").AsTask(), "load failed");
        Assert.Same(initial, manager.Current);
    }

    [Test, DisplayName("manager rejects null replacement")]
    public async Task NullReplacement()
    {
        FakeSnapshot initial = new("app", "en-US");
        TranslationManager manager = new(new NullProvider(), initial);
        await Assert.ThrowsAsync<InvalidOperationException>(() => manager.SetLocaleAsync("de-DE").AsTask(), "null snapshot");
        Assert.Same(initial, manager.Current);
    }

    [Test, DisplayName("manager rejects cross-catalog replacement")]
    public Task CrossCatalogReplacement() => InvalidReplacement(new FakeSnapshot("other", "de-DE"), "different catalog");

    [Test, DisplayName("manager rejects blank replacement locale")]
    public Task BlankLocaleReplacement() => InvalidReplacement(new FakeSnapshot("app", ""), "canonical locale");

    [Test, DisplayName("manager rejects noncanonical replacement locale")]
    public Task NoncanonicalLocaleReplacement() => InvalidReplacement(new FakeSnapshot("app", "EN-us"), "canonical locale");

    private static async Task InvalidReplacement(FakeSnapshot replacement, string message)
    {
        FakeSnapshot initial = new("app", "en-US");
        TranslationManager manager = new(new ImmediateProvider(_ => replacement), initial);
        await Assert.ThrowsAsync<InvalidOperationException>(() => manager.SetLocaleAsync("de-DE").AsTask(), message);
        Assert.Same(initial, manager.Current);
    }

    [Test, DisplayName("manager coalesces identical in-flight requests")]
    public async Task CoalescesRequests()
    {
        BlockingProvider provider = new();
        TranslationManager manager = new(provider, new FakeSnapshot("app", "en-US"));
        Task first = manager.SetLocaleAsync("de-DE").AsTask();
        Task second = manager.SetLocaleAsync("DE-de").AsTask();
        await provider.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, provider.CallCount);
        provider.Complete(new FakeSnapshot("app", "de-DE"));
        await Task.WhenAll(first, second);
        Assert.Equal(1, provider.CallCount);
    }

    [Test, DisplayName("manager isolates one caller cancellation")]
    public async Task IsolatesCallerCancellation()
    {
        BlockingProvider provider = new();
        TranslationManager manager = new(provider, new FakeSnapshot("app", "en-US"));
        using CancellationTokenSource canceled = new();
        Task first = manager.SetLocaleAsync("de-DE", canceled.Token).AsTask();
        Task second = manager.SetLocaleAsync("de-DE").AsTask();
        await provider.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        canceled.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => first);
        Assert.False(provider.ProviderToken.IsCancellationRequested, "Shared provider load was canceled with an interested waiter.");
        provider.Complete(new FakeSnapshot("app", "de-DE"));
        await second;
        Assert.Equal("de-DE", manager.CurrentLocale);
    }

    [Test, DisplayName("manager cancels provider after all waiters cancel")]
    public async Task CancelsAfterAllWaiters()
    {
        BlockingProvider provider = new();
        TranslationManager manager = new(provider, new FakeSnapshot("app", "en-US"));
        using CancellationTokenSource a = new();
        using CancellationTokenSource b = new();
        Task first = manager.SetLocaleAsync("de-DE", a.Token).AsTask();
        Task second = manager.SetLocaleAsync("de-DE", b.Token).AsTask();
        await provider.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        a.Cancel();
        b.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => first);
        await Assert.ThrowsAsync<OperationCanceledException>(() => second);
        await provider.ProviderCanceled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("en-US", manager.CurrentLocale);
    }

    [Test, DisplayName("manager serializes different locale loads")]
    public async Task SerializesDifferentLocales()
    {
        // Every load stays open until the test releases it, so an overlapping load is seen without timing assumptions.
        GatedProvider provider = new(locale => new FakeSnapshot("app", locale));
        TranslationManager manager = new(provider, new FakeSnapshot("app", "en-US"));
        Task[] changes = [
            manager.SetLocaleAsync("de-DE").AsTask(),
            manager.SetLocaleAsync("fr-FR").AsTask(),
            manager.SetLocaleAsync("it-IT").AsTask(),
        ];
        for (int load = 1; load <= changes.Length; load++)
        {
            GatedProvider.Load entered = await provider.NextLoadAsync();
            Assert.Equal(load, provider.CallCount, "A load started before the previous one finished.");
            Assert.Equal(1, provider.ActiveCalls, "Two loads ran at once.");
            entered.Release();
        }

        await Task.WhenAll(changes).WaitAsync(DeadlockGuard);
        Assert.Equal(1, provider.MaximumConcurrentCalls);
        Assert.Equal(3, provider.CallCount);
    }

    [Test, DisplayName("manager concurrent transitions have exactly-once event chain")]
    public async Task ConcurrentTransitions()
    {
        ImmediateProvider provider = new(locale => new FakeSnapshot("app", locale));
        TranslationManager manager = new(provider, new FakeSnapshot("app", "en-US"));
        List<TranslationLocaleChangedEventArgs> events = new();
        object gate = new();
        manager.LocaleChanged += (_, args) => { lock (gate) events.Add(args); };
        string[] locales = Enumerable.Range(0, 20).Select(i => "aa-A" + (char)('A' + i)).ToArray();
        await Task.WhenAll(locales.Select(locale => manager.SetLocaleAsync(locale).AsTask())).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(locales.Length, provider.CallCount);
        Assert.Equal(locales.Length, events.Count);
        for (int index = 1; index < events.Count; index++)
            Assert.Same(events[index - 1].NewSnapshot, events[index].OldSnapshot, "Events do not describe one atomic chain.");
        Assert.Same(events[^1].NewSnapshot, manager.Current);
    }

    [Test, DisplayName("manager canceled transition preserves current")]
    public async Task CancellationPreservesCurrent()
    {
        FakeSnapshot initial = new("app", "en-US");
        BlockingProvider provider = new();
        TranslationManager manager = new(provider, initial);
        using CancellationTokenSource source = new();
        Task change = manager.SetLocaleAsync("de-DE", source.Token).AsTask();
        await provider.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        source.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => change);
        Assert.Same(initial, manager.Current);
    }

    [Test, DisplayName("manager resolved active locale is no-op")]
    public async Task ResolvedActiveLocaleNoOp()
    {
        FakeSnapshot initial = new("app", "en-US");
        TranslationManager manager = new(new ImmediateProvider(_ => initial), initial);
        int events = 0;
        manager.LocaleChanged += (_, _) => events++;
        await manager.SetLocaleAsync("unsupported");
        Assert.Same(initial, manager.Current);
        Assert.Equal(0, events);
    }

    [Test, DisplayName("manager publishes snapshots on switch and refresh, never on no-ops")]
    public async Task SnapshotPublications()
    {
        FakeSnapshot initial = new("app", "en-US");
        TranslationManager manager = new(new ImmediateProvider(locale => new FakeSnapshot("app", locale)), initial);
        var published = new List<TranslationSnapshotPublishedEventArgs>();
        int locales = 0;
        var order = new List<string>();
        manager.SnapshotPublished += (_, args) => { published.Add(args); order.Add("published"); };
        manager.SnapshotPublished += (_, _) => throw new InvalidOperationException("subscriber failed");
        manager.LocaleChanged += (_, _) => { locales++; order.Add("locale"); };
        await manager.SetLocaleAsync("en-US");
        Assert.Equal(0, published.Count);
        await manager.SetLocaleAsync("de-DE");
        Assert.Equal(1, published.Count);
        Assert.Same(manager.Current, published[0].Snapshot);
        Assert.True(published[0].Reason == TranslationSnapshotPublishReason.LocaleChanged, "switch reason");
        await manager.RefreshAsync();
        Assert.Equal(2, published.Count);
        Assert.Same(manager.Current, published[1].Snapshot);
        Assert.True(published[1].Reason == TranslationSnapshotPublishReason.Refresh, "refresh reason");
        Assert.Equal(1, locales);
        Assert.True(order.SequenceEqual(["locale", "published", "published"]), "LocaleChanged precedes SnapshotPublished: " + string.Join(",", order));
    }

    [Test, DisplayName("manager notification permits synchronous reentrant switch")]
    public async Task ReentrantNotification()
    {
        TranslationManager manager = new(
            new ImmediateProvider(locale => new FakeSnapshot("app", locale)),
            new FakeSnapshot("app", "en-US"));
        int events = 0;
        manager.LocaleChanged += (_, args) =>
        {
            events++;
            if (args.NewLocale == "de-DE")
                manager.SetLocaleAsync("fr-FR").AsTask().GetAwaiter().GetResult();
        };

        await manager.SetLocaleAsync("de-DE");
        Assert.Equal("fr-FR", manager.CurrentLocale);
        Assert.Equal(2, events);
    }

    [Test, DisplayName("manager isolates throwing notification handlers")]
    public async Task ThrowingNotificationHandler()
    {
        TranslationManager manager = new(
            new ImmediateProvider(locale => new FakeSnapshot("app", locale)),
            new FakeSnapshot("app", "en-US"));
        int laterHandlers = 0;
        manager.LocaleChanged += (_, _) => throw new InvalidOperationException("subscriber failed");
        manager.LocaleChanged += (_, _) => laterHandlers++;

        await manager.SetLocaleAsync("de-DE");
        Assert.Equal("de-DE", manager.CurrentLocale);
        Assert.Equal(1, laterHandlers);
    }

    [Test, DisplayName("manager cancellation wins before commit")]
    public async Task CancellationWinsBeforeCommit()
    {
        FakeSnapshot initial = new("app", "en-US");
        using CancellationTokenSource cancellation = new();
        // The only caller cancels while the manager validates the loaded snapshot: after the load, before the commit.
        CancelOnValidationSnapshot replacement = new("app", "de-DE", cancellation.Cancel);
        GatedProvider provider = new(_ => replacement);
        TranslationManager manager = new(provider, initial);
        Task transition = manager.SetLocaleAsync("de-DE", cancellation.Token).AsTask();

        (await provider.NextLoadAsync()).Release();

        await Assert.ThrowsAsync<OperationCanceledException>(() => transition.WaitAsync(DeadlockGuard));
        Assert.True(replacement.Validated, "The manager did not validate the loaded snapshot.");
        Assert.Same(initial, manager.Current);
    }

    [Test, DisplayName("manager commit wins before caller cancellation")]
    public async Task CommitWinsBeforeCancellation()
    {
        using CancellationTokenSource cancellation = new();
        TranslationManager manager = new(
            new ImmediateProvider(locale => new FakeSnapshot("app", locale)),
            new FakeSnapshot("app", "en-US"));
        manager.LocaleChanged += (_, _) => cancellation.Cancel();

        await manager.SetLocaleAsync("de-DE", cancellation.Token);
        Assert.Equal("de-DE", manager.CurrentLocale);
    }

    [Test, DisplayName("manager synchronous wait does not capture caller context")]
    public void SynchronousWaitDoesNotDeadlock()
    {
        // The load completes on this thread, and only after the manager has awaited it on the caller's thread. Every
        // continuation then runs here inline, unless it captured the caller's context: the non-pumping context drops it
        // and the caller waits forever. No timer or thread-pool thread is involved.
        ContextProbeProvider provider = new();
        Exception? failure = null;
        Thread thread = new(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new NonPumpingSynchronizationContext());
            try
            {
                TranslationManager manager = new(provider, new FakeSnapshot("app", "en-US"));
                manager.SetLocaleAsync("de-DE").AsTask().GetAwaiter().GetResult();
                Assert.Equal("de-DE", manager.CurrentLocale);
            }
            catch (Exception exception)
            {
                failure = exception;
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(null);
            }
        })
        {
            IsBackground = true,
        };

        thread.Start();
        Assert.True(provider.Awaited.Wait(DeadlockGuard), "The manager did not await the provider: " + failure);
        provider.Complete();
        Assert.True(
            thread.Join(DeadlockGuard),
            "SetLocaleAsync deadlocked after capturing a non-pumping synchronization context.");
        if (failure is not null)
            throw new InvalidOperationException("The synchronous locale switch failed.", failure);
    }

    [Test, DisplayName("compiled catalog defensively copies inputs")]
    public void CatalogImmutability()
    {
        TranslationPlaceholderDescriptor[] descriptors =
            [new("count", TextArgumentType.Int, TextArgumentFormat.Grouped)];
        CompiledTranslationDefinition count = new("beta.count", descriptors);
        descriptors[0] = new("other", TextArgumentType.String, TextArgumentFormat.None);
        Assert.Equal("count", count.Placeholders.Span[0].Name);

        CompiledTranslationDefinition[] definitions = [new("alpha.greeting", []), count];
        CompiledTranslationValue[] values = [new(0, "Hello"), new(1, "Count {count}")];
        CompiledTranslationLocale en = new("en", null, values);
        values[0] = new(0, "MUTATED");
        CompiledTranslationLocale[] locales = [en];
        CompiledTranslationCatalog catalog = new("app", "en", definitions, locales);
        definitions[0] = new("changed.key", []);
        locales[0] = new("fr", null, [new(0, "x"), new(1, "{count}")]);
        CompiledTranslationSnapshot snapshot = new(catalog, "en");
        Assert.Equal("Hello", snapshot.Get(new TranslationKey("app", 0, "alpha.greeting")));
        Assert.Equal("alpha.greeting", catalog.Definitions.Span[0].Name);
        Assert.Equal("en", catalog.Locales.Span[0].Locale);
    }

    [Test, DisplayName("compiled catalog validates sorted canonical data")]
    public void CatalogValidation()
    {
        Assert.Throws<ArgumentException>(() => _ = new CompiledTranslationDefinition("bad-name", []));
        Assert.Throws<ArgumentException>(() => _ = new CompiledTranslationDefinition("alpha.greeting",
            [new("z", TextArgumentType.String, TextArgumentFormat.None), new("a", TextArgumentType.String, TextArgumentFormat.None)]));
        Assert.Throws<ArgumentException>(() => _ = new CompiledTranslationDefinition("alpha.greeting",
            [new("x", TextArgumentType.Int, TextArgumentFormat.Fixed1)]));
        Assert.Throws<ArgumentException>(() => _ = new CompiledTranslationLocale("EN-us", null, []));
        Assert.Throws<ArgumentException>(() => _ = new CompiledTranslationLocale("en", null, [new(1, "b"), new(0, "a")]));
        Assert.Throws<ArgumentException>(() => _ = new CompiledTranslationCatalog("App", "en", [new("alpha.greeting", [])],
            [new CompiledTranslationLocale("en", null, [new(0, "Hello")])]));
        Assert.Throws<ArgumentException>(() => _ = new CompiledTranslationCatalog("app", "en",
            [new CompiledTranslationDefinition("beta.count", []), new CompiledTranslationDefinition("alpha.greeting", [])],
            [new CompiledTranslationLocale("en", null, [new(0, "a"), new(1, "b")])]));
        Assert.Throws<ArgumentException>(() => _ = new CompiledTranslationCatalog("app", "en", [new("alpha.greeting", [])],
            [new CompiledTranslationLocale("en", null, [new(1, "unknown")])]));
        Assert.Throws<ArgumentException>(() => _ = new CompiledTranslationCatalog("app", "en", [new("alpha.greeting", [])],
            [new CompiledTranslationLocale("en", null, [])]), "does not define");
    }

    [Test, DisplayName("runtime and external packs share structural BCP 47 validation")]
    public void LocaleTagValidation()
    {
        const string fingerprint = "sha256:0000000000000000000000000000000000000000000000000000000000000000";
        const string markup = "{\"version\":2,\"contracts\":{},\"messages\":{}}";
        string[] invalid = ["en-a", "en-a-b", "en-a-foo-a-bar", "en-US-Latn", "de-1901-1901"];
        foreach (string locale in invalid)
        {
            Assert.Throws<ArgumentException>(() => _ = new CompiledTranslationLocale(locale, null, []));
            Assert.Throws<ArgumentException>(() => _ = TranslationPackContract.CreateRamf2V5("app", locale, fingerprint, [], markup));
        }

        string[] valid = ["de-CH-1901", "en-a-foo-b-bar", "en-x-a", "en-9-foo", "zh-cmn-Hans-CN"];
        foreach (string locale in valid)
        {
            Assert.Equal(locale, new CompiledTranslationLocale(locale, null, []).Locale);
            Assert.Equal(locale, TranslationPackContract.CreateRamf2V5("app", locale, fingerprint, [], markup).Locale);
        }
    }

    [Test, DisplayName("compiled catalog validates fallback graph")]
    public void FallbackValidation()
    {
        CompiledTranslationDefinition[] definitions = [new("alpha.greeting", [])];
        Assert.Throws<ArgumentException>(() => _ = new CompiledTranslationCatalog("app", "en", definitions,
            [new CompiledTranslationLocale("de", null, []), new CompiledTranslationLocale("en", null, [new(0, "Hello")])]), "must declare");
        Assert.Throws<ArgumentException>(() => _ = new CompiledTranslationCatalog("app", "en", definitions,
            [new CompiledTranslationLocale("de", "fr", []), new CompiledTranslationLocale("en", null, [new(0, "Hello")])]), "declared locale");
        Assert.Throws<ArgumentException>(() => _ = new CompiledTranslationCatalog("app", "en", definitions,
            [new CompiledTranslationLocale("de", "fr", []), new CompiledTranslationLocale("en", null, [new(0, "Hello")]), new CompiledTranslationLocale("fr", "de", [])]), "cycle");
        Assert.Throws<ArgumentException>(() => _ = new CompiledTranslationCatalog("app", "en", definitions,
            [new CompiledTranslationLocale("en", "de", [new(0, "Hello")])]), "default locale cannot");
    }

    [Test, DisplayName("snapshot resolves fallback values")]
    public void SnapshotFallback()
    {
        CompiledTranslationCatalog catalog = CreateCatalog();
        CompiledTranslationSnapshot de = new(catalog, "de-DE");
        Assert.Equal("Hallo", de.Get(Key(0, "alpha.greeting")));
        Assert.Equal("Count {count}", de.Get(Key(1, "beta.count")));
        CompiledTranslationSnapshot us = new(catalog, "en-US");
        Assert.Equal("Hello", us.Get(Key(0, "alpha.greeting")));
        Assert.Equal("Total {count}", us.Get(Key(1, "beta.count")));
    }

    [Test, DisplayName("snapshot lookup validates complete O(1) key identity")]
    public void SnapshotKeyIdentity()
    {
        CompiledTranslationSnapshot snapshot = new(CreateCatalog(), "en");
        Assert.True(snapshot.TryGet(Key(0, "alpha.greeting"), out string pattern), "Known key missing.");
        Assert.Equal("Hello", pattern);
        Assert.False(snapshot.TryGet(new TranslationKey("other", 0, "alpha.greeting"), out _), "Cross-catalog key accepted.");
        Assert.False(snapshot.TryGet(Key(1, "alpha.greeting"), out _), "Mismatched ID/name accepted.");
        Assert.False(snapshot.TryGet(Key(999, "alpha.greeting"), out _), "Out-of-range ID accepted.");
        Assert.False(snapshot.TryGet(Key(-1, "alpha.greeting"), out _), "Negative ID accepted.");
    }

    [Test, DisplayName("snapshot formats only exact compiled descriptors")]
    public void SnapshotFormattingContract()
    {
        CompiledTranslationSnapshot snapshot = new(CreateCatalog(), "en-US");
        string expected = "Total " + 1234L.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("en-US"));
        Assert.Equal(expected, snapshot.Format(Key(1, "beta.count"),
            [new TextArgument("count", 1234L, TextArgumentFormat.Grouped)]));
        Assert.Throws<TranslationFormatException>(() => snapshot.Format(Key(1, "beta.count"), []), "requires");
        Assert.Throws<TranslationFormatException>(() => snapshot.Format(Key(1, "beta.count"), [new TextArgument("other", 1L)]), "does not declare");
        Assert.Throws<TranslationFormatException>(() => snapshot.Format(Key(1, "beta.count"), [new TextArgument("count", 1L)]), "does not match");
    }

    [Test, DisplayName("snapshot applies throw missing policy")]
    public void SnapshotMissingThrow() => Assert.Throws<TranslationNotFoundException>(
        () => new CompiledTranslationSnapshot(CreateCatalog(missingKey: MissingTranslationPolicy.Throw), "en").Get(Key(9, "missing.key")), "missing.key");

    [Test, DisplayName("snapshot applies return-key missing policy")]
    public void SnapshotMissingKey() => Assert.Equal("missing.key",
        new CompiledTranslationSnapshot(CreateCatalog(missingKey: MissingTranslationPolicy.ReturnKey), "en").Get(Key(9, "missing.key")));

    [Test, DisplayName("snapshot applies marker missing policy")]
    public void SnapshotMissingMarker() => Assert.Equal("⟦missing.key⟧",
        new CompiledTranslationSnapshot(CreateCatalog(missingKey: MissingTranslationPolicy.ReturnMarker), "en").Format(Key(9, "missing.key"), []));

    [Test, DisplayName("snapshot layers validated replacement values")]
    public void SnapshotReplacement()
    {
        CompiledTranslationValue[] replacements = [new(0, "Howdy")];
        CompiledTranslationSnapshot snapshot = new(CreateCatalog(), "en-US", replacements);
        replacements[0] = new(0, "MUTATED");
        Assert.Equal("Howdy", snapshot.Get(Key(0, "alpha.greeting")));
        Assert.Equal("Total {count}", snapshot.Get(Key(1, "beta.count")));
        Assert.Throws<ArgumentException>(() => _ = new CompiledTranslationSnapshot(CreateCatalog(), "en", [new(2, "bad")]));
        Assert.Throws<ArgumentException>(() => _ = new CompiledTranslationSnapshot(CreateCatalog(), "en", [new(1, "wrong {name}")]));
    }

    [Test, DisplayName("provider resolves parents then default")]
    public async Task ProviderParentResolution()
    {
        CompiledTranslationProvider provider = new(CreateCatalog());
        ITranslationSnapshot snapshot = await provider.GetSnapshotAsync("en-AU");
        Assert.Equal("en", snapshot.Locale);
        Assert.Equal("en-AU", snapshot.RequestedLocale);
        Assert.Equal(LocaleResolution.Parent, snapshot.LocaleResolution);
        Assert.Same(snapshot, await provider.GetSnapshotAsync("EN-au"));
        ITranslationSnapshot exact = await provider.GetSnapshotAsync("en");
        Assert.Equal("en|en|Exact", exact.Locale + "|" + exact.RequestedLocale + "|" + exact.LocaleResolution);
    }

    [Test, DisplayName("manager reports the requested locale and how it resolved")]
    public async Task ManagerRequestedLocale()
    {
        CompiledTranslationProvider provider = new(CreateCatalog());
        // de-AT has no declared parent; CLDR likely subtags match the sibling region de-DE.
        TranslationManager manager = new(provider, await provider.GetSnapshotAsync("de-AT"));
        Assert.Equal("de-DE|de-AT|Related", manager.CurrentLocale + "|" + manager.Current.RequestedLocale + "|" + manager.Current.LocaleResolution);
        ITranslationSnapshot unrelated = await provider.GetSnapshotAsync("fr-CA");
        Assert.Equal("en|fr-CA|Default", unrelated.Locale + "|" + unrelated.RequestedLocale + "|" + unrelated.LocaleResolution);
        var events = new List<string>();
        manager.LocaleChanged += (_, change) => events.Add("changed " + change.NewLocale + " " + change.RequestedLocale + " " + change.LocaleResolution);
        manager.SnapshotPublished += (_, published) => events.Add("published " + published.RequestedLocale + " " + published.LocaleResolution);

        // The same locale for another request: the text is unchanged, but numbers and dates format for the new
        // request, so the switch is published and raises LocaleChanged.
        await manager.SetLocaleAsync("en");
        Assert.Equal("en|Exact", manager.Current.RequestedLocale + "|" + manager.Current.LocaleResolution);
        Assert.Equal("changed en en Exact|published en Exact", string.Join("|", events));
        await manager.SetLocaleAsync("en-US-posix");
        Assert.Equal("changed en en Exact|published en Exact|changed en-US en-US-posix Parent|published en-US-posix Parent", string.Join("|", events));
        await manager.SetLocaleAsync("EN-us-POSIX");
        Assert.Equal(4, events.Count);
    }

    [Test, DisplayName("provider applies exact unsupported policy")]
    public async Task ProviderExactResolution()
    {
        CompiledTranslationProvider provider = new(CreateCatalog(UnsupportedLocalePolicy.Exact));
        await Assert.ThrowsAsync<TranslationNotFoundException>(() => provider.GetSnapshotAsync("en-AU").AsTask(), "not declared");
    }

    [Test, DisplayName("provider applies default unsupported policy")]
    public async Task ProviderDefaultResolution()
    {
        CompiledTranslationProvider provider = new(CreateCatalog(UnsupportedLocalePolicy.Default));
        Assert.Equal("en", (await provider.GetSnapshotAsync("zh-Hant-TW")).Locale);
    }

    [Test, DisplayName("provider resolves an empty (invariant) locale through the unsupported policy")]
    public async Task ProviderEmptyLocale()
    {
        // Under LANG=C the UI culture is invariant and its name is "".
        Assert.Equal(string.Empty, CultureInfo.InvariantCulture.Name);
        CompiledTranslationProvider parents = new(CreateCatalog());
        ITranslationSnapshot snapshot = await parents.GetSnapshotAsync(CultureInfo.InvariantCulture.Name);
        Assert.Equal("en", snapshot.Locale);
        Assert.Equal("|Default", snapshot.RequestedLocale + "|" + snapshot.LocaleResolution);
        Assert.Same(snapshot, await parents.GetSnapshotAsync(""));
        Assert.Equal("en|Exact", (await parents.GetSnapshotAsync("en")).RequestedLocale + "|" + (await parents.GetSnapshotAsync("en")).LocaleResolution);
        Assert.Equal("en", (await new CompiledTranslationProvider(CreateCatalog(UnsupportedLocalePolicy.Default)).GetSnapshotAsync("")).Locale);
        await Assert.ThrowsAsync<TranslationNotFoundException>(
            () => new CompiledTranslationProvider(CreateCatalog(UnsupportedLocalePolicy.Exact)).GetSnapshotAsync("").AsTask(), "not declared");
        // Whitespace is not a locale, and null is still rejected.
        await Assert.ThrowsAsync<ArgumentException>(() => parents.GetSnapshotAsync(" ").AsTask(), "BCP 47");
        await Assert.ThrowsAsync<ArgumentNullException>(() => parents.GetSnapshotAsync(null!).AsTask());
    }

    [Test, DisplayName("manager switches to the default locale for an empty (invariant) locale")]
    public async Task ManagerEmptyLocale()
    {
        CompiledTranslationProvider provider = new(CreateCatalog());
        TranslationManager manager = new(provider, await provider.GetSnapshotAsync("de-DE"));
        int changes = 0;
        manager.LocaleChanged += (_, _) => changes++;
        await manager.SetLocaleAsync(string.Empty);
        Assert.Equal("en", manager.CurrentLocale);
        Assert.Equal(1, changes);
        await manager.SetLocaleAsync(string.Empty);
        Assert.Equal(1, changes);
        await Assert.ThrowsAsync<ArgumentNullException>(() => manager.SetLocaleAsync(null!).AsTask());
    }

    [Test, DisplayName("manager and provider negotiate an ordered preference list with CLDR likely subtags")]
    public async Task ManagerPreferenceList()
    {
        CompiledTranslationProvider provider = new(CreateCatalog());
        TranslationManager manager = new(provider, await provider.GetSnapshotAsync("en"));
        // de-CH matches the declared de-DE (the likely region of de); invalid and unmatched entries are skipped.
        await manager.SetLocaleFromPreferencesAsync(["C", "fr-FR", "de_CH.UTF-8", "en"]);
        Assert.Equal("de-DE", manager.CurrentLocale);
        await ((ITranslationManager)manager).SetLocaleFromPreferencesAsync(["en-GB"]);
        Assert.Equal("en", manager.CurrentLocale);
        Assert.Equal("en", provider.NegotiateLocale(["it", "ja"]));
        Assert.Equal("en-US", provider.NegotiateLocale(["en-US"]));
        // A single requested locale resolves the same way under ParentsThenDefault.
        Assert.Equal("de-DE", (await provider.GetSnapshotAsync("de-AT")).Locale);
        Assert.Equal("de-DE", (await provider.GetSnapshotAsync("de")).Locale);
        Assert.Equal("de-DE", (await provider.GetSnapshotAsync("de_DE")).Locale);
        await Assert.ThrowsAsync<ArgumentNullException>(() => manager.SetLocaleFromPreferencesAsync(null!).AsTask());
        Assert.Equal("de-DE", LocaleNegotiation.Match("de-CH", ["en", "de-DE"]));
        Assert.Equal(null, LocaleNegotiation.Match("fr", ["en", "de-DE"]));
        // Removing subtags keeps the likely script: no Cyrillic sr for sr-Latn-RS, no Simplified zh for zh-TW.
        Assert.Equal(null, LocaleNegotiation.Match("sr-Latn-RS", ["en", "sr"]));
        Assert.Equal(null, LocaleNegotiation.Match("zh-TW", ["en", "zh"]));
        Assert.Equal("tlh", LocaleNegotiation.Match("tlh-x-klingon", ["en", "tlh"]));
        Assert.Equal("en", LocaleNegotiation.Negotiate(["sr-Latn-RS", "en"], ["en", "sr"], "sr"));
        // Legacy codes match their replacements; und matches nothing.
        Assert.Equal("fil", LocaleNegotiation.Match("tl", ["en", "fil"]));
        Assert.Equal("sr-Latn", LocaleNegotiation.Match("sh", ["sr", "sr-Latn"]));
        Assert.Equal(null, LocaleNegotiation.Match("und", ["en", "de"]));
        Assert.Equal("de", LocaleNegotiation.Negotiate(["und", "de"], ["en", "de"], "en"));
        Assert.Equal("en", LocaleNegotiation.Negotiate([], ["en", "de"], "en"));
        Assert.Throws<ArgumentException>(() => LocaleNegotiation.Negotiate(["de"], ["en", "not a tag"], "en"));
    }

    [Test, DisplayName("a pseudo-locale is chosen only by its own tag, never by fallback or negotiation (#212)")]
    public async Task PseudoLocalesOnlyByTag()
    {
        // rax.json baseLocale "de", locales ["de"], pseudoLocales ["en-XA", "ar-XB"]: a development build adds both,
        // falling back to the base locale; a release build declares de alone.
        static CompiledTranslationCatalog Catalog(bool pseudo, params CompiledTranslationLocale[] extra) => new(
            "app", "de", [new CompiledTranslationDefinition("ok", [])],
            new CompiledTranslationLocale[]
            {
                new("de", null, [new(0, "Verstanden")]),
            }
            .Concat(pseudo
                ? [new("en-XA", "de", [new(0, "[Ṽééŕśťààńďééń]")]), new("ar-XB", "de", [new(0, "[‮Verstanden‬]")])]
                : [])
            .Concat(extra)
            .OrderBy(static locale => locale.Locale, StringComparer.Ordinal).ToArray(), UnsupportedLocalePolicy.ParentsThenDefault, MissingTranslationPolicy.Throw);

        CompiledTranslationProvider debug = new(Catalog(pseudo: true)), release = new(Catalog(pseudo: false));
        foreach (string requested in new[] { "en-US", "en", "en-GB", "en-Latn-XA", "en-XA-x-test", "ar", "ar-EG", "fr" })
        {
            ITranslationSnapshot debugSnapshot = await debug.GetSnapshotAsync(requested), releaseSnapshot = await release.GetSnapshotAsync(requested);
            Assert.Equal("de", debugSnapshot.Locale, requested);
            Assert.Equal(releaseSnapshot.Locale + "|" + releaseSnapshot.LocaleResolution,
                debugSnapshot.Locale + "|" + debugSnapshot.LocaleResolution, requested);
            Assert.Equal(release.NegotiateLocale([requested]), debug.NegotiateLocale([requested]), requested);
        }

        TranslationManager manager = new(debug, await debug.GetSnapshotAsync("de"));
        await manager.SetLocaleAsync("en-US");
        Assert.Equal("de", manager.CurrentLocale);
        Assert.Equal("Verstanden", manager.Current.Get(new TranslationKey("app", 0, "ok")));
        // The pseudo-locales by their own tag, in any case.
        await manager.SetLocaleAsync("en-XA");
        Assert.Equal("en-XA", manager.CurrentLocale);
        Assert.Equal("[Ṽééŕśťààńďééń]", manager.Current.Get(new TranslationKey("app", 0, "ok")));
        await manager.SetLocaleAsync("ar-xb");
        Assert.Equal("ar-XB", manager.CurrentLocale);
        await manager.SetLocaleAsync("EN_xa");
        Assert.Equal("en-XA", manager.CurrentLocale);

        // Negotiation skips them unless a preference names one.
        Assert.Equal("de", debug.NegotiateLocale(["en-US", "en", "en-GB"]));
        Assert.Equal("en-XA", debug.NegotiateLocale(["en-US", "en-XA", "de"]));
        Assert.Equal("ar-XB", debug.NegotiateLocale(["ar-EG", "ar-XB"]));
        await manager.SetLocaleFromPreferencesAsync(["en-GB", "en"]);
        Assert.Equal("de", manager.CurrentLocale);
        Assert.Equal("de", LocaleNegotiation.Negotiate(["en-US"], ["de", "en-XA", "ar-XB"], "de"));
        Assert.Equal("en-XA", LocaleNegotiation.Negotiate(["en-xa"], ["de", "en-XA"], "de"));
        Assert.Equal(null, LocaleNegotiation.Match("en", ["de", "en-XA"]));
        Assert.Equal("en-XA", LocaleNegotiation.Match("en-XA", ["de", "en-XA"]));

        // A catalog with real English: English always wins over the pseudo-locale for an English request.
        CompiledTranslationProvider english = new(Catalog(pseudo: true,
            new CompiledTranslationLocale("en", "de", [new(0, "Understood")]), new CompiledTranslationLocale("en-GB", "en", [])));
        Assert.Equal("en", (await english.GetSnapshotAsync("en-US")).Locale);
        Assert.Equal("en-GB", (await english.GetSnapshotAsync("en-AU")).Locale);
        Assert.Equal("en-XA", (await english.GetSnapshotAsync("en-XA")).Locale);
        Assert.Equal("en", english.NegotiateLocale(["en-US", "en-XA"]));
        Assert.Equal("en-XA", english.NegotiateLocale(["en-XA", "en"]));

        // An overlay-added locale never falls back to a pseudo-locale.
        Assert.Equal(null, LocaleRequestResolver.NearestParent("en-AU", ["de", "en-XA"]));
        Assert.Equal("en", LocaleRequestResolver.NearestParent("en-AU", ["de", "en", "en-XA"]));
    }

    [Test, DisplayName("provider caches and coalesces canonical locale")]
    public async Task ProviderCoalescing()
    {
        SnapshotFactoryProbe factory = new(block: true);
        CompiledTranslationProvider provider = new(CreateCatalog(), snapshotFactory: factory);
        Task<ITranslationSnapshot> a = provider.GetSnapshotAsync("en-AU").AsTask();
        Task<ITranslationSnapshot> b = provider.GetSnapshotAsync("en").AsTask();
        await factory.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, factory.CallCount);
        factory.Release();
        ITranslationSnapshot[] snapshots = await Task.WhenAll(a, b);
        // One composition serves both requests; en-AU is a view of the one en snapshot that records its request and
        // formats numbers and dates for en-AU.
        Assert.Equal("en|en-AU|Parent", snapshots[0].Locale + "|" + snapshots[0].RequestedLocale + "|" + snapshots[0].LocaleResolution);
        Assert.Equal(("en", "en"), (snapshots[1].Locale, snapshots[1].RequestedLocale));
        Assert.Same(snapshots[1], await provider.GetSnapshotAsync("en"));
        Assert.Same(snapshots[0], await provider.GetSnapshotAsync("en-au"));
        Assert.Equal(1, factory.CallCount);
    }

    [Test, DisplayName("provider isolates a canceled coalesced caller")]
    public async Task ProviderCancellationIsolation()
    {
        SnapshotFactoryProbe factory = new(block: true);
        CompiledTranslationProvider provider = new(CreateCatalog(), snapshotFactory: factory);
        using CancellationTokenSource canceled = new();
        Task<ITranslationSnapshot> first = provider.GetSnapshotAsync("en", canceled.Token).AsTask();
        Task<ITranslationSnapshot> second = provider.GetSnapshotAsync("en").AsTask();
        await factory.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        canceled.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => first);
        factory.Release();
        ITranslationSnapshot snapshot = await second;
        Assert.Equal("en", snapshot.Locale);
        Assert.Equal(1, factory.CallCount);
    }

    [Test, DisplayName("provider retries after factory failure")]
    public async Task ProviderFailureRetry()
    {
        SnapshotFactoryProbe factory = new(failFirst: true);
        CompiledTranslationProvider provider = new(CreateCatalog(), snapshotFactory: factory);
        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.GetSnapshotAsync("en").AsTask(), "factory failed");
        Assert.Equal("en", (await provider.GetSnapshotAsync("en")).Locale);
        Assert.Equal(2, factory.CallCount);
    }

    [Test, DisplayName("provider rejects invalid factory snapshot")]
    public async Task ProviderFactoryValidation()
    {
        CompiledTranslationProvider provider = new(CreateCatalog(), snapshotFactory: new InvalidSnapshotFactory());
        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.GetSnapshotAsync("en").AsTask(), "different catalog or locale");
    }

    [Test, DisplayName("snapshot resolves allowed extras only through dynamic keys")]
    public void AllowedExtraDynamicLookup()
    {
        CompiledTranslationDefinition canonical = new("alpha.greeting", []);
        CompiledTranslationDefinition extra = new("gamma.extra", [], isCanonical: false);
        CompiledTranslationCatalog catalog = new(
            "app", "en", [canonical, extra],
            [
                new CompiledTranslationLocale("de", "en", [new(1, "Nur Deutsch")]),
                new CompiledTranslationLocale("de-DE", "de", []),
                new CompiledTranslationLocale("en", null, [new(0, "Hello")]),
            ], missingKey: MissingTranslationPolicy.ReturnKey);

        TranslationKey dynamicExtra = new("app", CompiledTranslationCatalog.DynamicKeyId, "gamma.extra");
        Assert.Equal("Nur Deutsch", new CompiledTranslationSnapshot(catalog, "de").Get(dynamicExtra));
        Assert.Equal("Nur Deutsch", new CompiledTranslationSnapshot(catalog, "de-DE").Get(dynamicExtra));
        Assert.Equal("gamma.extra", new CompiledTranslationSnapshot(catalog, "en").Get(dynamicExtra));
        Assert.False(new CompiledTranslationSnapshot(catalog, "de").TryGet(new TranslationKey("app", 0, "gamma.extra"), out _),
            "A nonnegative canonical ID/name mismatch was accepted.");

        Assert.Throws<ArgumentException>(() => _ = new CompiledTranslationCatalog("app", "en", [canonical, extra],
            [new CompiledTranslationLocale("en", null, [new(0, "Hello"), new(1, "Extra")])]));
        Assert.Throws<ArgumentException>(() => _ = new CompiledTranslationCatalog("app", "en", [canonical, extra],
            [new CompiledTranslationLocale("en", null, [new(0, "Hello")])]));
        Assert.Throws<ArgumentException>(() => _ = new CompiledTranslationCatalog("app", "en", [extra, canonical],
            [new CompiledTranslationLocale("en", null, [new(1, "Hello")])]));
    }

    [Test, DisplayName("snapshot finds keys by name and describes their placeholders")]
    public void NameLookup()
    {
        CompiledTranslationCatalog catalog = new(
            "app", "en",
            [
                new CompiledTranslationDefinition("help_usage", []),
                new CompiledTranslationDefinition("help_with_count",
                    [
                        new TranslationPlaceholderDescriptor("command", TextArgumentType.String, TextArgumentFormat.None),
                        new TranslationPlaceholderDescriptor("count", TextArgumentType.Int, TextArgumentFormat.Plain),
                    ]),
                new CompiledTranslationDefinition("zeta_extra", [], isCanonical: false),
            ],
            [
                new CompiledTranslationLocale("de", "en", [new(0, "Aufruf"), new(2, "Nur Deutsch")]),
                new CompiledTranslationLocale("en", null, [new(0, "Usage"), new(1, "{command} {count}")]),
            ]);
        ITranslationSnapshot snapshot = new CompiledTranslationSnapshot(catalog, "de");

        // The key name and the dotted message path both find the canonical key.
        Assert.True(snapshot.TryGetKey("help_usage", out TranslationKey byName), "The key name was not found.");
        Assert.True(snapshot.TryGetKey("help.usage", out TranslationKey byPath), "The dotted path was not found.");
        Assert.Equal(new TranslationKey("app", 0, "help_usage"), byName);
        Assert.Equal(byName, byPath);
        Assert.Equal("Aufruf", snapshot.Get(byPath));
        Assert.True(snapshot.TryGetKey("help.with_count", out TranslationKey withCount), "A mixed path was not found.");
        Assert.Equal(1, withCount.Id);
        // Locale extras resolve through the dynamic key.
        Assert.True(snapshot.TryGetKey("zeta.extra", out TranslationKey extra), "The extra was not found.");
        Assert.Equal(CompiledTranslationCatalog.DynamicKeyId, extra.Id);
        Assert.Equal("Nur Deutsch", snapshot.Get(extra));
        Assert.False(snapshot.TryGetKey("help.missing", out TranslationKey missing), "An unknown name was found.");
        Assert.Equal(default, missing);
        Assert.False(snapshot.TryGetKey("Help.Usage", out _), "Name lookup ignored case.");

        // Placeholders come back ordered by name for building arguments.
        Assert.True(snapshot.TryGetPlaceholders(withCount, out ReadOnlyMemory<TranslationPlaceholderDescriptor> placeholders), "No placeholders.");
        Assert.Equal("command:String|count:Int",
            string.Join("|", placeholders.ToArray().Select(static item => item.Name + ":" + item.Type)));
        Assert.Equal("Usage 3", new CompiledTranslationSnapshot(catalog, "en").Format(withCount,
            [new TextArgument("command", "Usage"), new TextArgument("count", 3)]));
        Assert.True(snapshot.TryGetPlaceholders(byName, out placeholders) && placeholders.IsEmpty, "help_usage declares placeholders.");
        Assert.False(snapshot.TryGetPlaceholders(new TranslationKey("app", 7, "nope"), out _), "An unknown key has placeholders.");
        Assert.False(snapshot.TryGetPlaceholders(new TranslationKey("other", 0, "help_usage"), out _), "A foreign key has placeholders.");

        // Other snapshots keep the default: no name lookup.
        ITranslationSnapshot fake = new FakeSnapshot("app", "en");
        Assert.False(fake.TryGetKey("help.usage", out _), "The default implementation found a key.");
        Assert.False(fake.TryGetPlaceholders(byName, out _), "The default implementation described a key.");
    }

    [Test, DisplayName("compiled public memory cannot mutate snapshot state")]
    public void PublicMemoryIsolation()
    {
        CompiledTranslationCatalog catalog = CreateCatalog();

        ReadOnlyMemory<CompiledTranslationDefinition> definitions = catalog.Definitions;
        Assert.True(MemoryMarshal.TryGetArray(definitions, out ArraySegment<CompiledTranslationDefinition> definitionArray),
            "Definitions memory did not expose an array for adversarial mutation.");
        definitionArray.Array![definitionArray.Offset] = new CompiledTranslationDefinition("changed.key", []);

        ReadOnlyMemory<CompiledTranslationLocale> locales = catalog.Locales;
        Assert.True(MemoryMarshal.TryGetArray(locales, out ArraySegment<CompiledTranslationLocale> localeArray),
            "Locales memory did not expose an array for adversarial mutation.");
        localeArray.Array![localeArray.Offset] = new CompiledTranslationLocale("fr", "en", []);

        CompiledTranslationDefinition count = catalog.Definitions.Span[1];
        ReadOnlyMemory<TranslationPlaceholderDescriptor> placeholders = count.Placeholders;
        Assert.True(MemoryMarshal.TryGetArray(placeholders, out ArraySegment<TranslationPlaceholderDescriptor> placeholderArray),
            "Placeholder memory did not expose an array for adversarial mutation.");
        placeholderArray.Array![placeholderArray.Offset] = new TranslationPlaceholderDescriptor(
            "other", TextArgumentType.String, TextArgumentFormat.None);

        CompiledTranslationLocale en = catalog.Locales.Span[1];
        ReadOnlyMemory<CompiledTranslationValue> values = en.Values;
        Assert.True(MemoryMarshal.TryGetArray(values, out ArraySegment<CompiledTranslationValue> valueArray),
            "Values memory did not expose an array for adversarial mutation.");
        valueArray.Array![valueArray.Offset] = new CompiledTranslationValue(0, "MUTATED");

        CompiledTranslationSnapshot snapshot = new(catalog, "en");
        Assert.Equal("alpha.greeting", catalog.Definitions.Span[0].Name);
        Assert.Equal("de-DE", catalog.Locales.Span[0].Locale);
        Assert.Equal("count", catalog.Definitions.Span[1].Placeholders.Span[0].Name);
        Assert.Equal("Hello", snapshot.Get(Key(0, "alpha.greeting")));
        Assert.Equal("Count {count}", snapshot.Get(Key(1, "beta.count")));
    }

    [Test, DisplayName("provider abandons canceled blocked factory and retries independently")]
    public async Task ProviderAbandonsCanceledFactory()
    {
        AbandoningFactory factory = new();
        CompiledTranslationProvider provider = new(CreateCatalog(), snapshotFactory: factory);
        using CancellationTokenSource cancellation = new();
        Task<ITranslationSnapshot> abandoned = provider.GetSnapshotAsync("en", cancellation.Token).AsTask();
        await factory.FirstStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancellation.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => abandoned);
        await factory.FirstTokenCanceled.Task.WaitAsync(TimeSpan.FromSeconds(5));

        ITranslationSnapshot replacement = await provider.GetSnapshotAsync("en").AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("en", replacement.Locale);
        Assert.Equal(2, factory.CallCount);
        factory.ReleaseFirst();
    }

    [Test, DisplayName("compiled catalog WithOptions captures immutable policies")]
    public async Task CatalogWithOptions()
    {
        CompiledTranslationCatalog original = CreateCatalog();
        Assert.Same(original, original.WithOptions(null));
        Assert.Same(original, original.WithOptions(new TranslationOptions()));

        TranslationOptions options = new()
        {
            UnsupportedLocale = UnsupportedLocalePolicy.Exact,
            MissingKey = MissingTranslationPolicy.ReturnMarker,
        };
        CompiledTranslationCatalog changed = original.WithOptions(options);
        Assert.Equal(UnsupportedLocalePolicy.Exact, changed.UnsupportedLocale);
        Assert.Equal(MissingTranslationPolicy.ReturnMarker, changed.MissingKey);
        Assert.Equal(UnsupportedLocalePolicy.ParentsThenDefault, original.UnsupportedLocale);
        Assert.Equal(MissingTranslationPolicy.Throw, original.MissingKey);
        await Assert.ThrowsAsync<TranslationNotFoundException>(() => new CompiledTranslationProvider(changed)
            .GetSnapshotAsync("zh-Hant").AsTask());
        ITranslationSnapshot snapshot = await new CompiledTranslationProvider(changed).GetSnapshotAsync("en");
        Assert.Equal("⟦missing.key⟧", snapshot.Get(Key(99, "missing.key")));

        Assert.Throws<ArgumentException>(() => original.WithOptions(new TranslationOptions { UnsupportedLocale = (UnsupportedLocalePolicy)999 }));
        Assert.Throws<ArgumentException>(() => original.WithOptions(new TranslationOptions { UnsupportedLocale = UnsupportedLocalePolicy.Exact, MissingKey = (MissingTranslationPolicy)999 }));
    }

    private static TranslationKey Key(int id, string name) => new("app", id, name);

    private static CompiledTranslationCatalog CreateCatalog(
        UnsupportedLocalePolicy unsupported = UnsupportedLocalePolicy.ParentsThenDefault,
        MissingTranslationPolicy missingKey = MissingTranslationPolicy.Throw) => new(
            "app", "en",
            [
                new CompiledTranslationDefinition("alpha.greeting", []),
                new CompiledTranslationDefinition("beta.count",
                    [new TranslationPlaceholderDescriptor("count", TextArgumentType.Int, TextArgumentFormat.Grouped)]),
            ],
            [
                new CompiledTranslationLocale("de-DE", "en", [new(0, "Hallo")]),
                new CompiledTranslationLocale("en", null, [new(0, "Hello"), new(1, "Count {count}")]),
                new CompiledTranslationLocale("en-US", "en", [new(1, "Total {count}")]),
            ], unsupported, missingKey);

    private sealed class FakeSnapshot : ITranslationSnapshot
    {
        internal FakeSnapshot(string catalog, string locale) { Catalog = catalog; Locale = locale; }
        public string Catalog { get; }
        public string Locale { get; }
        public bool TryGet(TranslationKey key, out string pattern) { pattern = string.Empty; return false; }
        public string Get(TranslationKey key) => throw new TranslationNotFoundException(key.Name);
        public string Format(TranslationKey key, ReadOnlySpan<TextArgument> arguments) => Get(key);
    }

    private sealed class ImmediateProvider : ITranslationProvider
    {
        private readonly Func<string, ITranslationSnapshot> _factory;
        internal ImmediateProvider(Func<string, ITranslationSnapshot> factory) => _factory = factory;
        internal int CallCount;
        public ValueTask<ITranslationSnapshot> GetSnapshotAsync(string requestedLocale, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Interlocked.Increment(ref CallCount);
            return ValueTask.FromResult(_factory(requestedLocale));
        }
    }

    private sealed class GatedProvider : ITranslationProvider
    {
        private readonly Func<string, ITranslationSnapshot> _factory;
        private readonly Channel<Load> _loads = Channel.CreateUnbounded<Load>();
        private int _active;
        internal int CallCount;
        internal int MaximumConcurrentCalls;

        internal GatedProvider(Func<string, ITranslationSnapshot> factory) => _factory = factory;

        internal int ActiveCalls => Volatile.Read(ref _active);

        /// <summary>Waits until the manager has started the next load; the load returns when the test releases it.</summary>
        internal async Task<Load> NextLoadAsync() => await _loads.Reader.ReadAsync().AsTask().WaitAsync(DeadlockGuard);

        public async ValueTask<ITranslationSnapshot> GetSnapshotAsync(string requestedLocale, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref CallCount);
            int active = Interlocked.Increment(ref _active);
            int observed;
            while ((observed = Volatile.Read(ref MaximumConcurrentCalls)) < active &&
                Interlocked.CompareExchange(ref MaximumConcurrentCalls, active, observed) != observed)
            {
            }

            try
            {
                // Without RunContinuationsAsynchronously, the manager continues on the releasing test thread.
                Load load = new();
                _loads.Writer.TryWrite(load);
                await load.Released.Task.ConfigureAwait(false);
                return _factory(requestedLocale);
            }
            finally { Interlocked.Decrement(ref _active); }
        }

        internal sealed class Load
        {
            internal TaskCompletionSource Released { get; } = new();
            internal void Release() => Released.TrySetResult();
        }
    }

    // A provider whose load completes only when the test calls Complete, after the manager awaited it.
    private sealed class ContextProbeProvider : ITranslationProvider, IValueTaskSource<ITranslationSnapshot>
    {
        private ManualResetValueTaskSourceCore<ITranslationSnapshot> _core;
        private string? _locale;

        internal ManualResetEventSlim Awaited { get; } = new();

        public ValueTask<ITranslationSnapshot> GetSnapshotAsync(string requestedLocale, CancellationToken cancellationToken = default)
        {
            _locale = requestedLocale;
            return new ValueTask<ITranslationSnapshot>(this, _core.Version);
        }

        internal void Complete() => _core.SetResult(new FakeSnapshot("app", _locale!));

        public ITranslationSnapshot GetResult(short token) => _core.GetResult(token);
        public ValueTaskSourceStatus GetStatus(short token) => _core.GetStatus(token);

        public void OnCompleted(Action<object?> continuation, object? state, short token, ValueTaskSourceOnCompletedFlags flags)
        {
            // The core captures the caller's synchronization context here when the await does not opt out of it.
            _core.OnCompleted(continuation, state, token, flags);
            Awaited.Set();
        }
    }

    private sealed class CancelOnValidationSnapshot : ITranslationSnapshot
    {
        private readonly string _catalog;
        private readonly Action _cancel;
        private int _validated;

        internal CancelOnValidationSnapshot(string catalog, string locale, Action cancel)
        {
            _catalog = catalog;
            Locale = locale;
            _cancel = cancel;
        }

        internal bool Validated => Volatile.Read(ref _validated) != 0;

        // The manager reads the catalog to validate a loaded snapshot before committing it.
        public string Catalog
        {
            get
            {
                if (Interlocked.Exchange(ref _validated, 1) == 0)
                    _cancel();
                return _catalog;
            }
        }

        public string Locale { get; }
        public bool TryGet(TranslationKey key, out string pattern) { pattern = string.Empty; return false; }
        public string Get(TranslationKey key) => throw new TranslationNotFoundException(key.Name);
        public string Format(TranslationKey key, ReadOnlySpan<TextArgument> arguments) => Get(key);
    }

    private sealed class NonPumpingSynchronizationContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback callback, object? state)
        {
            // Intentionally do not dispatch: captured continuations would deadlock
            // the thread that synchronously waits in the regression test.
        }
    }

    private sealed class ThrowingProvider : ITranslationProvider
    {
        private readonly Exception _exception;
        internal ThrowingProvider(Exception exception) => _exception = exception;
        public ValueTask<ITranslationSnapshot> GetSnapshotAsync(string requestedLocale, CancellationToken cancellationToken = default) =>
            ValueTask.FromException<ITranslationSnapshot>(_exception);
    }

    private sealed class NullProvider : ITranslationProvider
    {
        public ValueTask<ITranslationSnapshot> GetSnapshotAsync(string requestedLocale, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<ITranslationSnapshot>(null!);
    }

    private sealed class BlockingProvider : ITranslationProvider
    {
        private readonly TaskCompletionSource<ITranslationSnapshot> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<bool> Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<bool> ProviderCanceled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int CallCount;
        internal CancellationToken ProviderToken;

        public async ValueTask<ITranslationSnapshot> GetSnapshotAsync(string requestedLocale, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref CallCount);
            ProviderToken = cancellationToken;
            Started.TrySetResult(true);
            try
            {
                return await _completion.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                ProviderCanceled.TrySetResult(true);
                throw;
            }
        }

        internal void Complete(ITranslationSnapshot snapshot) => _completion.TrySetResult(snapshot);
    }

    private sealed class SnapshotFactoryProbe : ITranslationSnapshotFactory
    {
        private readonly bool _block;
        private readonly bool _failFirst;
        private readonly TaskCompletionSource<bool> _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal SnapshotFactoryProbe(bool block = false, bool failFirst = false) { _block = block; _failFirst = failFirst; }
        internal TaskCompletionSource<bool> Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int CallCount;

        public async ValueTask<ITranslationSnapshot> CreateSnapshotAsync(
            CompiledTranslationCatalog catalog, string canonicalLocale, ITextValueFormatter valueFormatter, CancellationToken cancellationToken)
        {
            int call = Interlocked.Increment(ref CallCount);
            Started.TrySetResult(true);
            if (_block) await _release.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            if (_failFirst && call == 1) throw new InvalidOperationException("factory failed");
            return new CompiledTranslationSnapshot(catalog, canonicalLocale, valueFormatter);
        }

        internal void Release() => _release.TrySetResult(true);
    }

    private sealed class InvalidSnapshotFactory : ITranslationSnapshotFactory
    {
        public ValueTask<ITranslationSnapshot> CreateSnapshotAsync(
            CompiledTranslationCatalog catalog, string canonicalLocale, ITextValueFormatter valueFormatter, CancellationToken cancellationToken) =>
            ValueTask.FromResult<ITranslationSnapshot>(new FakeSnapshot("other", canonicalLocale));
    }

    private sealed class AbandoningFactory : ITranslationSnapshotFactory
    {
        private readonly TaskCompletionSource<bool> _firstRelease = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<bool> FirstStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<bool> FirstTokenCanceled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int CallCount;

        public async ValueTask<ITranslationSnapshot> CreateSnapshotAsync(
            CompiledTranslationCatalog catalog, string canonicalLocale, ITextValueFormatter valueFormatter, CancellationToken cancellationToken)
        {
            int call = Interlocked.Increment(ref CallCount);
            if (call == 1)
            {
                using CancellationTokenRegistration registration = cancellationToken.Register(() => FirstTokenCanceled.TrySetResult(true));
                FirstStarted.TrySetResult(true);
                await _firstRelease.Task.ConfigureAwait(false);
            }

            return new CompiledTranslationSnapshot(catalog, canonicalLocale, valueFormatter);
        }

        internal void ReleaseFirst() => _firstRelease.TrySetResult(true);
    }

}
