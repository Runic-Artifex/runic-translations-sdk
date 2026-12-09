using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using RunicArtifex.Translations.Compiler.Generation;
using TUnit.Core;

namespace RunicArtifex.Translations.Compiler.Tests;

// An application catalog and a library catalog in one page or server process: the shared locale channel, one request
// storage for runWithLocale, and references of both catalogs resolved by one resolver.
[Category("ramf2-semantic-v5"), NotInParallel]
internal sealed class Ramf2EsmCompositionTests
{
    private const string AppEnglish = "title = Shop\ntotal =\n  .input {$amount :number}\n  {{Total {$amount}}}\nsaved = Saved {$name}\n";
    private const string AppGerman = "title = Laden\ntotal =\n  .input {$amount :number}\n  {{Summe {$amount}}}\nsaved = {$name} gespeichert\n";
    private const string AppFrench = "title = Boutique\ntotal =\n  .input {$amount :number}\n  {{Total {$amount}}}\nsaved = {$name} enregistré\n";
    private const string LibraryEnglish = "grid_empty = No rows\ngrid_rows =\n  .input {$count :integer}\n  {{{$count} rows}}\ntoo_long =\n  .input {$maximum :integer}\n  {{At most {$maximum} characters}}\n";
    private const string LibraryGerman = "grid_empty = Keine Zeilen\ngrid_rows =\n  .input {$count :integer}\n  {{{$count} Zeilen}}\ntoo_long =\n  .input {$maximum :integer}\n  {{Höchstens {$maximum} Zeichen}}\n";

    internal static IReadOnlyList<TranslationGeneratedOutput> App() => TranslationOutputRenderer.RenderRamf2V5EsmModules(
        Ramf2EsmV5Tests.CompileProject("shop", "en", ["en", "de", "fr"], false, ("en", AppEnglish), ("de", AppGerman), ("fr", AppFrench)));

    internal static IReadOnlyList<TranslationGeneratedOutput> Library(string? extra = null) => TranslationOutputRenderer.RenderRamf2V5EsmModules(
        Ramf2EsmV5Tests.CompileProject("acme-grid", "en", ["en", "de"], false, ("en", LibraryEnglish + extra), ("de", LibraryGerman + extra)));

    [Test, DisplayName("RAMF2 v5 ESM catalogs follow one shared locale, and one runWithLocale per request")]
    public void SharedLocale()
    {
        string directory = Ramf2EsmV5Tests.Write(App().Concat(Library()).ToArray());
        try
        {
            string script = Path.Combine(directory, "test.mjs");
            File.WriteAllText(script, """
                import { m as app } from "./shop.esm-v5/messages.js";
                import { m as grid } from "./acme-grid.esm-v5/messages.js";
                import * as appRuntime from "./shop.esm-v5/runtime.js";
                import * as gridRuntime from "./acme-grid.esm-v5/runtime.js";
                import { runWithLocale, getRequestLocale } from "./shop.esm-v5/server.js";
                import * as gridServer from "./acme-grid.esm-v5/server.js";
                const check = (condition, message) => { if (!condition) throw new Error(message); };
                const equal = (actual, expected, message) => check(actual === expected, `${message}: ${JSON.stringify(actual)} !== ${JSON.stringify(expected)}`);

                // Nothing set: the base locale (no document in Bun).
                equal(app.title(), "Shop", "app base"); equal(grid.grid_empty(), "No rows", "library base");

                // One shared resolver drives both catalogs; each resolves the requested tag under its own locales.
                let requested = "de-CH";
                const remove = appRuntime.configureSharedLocaleResolver(() => requested);
                equal(app.title(), "Laden", "app de"); equal(grid.grid_empty(), "Keine Zeilen", "library de");
                equal(appRuntime.getLocale(), "de", "app locale"); equal(gridRuntime.getLocale(), "de", "library locale");
                equal(gridRuntime.getRequestedLocale(), "de-CH", "library requested");
                // Numbers follow the requested region in both catalogs.
                // Swiss grouping (an apostrophe, U+2019 or U+0027 by ICU version), not German "1.234".
                const swiss = /^1['’]234/;
                check(swiss.test(app.total({ amount: "1234.5" }).slice(6)), "app Swiss number: " + app.total({ amount: "1234.5" }));
                check(swiss.test(grid.grid_rows({ count: 1234 })), "library Swiss number: " + grid.grid_rows({ count: 1234 }));
                requested = "fr";
                equal(app.title(), "Boutique", "app fr"); equal(grid.grid_empty(), "No rows", "library fr falls back under its policy");

                // A catalog's own resolver wins over the shared one, for that catalog only.
                const own = gridRuntime.configureLocaleResolver(() => "de");
                equal(grid.grid_empty(), "Keine Zeilen", "library own resolver"); equal(app.title(), "Boutique", "app keeps the shared locale");
                own(); equal(grid.grid_empty(), "No rows", "own resolver removed");

                // The channel is one object on globalThis, shaped as the runtimes' protocol.
                const channel = globalThis[Symbol.for("rax.translations.locale")];
                check(channel.version === 1 && typeof channel.resolver === "function", "channel shape");
                remove(); equal(channel.resolver, null, "shared resolver removed"); equal(app.title(), "Shop", "app back to base");

                // One storage for the process: the application's runWithLocale is also the library's request locale, and
                // concurrent requests keep their own locale across awaits.
                check(gridServer.runWithLocale !== runWithLocale, "two server modules");
                const shared = appRuntime.configureSharedLocaleResolver(() => "fr");
                const render = async (locale, requestedLocale) => runWithLocale(locale, async () => {
                  const before = [app.title(), grid.grid_empty()];
                  await new Promise(resolve => setTimeout(resolve, locale === "de" ? 20 : 5));
                  return [...before, app.title(), grid.grid_empty(), grid.grid_rows({ count: 1234 }), getRequestLocale(), gridServer.getRequestLocale()];
                }, { requestedLocale });
                const [german, english] = await Promise.all([render("de", "de-CH"), render("en")]);
                check(swiss.test(german[4]), "German request formats Swiss numbers: " + german[4]); german.splice(4, 1);
                equal(german.join("|"), "Laden|Keine Zeilen|Laden|Keine Zeilen|de|de", "German request");
                equal(english.join("|"), "Shop|No rows|Shop|No rows|1,234 rows|en|en", "English request");
                // The library's runWithLocale is the application's too.
                equal(gridServer.runWithLocale("de", () => app.title()), "Laden", "library runWithLocale drives the app");
                // A request locale the library lacks: each catalog resolves it.
                equal(runWithLocale("fr", () => `${app.title()} ${grid.grid_empty()} ${gridServer.getRequestLocale()}`), "Boutique No rows en", "fr request");
                // Outside a request, the shared resolver applies again.
                equal(app.title(), "Boutique", "outside requests");
                shared();

                // A channel written by another runtime copy is reused, not replaced, and an unknown value is replaced.
                check(globalThis[Symbol.for("rax.translations.locale")] === channel, "one channel");
                console.log("ok");
                """, new UTF8Encoding(false));
            Ramf2EsmV5Tests.Run("bun", [script], directory);
            Ramf2EsmV5Tests.Run("node", [script], directory);
        }
        finally { Directory.Delete(directory, true); }
    }

    // The library catalog in tests/fixtures/translations/generated-0.8.0, generated by the published 0.8.0 tool.
    internal static void CopyPreviousRelease(string directory)
    {
        string source = RepositoryPaths.Resolve("tests", "fixtures", "translations", "generated-0.8.0", "output", "acme-grid.esm-v5");
        foreach (string file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(directory, "acme-grid.esm-v5", Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

    // The library catalog in tests/fixtures/translations/generated-0.16.0, generated by the published 0.16.0 tool: the last
    // release before the Runic Artifex rename, whose runtime uses the shared channel under its former name.
    internal static void CopyFormerRelease(string directory)
    {
        string source = RepositoryPaths.Resolve("tests", "fixtures", "translations", "generated-0.16.0", "output", "acme-table.esm-v5");
        foreach (string file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(directory, "acme-table.esm-v5", Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

    [Test, DisplayName("RAMF2 v5 ESM a 0.16-generated catalog beside a current one: one shared locale and request storage under both channel names (D096.8)")]
    public void FormerReleaseChannel()
    {
        string directory = Ramf2EsmV5Tests.Write(App());
        try
        {
            CopyFormerRelease(directory);
            // Each script runs in its own process. In the first, the current catalog's modules are evaluated first and create
            // the channel; in the second, only the 0.16 catalog's are, and the current ones are imported afterwards.
            const string Helpers = """
                const check = (condition, message) => { if (!condition) throw new Error(message); };
                const equal = (actual, expected, message) => check(actual === expected, `${message}: ${JSON.stringify(actual)} !== ${JSON.stringify(expected)}`);
                const current = () => globalThis[Symbol.for("rax.translations.locale")];
                const former = () => globalThis[Symbol.for("runic.translations.locale")]; // rax-rename: keep
                """;
            string currentFirst = Path.Combine(directory, "current-first.mjs");
            File.WriteAllText(currentFirst, """
                import { m as app } from "./shop.esm-v5/messages.js";
                import * as appRuntime from "./shop.esm-v5/runtime.js";
                import { runWithLocale as appRun } from "./shop.esm-v5/server.js";
                import { m as table } from "./acme-table.esm-v5/messages.js";
                import * as tableRuntime from "./acme-table.esm-v5/runtime.js";
                import { runWithLocale as tableRun, getRequestLocale as tableRequestLocale } from "./acme-table.esm-v5/server.js";
                """ + Helpers + """

                // The current runtime creates the channel under both names; the 0.16 library follows its resolver.
                let requested = "de";
                const remove = appRuntime.configureSharedLocaleResolver(() => requested);
                check(current() !== undefined && current() === former(), "one channel object under both names");
                equal(app.title(), "Laden", "app de"); equal(table.table_empty(), "Keine Zeilen", "0.16 library de");
                equal(tableRuntime.getLocale(), "de", "0.16 library locale");
                requested = "en"; equal(table.table_empty(), "No rows", "0.16 library follows a change");
                remove(); equal(former().resolver, null, "removed for both"); equal(table.table_empty(), "No rows", "base again");

                // The 0.16 library's resolver drives the current catalog; installing and removing it never echoes.
                const removeFormer = tableRuntime.configureSharedLocaleResolver(() => "de");
                equal(app.title(), "Laden", "app follows the 0.16 resolver"); equal(current().resolvers.length, 1, "one resolver, not copied");
                removeFormer(); equal(app.title(), "Shop", "app base again"); equal(current().resolvers.length, 0, "none left");

                // One request storage: either side's runWithLocale is the other's request locale.
                equal(appRun("de", () => `${app.title()}|${table.table_empty()}|${tableRequestLocale()}`), "Laden|Keine Zeilen|de", "current runWithLocale");
                equal(tableRun("de", () => `${app.title()}|${table.table_rows({ count: 1 })}`), "Laden|1 Zeile", "0.16 runWithLocale");
                console.log("ok");
                """, new UTF8Encoding(false));
            string formerFirst = Path.Combine(directory, "former-first.mjs");
            File.WriteAllText(formerFirst, """
                import { m as table } from "./acme-table.esm-v5/messages.js";
                import * as tableRuntime from "./acme-table.esm-v5/runtime.js";
                import "./acme-table.esm-v5/server.js";
                """ + Helpers + """

                // The 0.16 runtime creates the channel under its former name only.
                const removeFormer = tableRuntime.configureSharedLocaleResolver(() => "de");
                const channel = former();
                check(channel !== undefined && current() === undefined, "only the former name so far");
                // The current catalog, loaded afterwards, reads that channel and keeps it, under both names.
                const { m: app } = await import("./shop.esm-v5/messages.js");
                const appRuntime = await import("./shop.esm-v5/runtime.js");
                const { runWithLocale: appRun } = await import("./shop.esm-v5/server.js");
                equal(app.title(), "Laden", "app reads the former channel"); equal(appRuntime.getLocale(), "de", "app locale");
                const remove = appRuntime.configureSharedLocaleResolver(() => "en");
                check(current() === channel && former() === channel, "the former channel kept, under both names");
                equal(table.table_empty(), "No rows", "the latest resolver applies to the 0.16 library");
                remove(); equal(table.table_empty(), "Keine Zeilen", "the 0.16 resolver again"); removeFormer();
                equal(app.title(), "Shop", "nothing left");
                // The request storage the 0.16 server module created is the current one's too.
                equal(appRun("de", () => table.table_empty()), "Keine Zeilen", "current runWithLocale drives the 0.16 library");
                console.log("ok");
                """, new UTF8Encoding(false));
            foreach (string script in new[] { currentFirst, formerFirst })
            {
                Ramf2EsmV5Tests.Run("bun", [script], directory);
                Ramf2EsmV5Tests.Run("node", [script], directory);
            }
        }
        finally { Directory.Delete(directory, true); }
    }

    [Test, DisplayName("RAMF2 v5 ESM resolver removal is by identity, so out-of-order removals leave no stale resolver")]
    public void OutOfOrderRemoval()
    {
        string directory = Ramf2EsmV5Tests.Write(App().Concat(Library()).ToArray());
        try
        {
            string script = Path.Combine(directory, "test.mjs");
            File.WriteAllText(script, """
                import { m as grid } from "./acme-grid.esm-v5/messages.js";
                import * as appRuntime from "./shop.esm-v5/runtime.js";
                import * as gridRuntime from "./acme-grid.esm-v5/runtime.js";
                const check = (condition, message) => { if (!condition) throw new Error(message); };
                const equal = (actual, expected, message) => check(actual === expected, `${message}: ${JSON.stringify(actual)} !== ${JSON.stringify(expected)}`);
                const channel = () => globalThis[Symbol.for("rax.translations.locale")];

                // Shared: install A then B, remove A (B stays), remove B: none is left.
                const removeA = appRuntime.configureSharedLocaleResolver(() => "de");
                const removeB = gridRuntime.configureSharedLocaleResolver(() => "en");
                removeA(); equal(grid.grid_empty(), "No rows", "B still applies");
                removeB(); equal(channel().resolver, null, "no stale resolver"); equal(channel().resolvers.length, 0, "empty list");
                // Install A, B, C; remove B, then C: A applies again. A removal runs once, and the same function twice is two entries.
                const german = () => "de";
                const a = appRuntime.configureSharedLocaleResolver(german), b = appRuntime.configureSharedLocaleResolver(() => "en"), c = appRuntime.configureSharedLocaleResolver(german);
                b(); b(); equal(grid.grid_empty(), "Keine Zeilen", "C applies"); c(); equal(grid.grid_empty(), "Keine Zeilen", "A applies again");
                a(); equal(channel().resolver, null, "all removed");

                // A catalog's own resolvers follow the same rule.
                const own1 = gridRuntime.configureLocaleResolver(() => "de"), own2 = gridRuntime.configureLocaleResolver(() => "en");
                own1(); equal(grid.grid_empty(), "No rows", "own B still applies");
                own2(); const shared = appRuntime.configureSharedLocaleResolver(() => "de");
                equal(grid.grid_empty(), "Keine Zeilen", "no own resolver is left, so the shared one applies"); shared();
                console.log("ok");
                """, new UTF8Encoding(false));
            Ramf2EsmV5Tests.Run("bun", [script], directory);
        }
        finally { Directory.Delete(directory, true); }
    }

    [Test, DisplayName("RAMF2 v5 ESM a 0.8.0-generated catalog beside a 0.9 one: nested runWithLocale, its own resolver, an explicit catalog ID")]
    public void PreviousRelease()
    {
        string directory = Ramf2EsmV5Tests.Write(App());
        try
        {
            CopyPreviousRelease(directory);
            string script = Path.Combine(directory, "test.mjs");
            File.WriteAllText(script, """
                import { m as app } from "./shop.esm-v5/messages.js";
                import { m as grid } from "./acme-grid.esm-v5/messages.js";
                import * as appRuntime from "./shop.esm-v5/runtime.js";
                import * as gridRuntime from "./acme-grid.esm-v5/runtime.js";
                import { runWithLocale as appRun } from "./shop.esm-v5/server.js";
                import { runWithLocale as gridRun, getRequestLocale as gridRequestLocale } from "./acme-grid.esm-v5/server.js";
                import * as appTransport from "./shop.esm-v5/transport.js";
                import * as gridTransport from "./acme-grid.esm-v5/transport.js";
                const check = (condition, message) => { if (!condition) throw new Error(message); };
                const equal = (actual, expected, message) => check(actual === expected, `${message}: ${JSON.stringify(actual)} !== ${JSON.stringify(expected)}`);
                const sleep = delay => new Promise(done => setTimeout(done, delay));

                // A 0.8 catalog has its own request storage and never reads the channel: the application's runWithLocale
                // alone leaves its text in its base locale, without an error.
                equal(appRun("de", () => `${app.title()}|${grid.grid_empty()}`), "Laden|No rows", "0.8 library beside runWithLocale");
                // Nested, as esm.md documents: both catalogs in the request's locale, across awaits, for concurrent requests.
                const runWithLocale = (locale, operation, options) => appRun(locale, () => gridRun(locale, operation), options);
                const render = (locale, delay) => runWithLocale(locale, async () => {
                  await sleep(delay);
                  return [app.title(), grid.grid_empty(), grid.grid_rows({ count: 1 }), gridRequestLocale()].join("|");
                });
                const [german, english] = await Promise.all([render("de", 20), render("en", 5)]);
                equal(german, "Laden|Keine Zeilen|1 Zeile|de", "German request");
                equal(english, "Shop|No rows|1 row|en", "English request");
                // A locale only the application declares: the 0.8 library resolves it under its own policy.
                equal(runWithLocale("fr", () => `${app.title()}|${grid.grid_empty()}`), "Boutique|No rows", "fr request");

                // In the browser, the shared resolver does not reach it; its own resolver does.
                const shared = appRuntime.configureSharedLocaleResolver(() => "de");
                equal(app.title(), "Laden", "app follows the channel"); equal(grid.grid_empty(), "No rows", "0.8 library does not");
                const own = gridRuntime.configureLocaleResolver(() => "de"); equal(grid.grid_empty(), "Keine Zeilen", "its own resolver");
                own(); shared();

                // createReferenceResolver: a 0.8 transport module does not export its catalog ID.
                check(gridTransport.catalog === undefined, "0.8 transport has no catalog export");
                let message = "";
                try { appTransport.createReferenceResolver([{ transport: appTransport, messages: app }, { transport: gridTransport, messages: grid }]); }
                catch (error) { message = error instanceof TypeError ? error.message : ""; }
                check(/generated before Runic Translations 0\.9/.test(message) && /catalog: "<catalog ID>"/.test(message), "names the fix: " + message);
                const resolve = appTransport.createReferenceResolver([{ transport: appTransport, messages: app }, { catalog: "acme-grid", transport: gridTransport, messages: grid }]);
                const rows = resolve(gridTransport.createTextReference("grid_rows", { count: 2 }), { locale: "de" });
                equal(rows.outcome, "translated", "0.8 reference outcome"); equal(rows.text, "2 Zeilen", "0.8 reference text");
                equal(resolve(appTransport.createTextReference("saved", { name: "Ada" }), { locale: "de" }).text, "Ada gespeichert", "0.9 reference beside it");
                // A named catalog must match an exported one.
                let mismatch = false;
                try { appTransport.createReferenceResolver([{ catalog: "other", transport: appTransport, messages: app }]); } catch (error) { mismatch = error instanceof TypeError; }
                check(mismatch, "a named catalog that differs from the transport module's is rejected");
                console.log("ok");
                """, new UTF8Encoding(false));
            Ramf2EsmV5Tests.Run("bun", [script], directory);
            Ramf2EsmV5Tests.Run("node", [script], directory);
        }
        finally { Directory.Delete(directory, true); }
    }

    [Test, DisplayName("RAMF2 v5 ESM createReferenceResolver resolves references of several catalogs")]
    public void ReferenceResolver()
    {
        // The library's ViewModels (NuGet) are one release ahead of its Views (npm): an added message changes the
        // fingerprint, and references of unchanged keys still translate.
        string directory = Ramf2EsmV5Tests.Write(App().Concat(Library()).ToArray());
        string newer = Ramf2EsmV5Tests.Write(Library("added = Added\n"));
        try
        {
            Directory.Move(Path.Combine(newer, "acme-grid.esm-v5"), Path.Combine(directory, "acme-grid-next.esm-v5"));
            string script = Path.Combine(directory, "test.mjs");
            File.WriteAllText(script, """
                import { m as app } from "./shop.esm-v5/messages.js";
                import { m as grid } from "./acme-grid.esm-v5/messages.js";
                import * as appTransport from "./shop.esm-v5/transport.js";
                import * as gridTransport from "./acme-grid.esm-v5/transport.js";
                import * as nextTransport from "./acme-grid-next.esm-v5/transport.js";
                const check = (condition, message) => { if (!condition) throw new Error(message); };
                const equal = (actual, expected, message) => check(actual === expected, `${message}: ${JSON.stringify(actual)} !== ${JSON.stringify(expected)}`);

                equal(appTransport.catalog, "shop", "catalog export"); equal(gridTransport.catalog, "acme-grid", "library catalog export");
                check(nextTransport.contractFingerprint !== gridTransport.contractFingerprint, "the releases differ");
                const resolve = gridTransport.createReferenceResolver([{ transport: appTransport, messages: app }, { transport: gridTransport, messages: grid }]);
                const de = { locale: "de" };

                const appReference = appTransport.createTextReference("saved", { name: "Ada" });
                const own = resolve(appReference, de);
                equal(own.outcome, "translated", "app outcome"); equal(own.text, "Ada gespeichert", "app text"); equal(own.diagnostics.length, 0, "app diagnostics");
                const library = resolve(JSON.stringify(gridTransport.createTextReference("too_long", { maximum: 80 })), de);
                equal(library.text, "Höchstens 80 Zeichen", "library reference as JSON text");

                // A reference written by the newer library release: checked key by key.
                const skewed = resolve(nextTransport.createTextReference("too_long", { maximum: 80 }, { fallbackText: "At most 80 characters" }), de);
                equal(skewed.outcome, "translated", "skewed outcome"); equal(skewed.text, "Höchstens 80 Zeichen", "skewed text");
                equal(skewed.diagnostics.map(item => item.reason).join(), "contract-changed", "skewed diagnostic");
                const added = resolve(nextTransport.createTextReference("added", {}, { fallbackText: "Added" }), de);
                equal(added.outcome, "fallback", "a key this release lacks shows its fallback"); equal(added.text, "Added", "added fallback");

                // A catalog that is not listed, and a malformed value.
                const other = resolve({ ...appReference, catalog: "other" });
                equal(other.outcome, "failed", "unlisted catalog without fallback text"); equal(other.diagnostics[0].reason, "catalog-mismatch", "unlisted reason");
                equal(resolve(JSON.stringify({ ...appReference, catalog: "other", fallbackText: "Saved" })).text, "Saved", "unlisted catalog fallback");
                equal(resolve("{").outcome, "failed", "malformed JSON");
                equal(resolve(42).outcome, "failed", "not a reference");

                for (const bad of [[], [{ transport: appTransport }], [{ transport: appTransport, messages: app }, { transport: appTransport, messages: app }], null])
                  { let threw = false; try { gridTransport.createReferenceResolver(bad); } catch (error) { threw = error instanceof TypeError; } check(threw, "rejects " + JSON.stringify(bad)); }
                console.log("ok");
                """, new UTF8Encoding(false));
            Ramf2EsmV5Tests.Run("bun", [script], directory);
        }
        finally
        {
            Directory.Delete(directory, true);
            Directory.Delete(newer, true);
        }
    }
}
