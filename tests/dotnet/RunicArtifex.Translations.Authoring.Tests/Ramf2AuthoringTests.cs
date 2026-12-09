using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using RunicArtifex.Translations.Compiler;
using TUnit.Core;

namespace RunicArtifex.Translations.Authoring.Tests;

internal sealed class Ramf2AuthoringTests
{
    private static TranslationSource Source(string path, string text) => new(path, Encoding.UTF8.GetBytes(text));
    private static TranslationSource Project() => Source("rax.json", "{\"schemaVersion\":1,\"catalog\":\"app\",\"code\":{\"namespace\":\"Example\",\"className\":\"AppText\"},\"baseLocale\":\"en\"}");
    [Test, DisplayName("InsertMessage copies the indentation of the group's existing children")]
    [Arguments(2)]
    [Arguments(4)]
    [Arguments(3)]
    public void InsertMessageCopiesGroupIndentation(int width)
    {
        string pad = new(' ', width);
        string text = "cart {\n" + pad + "empty = Leer\n" + pad + "# The total.\n" + pad + "total = Summe\n}\nother = Andere\n";
        string inserted = Encoding.UTF8.GetString(Ramf2ResourceWriter.InsertMessage(Source("de.ramf2", text), ["cart", "items"], "Artikel"));
        Assert.Equal("cart {\n" + pad + "empty = Leer\n" + pad + "# The total.\n" + pad + "total = Summe\n" + pad + "items = Artikel\n}\nother = Andere\n", inserted);

        // New inner groups use the same step; multi-line bodies are indented below their entry.
        string nested = Encoding.UTF8.GetString(Ramf2ResourceWriter.InsertMessage(Source("de.ramf2", text), ["cart", "checkout", "hint"], "Zeile eins\nZeile zwei"));
        Assert.Equal("cart {\n" + pad + "empty = Leer\n" + pad + "# The total.\n" + pad + "total = Summe\n" +
            pad + "checkout {\n" + pad + pad + "hint =\n" + pad + pad + "  Zeile eins\n" + pad + pad + "  Zeile zwei\n" + pad + "}\n}\nother = Andere\n", nested);

        // An inner group indented within an outer one: the inner group's own children set the indentation.
        string deep = "shop {\n" + pad + "cart {\n" + pad + pad + "empty = Leer\n" + pad + "}\n}\n";
        Assert.Equal("shop {\n" + pad + "cart {\n" + pad + pad + "empty = Leer\n" + pad + pad + "items = Artikel\n" + pad + "}\n}\n",
            Encoding.UTF8.GetString(Ramf2ResourceWriter.InsertMessage(Source("de.ramf2", deep), ["shop", "cart", "items"], "Artikel")));
        Assert.True(Ramf2ResourceReader.Read(Source("de.ramf2", nested)).Success, "The inserted lines do not read back.");
    }

    [Test, DisplayName("InsertMessage indents an empty group's first child by two spaces and refuses tab-indented sources")]
    public void InsertMessageEmptyGroupAndTabs()
    {
        Assert.Equal("cart {\n  items = Artikel\n}\n",
            Encoding.UTF8.GetString(Ramf2ResourceWriter.InsertMessage(Source("de.ramf2", "cart {\n}\n"), ["cart", "items"], "Artikel")));
        Assert.Equal("    cart {\n      items = Artikel\n    }\n",
            Encoding.UTF8.GetString(Ramf2ResourceWriter.InsertMessage(Source("de.ramf2", "    cart {\n    }\n"), ["cart", "items"], "Artikel")));
        // RAMF2 does not allow tabs in structural indentation, so there is no tab indentation to copy: the source is
        // reported as invalid, as validate reports it, instead of being rewritten.
        Assert.Throws<TranslationAuthoringException>(
            () => Ramf2ResourceWriter.InsertMessage(Source("de.ramf2", "cart {\n\tempty = Leer\n}\n"), ["cart", "items"], "Artikel"),
            "Tabs are not allowed in structural indentation.");
        // A tab inside message text is content and is kept.
        Assert.Equal("cart {\n    empty = Leer\tvoll\n    items = Artikel\n}\n",
            Encoding.UTF8.GetString(Ramf2ResourceWriter.InsertMessage(Source("de.ramf2", "cart {\n    empty = Leer\tvoll\n}\n"), ["cart", "items"], "Artikel")));
    }

    [Test, DisplayName("RAMF2 syntax cache reuses only unchanged bounded source snapshots")]
    public void SyntaxCache()
    {
        var cache = new Ramf2WorkspaceCache(1);
        var original = cache.Create(Path.GetTempPath(), Project(), [Source("en.ramf2", "x = One\n")]).Documents[0];
        var same = cache.Create(Path.GetTempPath(), Project(), [Source("en.ramf2", "x = One\n")]).Documents[0];
        Assert.True(ReferenceEquals(original, same), "Unchanged syntax was reparsed.");
        var changed = cache.Create(Path.GetTempPath(), Project(), [Source("en.ramf2", "x = Two\n")]).Documents[0];
        Assert.True(!ReferenceEquals(original, changed), "Changed source reused stale syntax.");
        cache.Create(Path.GetTempPath(), Project(), [Source("de.ramf2", "x = Zwei\n")]);
        Assert.True(!ReferenceEquals(changed, cache.Create(Path.GetTempPath(), Project(), [Source("en.ramf2", "x = Two\n")]).Documents[0]), "Syntax cache exceeded its capacity.");
    }
    [Test, DisplayName("RAMF2 workspaces tolerate malformed source roots so validation can report them")]
    public void MalformedSourceRoots()
    {
        // An unsaved rax.json is often incomplete. Construction must not fail
        // with a raw dictionary error; the compiler reports the located problem.
        const string config = """{"schemaVersion":1,"catalog":"app","code":{"namespace":"Example","className":"AppText"},"baseLocale":"en","sourceRoots":[{"path":"feature"},{"namespace":["orphan"]},"invalid",{"path":"shop","namespace":["shop"]}]}""";
        var workspace = new Ramf2Workspace(Path.GetTempPath(), Source("rax.json", config), [Source("feature/en.ramf2", "title = Feature\n"), Source("shop/en.ramf2", "title = Shop\n")]);
        Ramf2ResourceDocument shop = workspace.Documents.Single(document => document.Source.Path == "shop/en.ramf2");
        Assert.Equal("shop.title", string.Join('.', workspace.LogicalPath(shop.Source.Path, shop.Nodes.Single())));
        Ramf2ResourceDocument feature = workspace.Documents.Single(document => document.Source.Path == "feature/en.ramf2");
        Assert.Equal("title", string.Join('.', workspace.LogicalPath(feature.Source.Path, feature.Nodes.Single())));
        foreach (string malformed in new[] {
            """{"schemaVersion":1,"catalog":"app","code":{"namespace":"Example","className":"AppText"},"sourceRoots":{"path":"feature"}}""",
            """["not","an","object"]""" })
            _ = new Ramf2Workspace(Path.GetTempPath(), Source("rax.json", malformed), [Source("feature/en.ramf2", "title = Feature\n")]);

        // Slot renames read markup aliases from the project; a non-object
        // configuration contributes no aliases instead of failing.
        string renamed = Encoding.UTF8.GetString(Ramf2ResourceWriter.RenameSlot(
            Source("en.ramf2", "x = {#link ref=help}Help{/link}\n"), "x", "help", "docs", Source("rax.json", """["not","an","object"]""")));
        Assert.True(renamed.Contains("ref=docs", StringComparison.Ordinal), "Slot rename failed with a non-object project: " + renamed);

        // Configuration-editing operations refuse a non-object manifest with the
        // compiler's wording instead of a raw JsonNode type error.
        var arrayProject = new Ramf2Workspace(Path.GetTempPath(), Source("rax.json", """["not","an","object"]"""),
            [Source("en.ramf2", "x = {#link ref=help}Help{/link}\n"), Source("de.ramf2", "x = {#link ref=help}Hilfe{/link}\n")]);
        Assert.Throws<TranslationAuthoringException>(() => arrayProject.Rename(["x"], "renamed"), "The Translations project root must be an object.");
        Assert.Throws<TranslationAuthoringException>(() => arrayProject.RenameSlot("en.ramf2", "x", "help", "docs"), "The Translations project root must be an object.");

        // A mistyped markup or slots member must not fail on JsonNode indexing.
        // The edited catalog is validated and refused with the compiler's message.
        foreach ((string markup, string expected) in new[] {
            ("[]", "The complete edited catalog is invalid: markup must be an object."),
            ("\"text\"", "The complete edited catalog is invalid: markup must be an object."),
            ("{\"slots\":[]}", "The complete edited catalog is invalid: markup.slots must be an object."),
            ("{\"slots\":{\"x\":[]}}", "The complete edited catalog is invalid:") })
        {
            var mistyped = new Ramf2Workspace(Path.GetTempPath(), Source("rax.json",
                "{\"schemaVersion\":1,\"catalog\":\"app\",\"code\":{\"namespace\":\"Example\",\"className\":\"AppText\"},\"baseLocale\":\"en\",\"markup\":" + markup + "}"),
                [Source("en.ramf2", "x = {#link ref=help}Help{/link}\n")]);
            Assert.Throws<TranslationAuthoringException>(() => mistyped.Rename(["x"], "renamed"), expected);
            Assert.Throws<TranslationAuthoringException>(() => mistyped.RenameSlot("en.ramf2", "x", "help", "docs"), expected);
        }
    }
    [Test, DisplayName("Direct MF2 workspaces expose semantic authoring and filename transactions")]
    public void DirectSources()
    {
        const string english = ".input {$name :string}\n{{Hello {$name}}}\n";
        const string german = ".input {$name :string}\n{{Hallo {$name}}}\n";
        var workspace = new Ramf2Workspace(Path.GetTempPath(), Project(), [
            Source("en/hello.mf2", english),
            Source("de/hello.mf2", german),
        ]);
        Assert.Equal(2, workspace.Documents.Count);
        Assert.Equal("en", workspace.Locale("en/hello.mf2"));
        Assert.Equal("hello", string.Join('.', workspace.LogicalPath("en/hello.mf2", workspace.Documents.Single(document => document.Source.Path == "en/hello.mf2").Nodes.Single())));
        TranslationWorkspaceTransactionPlan input = workspace.RenameInput("en/hello.mf2", "hello", "name", "person");
        Assert.Equal(2, input.Edits.Count);
        Assert.True(input.IsValid && input.Edits.All(edit => Encoding.UTF8.GetString(edit.GetUtf8Bytes()!).Contains("$person", StringComparison.Ordinal)),
            "Direct input rename did not cover each locale.");

        TranslationWorkspaceTransactionPlan renamed = workspace.Rename(["hello"], "greeting");
        Assert.True(renamed.IsValid, "Direct filename rename did not validate.");
        Assert.True(renamed.Edits.Any(edit => edit.RelativePath == "en/hello.mf2" && edit.Kind == TranslationWorkspaceEditKind.Delete) &&
            renamed.Edits.Any(edit => edit.RelativePath == "de/greeting.mf2" && edit.Kind == TranslationWorkspaceEditKind.Create),
            "Direct filename rename did not create and delete every locale path.");

        TranslationWorkspaceTransactionPlan created = workspace.CreateResource("en/hello.mf2", ["new_message"], "New message\n");
        Assert.True(created.IsValid && created.Edits.Select(edit => edit.RelativePath).Order(StringComparer.Ordinal)
            .SequenceEqual(["de/new_message.mf2", "en/new_message.mf2"]), "Direct message creation did not cover every locale.");
        Assert.True(workspace.Format("en/hello.mf2").IsValid, "Direct formatting validation failed.");

        const string mountedConfig = "{\"schemaVersion\":1,\"catalog\":\"app\",\"code\":{\"namespace\":\"Example\",\"className\":\"AppText\"},\"baseLocale\":\"en\",\"sourceRoots\":[{\"path\":\"../feature\",\"namespace\":[\"shop\"]}]}";
        var mounted = new Ramf2Workspace(Path.GetTempPath(), Source("translations/rax.json", mountedConfig), [
            Source("feature/en/greeting.mf2", english),
            Source("feature/de/greeting.mf2", german),
        ]);
        Ramf2ResourceNode mountedEnglish = mounted.Documents.Single(document => document.Source.Path == "feature/en/greeting.mf2").Nodes.Single();
        Assert.Equal("shop.greeting", string.Join('.', mounted.LogicalPath("feature/en/greeting.mf2", mountedEnglish)));
        Assert.Equal("greeting", string.Join('.', mounted.LocalPath("feature/en/greeting.mf2", ["shop", "greeting"])));

        TranslationWorkspaceTransactionPlan mountedCreated = mounted.CreateResource(
            "feature/en/greeting.mf2", ["shop", "new_message"], "New message\n");
        Assert.True(mountedCreated.IsValid && mountedCreated.Edits.Select(edit => edit.RelativePath).Order(StringComparer.Ordinal)
            .SequenceEqual(["feature/de/new_message.mf2", "feature/en/new_message.mf2"]),
            "Mounted direct creation lost the source-root namespace or locale directories.");

        TranslationWorkspaceTransactionPlan mountedRenamed = mounted.MutateResource(
            ["shop", "greeting"], ["shop", "salutation"]);
        Assert.True(mountedRenamed.IsValid && mountedRenamed.Edits.Any(edit =>
            edit.RelativePath == "feature/de/salutation.mf2" && edit.Kind == TranslationWorkspaceEditKind.Create),
            "Mounted direct mutation did not preserve the source-root namespace.");
        Assert.Throws<TranslationAuthoringException>(() => mounted.MutateResource(
            ["shop", "greeting"], ["account", "salutation"]), "namespace");

        const string overlappingConfig = "{\"schemaVersion\":1,\"catalog\":\"app\",\"code\":{\"namespace\":\"Example\",\"className\":\"AppText\"},\"baseLocale\":\"en\",\"sourceRoots\":[{\"path\":\"../a-broad\",\"namespace\":[\"shop\"]},{\"path\":\"../z-specific\",\"namespace\":[\"shop\",\"sale\"]}]}";
        var overlapping = new Ramf2Workspace(Path.GetTempPath(), Source("translations/rax.json", overlappingConfig), [
            Source("a-broad/en/title.mf2", "Broad\n"),
            Source("z-specific/en/title.mf2", "Specific\n"),
        ]);
        string selected = overlapping.Documents.Select(document => document.Source.Path).Order(StringComparer.Ordinal).First(path => {
            try { overlapping.LocalPath(path, ["shop", "sale", "new_message"]); return true; }
            catch (TranslationAuthoringException) { return false; }
        });
        Assert.Equal("z-specific/en/title.mf2", selected);
        Assert.True(overlapping.CreateResource(selected, ["shop", "sale", "new_message"], "New message\n").Edits
            .Single().RelativePath == "z-specific/en/new_message.mf2",
            "Direct creation selected a broader namespace mount instead of the exact source-root namespace.");
    }
    [Test, DisplayName("RAMF2 resource renames and duplicates retain conditional slot contracts")]
    public void SlotContracts()
    {
        string config = Encoding.UTF8.GetString(Project().GetUtf8Bytes()).TrimEnd('}') + ",\"markup\":{\"slots\":{\"shop_payment\":{\"retry\":{\"min\":0,\"max\":1}}}}}";
        const string message = "shop {\n  payment =\n    .input {$state :string}\n    .match $state\n    yes {{{#action ref=retry}Retry{/action}}}\n    * {{Ready}}\n}\n";
        var workspace = new Ramf2Workspace(Path.GetTempPath(), Source("rax.json", config), [Source("en.ramf2", message)]);
        Assert.True(workspace.RenameSlot("en.ramf2", "shop_payment", "retry", "again").IsValid, "Slot rename lost its conditional bounds.");
        Assert.True(workspace.Rename(["shop"], "cart").IsValid, "Group rename lost a conditional slot contract.");
        Assert.True(workspace.MutateResource(["shop", "payment"], ["checkout"], true).IsValid, "Duplicate lost a conditional slot contract.");
        Assert.True(workspace.MutateResource(["shop", "payment"], ["checkout"]).IsValid, "Move lost a conditional slot contract.");
    }
    [Test, DisplayName("RAMF2 input rename updates parameter and example metadata without altering literal text")]
    public void InputRename()
    {
        const string text = "# 😀 Greeting\r\n@param $name - Person\r\n@example { \"name\" : \"$name\" }\r\nx = Hello {$name} {|$name|}\r\nother = {$name}\r\n";
        var workspace = new Ramf2Workspace(Path.GetTempPath(), Project(), [Source("en.ramf2", text), Source("de.ramf2", "x = Hallo {$name}\nother = {$name}\n")]);
        var plan = workspace.RenameInput("en.ramf2", "x", "name", "person");
        Assert.Equal(2, plan.Edits.Count);
        string changed = Encoding.UTF8.GetString(plan.Edits.Single(e => e.RelativePath == "en.ramf2").GetUtf8Bytes()!);
        Assert.True(changed.Contains("@param $person - Person", StringComparison.Ordinal), "Parameter metadata was not renamed.");
        Assert.True(changed.Contains("{ \"person\" : \"$name\" }", StringComparison.Ordinal), "Example key or literal value was changed incorrectly.");
        Assert.True(changed.Contains("Hello {$person} {|$name|}\r\nother = {$name}", StringComparison.Ordinal), "Input rename changed literal text or another resource.");
    }
    [Test, DisplayName("RAMF2 message mutations retain metadata and validate the complete catalog")]
    public void ResourceMutations()
    {
        var source = Source("en.ramf2", "shop {\n  # Greeting\n  @param $name - Person\n  title = Hello {$name}\n}\nother = Keep\n");
        var workspace = new Ramf2Workspace(Path.GetTempPath(), Project(), [source]);
        foreach (bool duplicate in new[] { false, true })
        {
            var plan = workspace.MutateResource(["shop", "title"], ["account", "greeting"], duplicate);
            var document = Ramf2ResourceReader.Read(new TranslationSource("en.ramf2", plan.Edits[0].GetUtf8Bytes()!));
            var added = document.Nodes.Single(n => n.Key == "account_greeting");
            Assert.Equal("Greeting", added.Comments[0]);
            Assert.Equal("param $name - Person", added.Properties[0]);
            Assert.Equal(duplicate, document.Nodes.Any(n => n.Key == "shop_title"));
            Assert.True(plan.IsValid, "Message move or duplicate failed validation.");
        }
        Assert.True(workspace.MutateResource(["shop", "title"], null).IsValid, "Message deletion failed.");
        Assert.True(workspace.CreateResource("en.ramf2", ["new", "message"], "New").IsValid, "Message creation failed.");

        var localized = new Ramf2Workspace(Path.GetTempPath(), Project(), [
            Source("en.ramf2", "existing = English\n"),
            Source("de.ramf2", "existing = Deutsch\n"),
        ]);
        TranslationWorkspaceTransactionPlan created = localized.CreateResource("en.ramf2", ["new", "message"], "New");
        Assert.Equal(2, created.Edits.Count);
        Assert.True(created.IsValid, "RAMF2 message creation did not update every locale.");
        Assert.True(created.Edits.All(edit => Encoding.UTF8.GetString(edit.GetUtf8Bytes()!).Contains("new {", StringComparison.Ordinal)),
            "RAMF2 message creation missed a locale document.");
    }
    [Test, DisplayName("RAMF2 message creation under an existing group inserts into that group")]
    public void CreateResourceInsertsIntoExistingGroup()
    {
        var workspace = new Ramf2Workspace(Path.GetTempPath(), Project(), [
            Source("en.ramf2", "notes {\n  selected = Selected\n}\n"),
            Source("de.ramf2", "notes {\n  selected = Ausgewählt\n}\n"),
        ]);
        TranslationWorkspaceTransactionPlan created = workspace.CreateResource("en.ramf2", ["notes", "deleteConfirm"], "Delete?");
        Assert.True(created.IsValid, "RAMF2 nested message creation failed validation.");
        Assert.Equal(2, created.Edits.Count);
        foreach (TranslationWorkspaceEdit edit in created.Edits)
        {
            string text = Encoding.UTF8.GetString(edit.GetUtf8Bytes()!);
            Assert.True(text.Split('\n').Count(line => line == "notes {") == 1 && text.Contains("  deleteConfirm = ", StringComparison.Ordinal),
                "RAMF2 nested message creation wrote a second group block: " + text);
        }
    }

    [Test, DisplayName("RAMF2 mounted namespace rename preserves configuration trivia and physical roots")]
    public void MountedRename()
    {
        string config = Encoding.UTF8.GetString(Project().GetUtf8Bytes()).TrimEnd('}') + ",\r\n  \"sourceRoots\":[{\"path\":\"base\",\"namespace\":[\"shop\"]},{\"path\":\"localized\",\"namespace\":[\"shop\"]}]}";
        var workspace = new Ramf2Workspace(Path.GetTempPath(), Source("rax.json", config), [Source("base/cart/en.ramf2", "title = Cart\n"), Source("localized/cart/de.ramf2", "title = Warenkorb\n")]);
        var plan = workspace.Rename(["shop"], "store");
        Assert.Equal(1, plan.Edits.Count);
        Assert.Equal("rax.json", plan.Edits[0].RelativePath);
        Assert.Equal(config.Replace("\"shop\"", "\"store\"", StringComparison.Ordinal), Encoding.UTF8.GetString(plan.Edits[0].GetUtf8Bytes()!));
        Assert.True(plan.IsValid, "Mounted namespace rename failed validation.");
        var directory = workspace.Rename(["shop", "cart"], "basket");
        Assert.True(directory.Edits.Any(e => e.RelativePath == "base/basket/en.ramf2") && directory.Edits.Any(e => e.RelativePath == "localized/basket/de.ramf2"), "Mounted directory rename moved the wrong roots.");
    }
    [Test, DisplayName("RAMF2 input references follow logical resources without capturing translation locals")]
    public void References()
    {
        var en = Source("en.ramf2", "shop {\n  title =\n    .input {$name :string}\n    {{Hello {$name}}}\n}\nother = {$name}\n");
        var de = Source("shop/de.ramf2", "title = 😀 {$name} {|$name|}\nother = {$name}\n");
        var fr = Source("shop/fr.ramf2", "title =\n  .local $name = {|Bonjour|}\n  {{{$name}}}\n");
        var workspace = new Ramf2Workspace(Path.GetTempPath(), Project(), [en, de, fr]);
        var references = workspace.VariableReferences("en.ramf2", "shop_title", "name");
        Assert.Equal(3, references.Count);
        Assert.Equal(1, references.Count(r => r.IsDeclaration));
        Assert.True(references.All(r => r.Document.Source.Path != "shop/fr.ramf2"), "A local in another translation was captured.");
        foreach (var reference in references)
        {
            int start = reference.Resource.MessageByteMap[reference.Location.StartByte];
            int end = reference.Resource.MessageByteMap[reference.Location.StartByte + reference.Location.LengthBytes];
            Assert.Equal("$name", Encoding.UTF8.GetString(reference.Document.Source.GetUtf8Bytes(), start, end - start));
        }
        Assert.Equal(2, workspace.VariableReferences("shop/fr.ramf2", "title", "name").Count);
        workspace.Update("shop/de.ramf2", Encoding.UTF8.GetBytes("title = Hallo\n"), workspace.Revision("shop/de.ramf2"));
        Assert.Equal(2, workspace.VariableReferences("en.ramf2", "shop_title", "name").Count);
        var config = System.Text.Json.Nodes.JsonNode.Parse(Project().GetUtf8Bytes())!;
        config["sourceRoots"] = System.Text.Json.Nodes.JsonNode.Parse("[{\"path\":\"base\",\"namespace\":[\"shop\"]},{\"path\":\"localized\",\"namespace\":[\"shop\"]}]");
        var mounted = new Ramf2Workspace(Path.GetTempPath(), Source("rax.json", config.ToJsonString()), [Source("base/en.ramf2", "title = {$name}\n"), Source("localized/de.ramf2", "title = {$name}\n")]);
        Assert.Equal(2, mounted.VariableReferences("base/en.ramf2", "title", "name").Count);
    }
    [Test, DisplayName("RAMF2 local rename changes semantic references without touching literal text")]
    public void LocalRename()
    {
        const string text = "message =\n  .input {$input :string}\n  .local $alias = {$input}\n  {{Hello {$alias}, literal {|$alias|} and plain $alias}}\nother = {$alias}\n";
        var renamed = Ramf2ResourceWriter.RenameLocal(Source("en.ramf2", text), "message", "alias", "display");
        string result = Encoding.UTF8.GetString(renamed);
        Assert.True(result.Contains(".local $display = {$input}", StringComparison.Ordinal) && result.Contains("Hello {$display}", StringComparison.Ordinal), "Semantic local occurrences were not renamed.");
        Assert.True(result.Contains("{|$alias|} and plain $alias", StringComparison.Ordinal) && result.Contains("other = {$alias}", StringComparison.Ordinal), "Local rename changed unrelated text.");
        Assert.Throws<TranslationAuthoringException>(() => Ramf2ResourceWriter.RenameLocal(Source("en.ramf2", text), "message", "alias", "input"), "capture");
    }
    [Test, DisplayName("RAMF2 formatting and value edits preserve comments and exact message text")]
    public void Format()
    {
        var source = Source("en.ramf2", "shop {\n    # Translator context\n    title =\n        {{First\n          Indented\n        }}\n}\n");
        byte[] formatted = Ramf2ResourceWriter.Format(source);
        var document = Ramf2ResourceReader.Read(new TranslationSource("en.ramf2", formatted));
        Assert.Equal("{{First\n  Indented\n}}", document.Nodes[1].Message);
        Assert.True(Encoding.UTF8.GetString(formatted).Contains("  # Translator context", StringComparison.Ordinal), "Formatter lost comment.");
        byte[] edited = Ramf2ResourceWriter.SetMessage(new TranslationSource("en.ramf2", formatted), "shop_title", "New\nMessage");
        Assert.Equal("Translator context", Ramf2ResourceReader.Read(new TranslationSource("en.ramf2", edited)).Nodes[1].Comments[0]);
    }
    [Test, DisplayName("RAMF2 formatter lays out document messages canonically and keeps leaves byte for byte")]
    public void FormatDocuments()
    {
        const string text = "shop {\r\n  notice =\r\n    {#h level=2}Title{/h}   {#ol start=3}{#li}One\r\n    and more{/li}{#li}{#strong}Two{/strong}{/li}{/ol}\r\n  inline = Keep {#strong}this{/strong}   spacing\r\n  plain =\r\n    .input {$n :integer}\r\n    {{{#p}{$n}{/p} {#p}x{/p}}}\r\n}\r\n";
        byte[] formatted = Ramf2ResourceWriter.Format(Source("en.ramf2", text));
        Assert.Equal("shop {\r\n  notice =\r\n    {#h level=2}Title{/h}\r\n    {#ol start=3}\r\n      {#li}One\r\n    and more{/li}\r\n      {#li}{#strong}Two{/strong}{/li}\r\n    {/ol}\r\n" +
            "  inline = Keep {#strong}this{/strong}   spacing\r\n  plain =\r\n    .input {$n :integer}\r\n    {{{#p}{$n}{/p} {#p}x{/p}}}\r\n}\r\n", Encoding.UTF8.GetString(formatted));
        Assert.Equal(Encoding.UTF8.GetString(formatted), Encoding.UTF8.GetString(Ramf2ResourceWriter.Format(new TranslationSource("en.ramf2", formatted))), "Formatting is not idempotent.");
    }
    [Test, DisplayName("RAMF2 formatter leaves document messages without a canonical layout verbatim and formats the rest")]
    public void FormatDocumentRefusals()
    {
        // Selections, text between blocks, unbalanced tags and quoted patterns have no canonical
        // layout: each stays byte for byte, and the plain document message beside them is laid out.
        const string refused = "selected =\n  .input {$n :integer}\n  .match $n\n  1 {{{#p}One{/p}   {#p}x{/p}}}\n  * {{{#p}Many{/p}   {#p}y{/p}}}\n" +
            "between = {#p}A{/p} loose {#p}B{/p}\nunbalanced = {#p}A{/p}   {#p}B\nunopened = {#p}A{/p}   B{/p}\nquoted = {{{#p}A{/p}   {#p}B{/p}}}\n";
        string formatted = Encoding.UTF8.GetString(Ramf2ResourceWriter.Format(Source("en.ramf2", refused + "plain = {#p}A{/p}   {#p}B{/p}\n")));
        Assert.Equal(refused + "plain =\n  {#p}A{/p}\n  {#p}B{/p}\n", formatted);
    }
    [Test, DisplayName("RAMF2 revisioned workspace renames extracts inlines and rejects stale buffers")]
    public void Refactors()
    {
        string root = Path.Combine(Path.GetTempPath(), "rax-ramf2-authoring-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var project = Project(); var source = Source("en.ramf2", "# Group documentation\nshop {\n  # Keep this\n  title = Shop\n}\n");
            File.WriteAllBytes(Path.Combine(root, "rax.json"), project.GetUtf8Bytes()); File.WriteAllBytes(Path.Combine(root, "en.ramf2"), source.GetUtf8Bytes());
            var workspace = new Ramf2Workspace(root, project, [source]);
            var rename = workspace.Rename(["shop", "title"], "label");
            Assert.True(rename.IsValid && Encoding.UTF8.GetString(rename.Edits[0].GetUtf8Bytes()!).Contains("# Keep this", StringComparison.Ordinal), "Rename lost metadata.");
            string revision = workspace.Revision("en.ramf2"); workspace.Update("en.ramf2", source.GetUtf8Bytes(), revision);
            Assert.Throws<TranslationAuthoringException>(() => workspace.Update("en.ramf2", [], "stale"), "revision");
            var extract = workspace.Extract("en.ramf2", ["shop"]); TranslationWorkspaceTransaction.Commit(extract);
            Assert.True(File.ReadAllText(Path.Combine(root, "en.ramf2")).Contains("# Group documentation", StringComparison.Ordinal), "Extract lost group documentation.");
            Assert.True(File.Exists(Path.Combine(root, "shop/en.ramf2")), "Extract did not create feature source.");
            var split = new Ramf2Workspace(root, project, [new TranslationSource("en.ramf2", File.ReadAllBytes(Path.Combine(root, "en.ramf2"))), new TranslationSource("shop/en.ramf2", File.ReadAllBytes(Path.Combine(root, "shop/en.ramf2")))]);
            var inline = split.Inline("shop/en.ramf2", "en.ramf2"); TranslationWorkspaceTransaction.Commit(inline);
            Assert.True(inline.IsValid, "Inline plan did not validate.");
            Assert.True(File.ReadAllText(Path.Combine(root, "en.ramf2")).Contains("# Keep this", StringComparison.Ordinal), "Inline lost comment.");
        }
        finally { Directory.Delete(root, true); }
    }
    [Test, DisplayName("RAMF2 plans preserve mounted projects and commit atomically")]
    public void ExecutionV2MountedCommit()
    {
        var planType = typeof(TranslationWorkspaceTransactionPlan);
        Assert.True(planType.GetNestedType("ValidationReceipt", System.Reflection.BindingFlags.NonPublic)?.IsNestedPrivate == true,
            "The selected-profile validation receipt is not private to the transaction plan.");
        Assert.True(planType.GetConstructors(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .All(constructor => constructor.GetParameters()[^1].ParameterType.Name == "Ramf2ProjectCompilation"),
            "A transaction-plan constructor accepts a detached validation receipt.");
        string root = Path.Combine(Path.GetTempPath(), "rax-ramf2-v2-authoring-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "translations"));
        Directory.CreateDirectory(Path.Combine(root, "base"));
        Directory.CreateDirectory(Path.Combine(root, "feature"));
        try
        {
            const string config = """
                {
                  "schemaVersion": 1,
                  "catalog": "app",
                  "code": { "namespace": "Example", "className": "AppText" },
                  "baseLocale": "en",
                  "sourceRoots": [
                    { "path": "../base", "namespace": [] },
                    { "path": "../feature", "namespace": ["shop"] }
                  ],
                  "locales": [
                    { "tag": "en" },
                    { "tag": "de", "fallback": "en" },
                    { "tag": "fr", "fallback": "de" }
                  ]
                }
                """;
            var files = new Dictionary<string, string>(StringComparer.Ordinal) {
                ["translations/rax.json"] = config,
                ["base/en.ramf2"] = "amount =\n  .local $n = {0.1 :number style=percent}\n  {{{$n}}}\n",
                ["base/de.ramf2"] = "amount = Betrag\n",
                ["base/fr.ramf2"] = "amount = Montant\n",
                ["feature/en.ramf2"] = "title = Shop\n",
                ["feature/de.ramf2"] = "title = Laden\n",
                ["feature/fr.ramf2"] = "title = Boutique\n",
            };
            foreach (var file in files)
            {
                string path = Path.Combine(root, file.Key);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, file.Value, new UTF8Encoding(false));
            }

            Ramf2Workspace Open()
            {
                var project = new TranslationSource("translations/rax.json", File.ReadAllBytes(Path.Combine(root, "translations/rax.json")));
                TranslationSource[] sources = Directory.EnumerateFiles(root, "*.ramf2", SearchOption.AllDirectories)
                    .Order(StringComparer.Ordinal)
                    .Select(path => new TranslationSource(Path.GetRelativePath(root, path).Replace('\\', '/'), File.ReadAllBytes(path))).ToArray();
                return new Ramf2Workspace(root, project, sources);
            }
            Dictionary<string, byte[]> Snapshot() => Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
                .ToDictionary(path => Path.GetRelativePath(root, path).Replace('\\', '/'), File.ReadAllBytes, StringComparer.Ordinal);
            static void AssertSnapshot(Dictionary<string, byte[]> expected, Dictionary<string, byte[]> actual, string message)
            {
                Assert.Equal(string.Join('|', expected.Keys.Order(StringComparer.Ordinal)), string.Join('|', actual.Keys.Order(StringComparer.Ordinal)), message);
                foreach (var file in expected) Assert.True(actual[file.Key].SequenceEqual(file.Value), message + ": " + file.Key);
            }
            JsonObject Config() => JsonNode.Parse(File.ReadAllBytes(Path.Combine(root, "translations/rax.json")))!.AsObject();

            // A rename edits the base resource of every locale; it is planned without touching disk and commits as one transaction.
            Dictionary<string, byte[]> beforeRename = Snapshot();
            TranslationWorkspaceTransactionPlan rename = Open().Rename(["amount"], "total");
            Assert.Equal("app", rename.CatalogId);
            Assert.True(rename.IsValid, "The RAMF2 transaction did not validate.");
            Assert.True(rename.Edits.Count > 1, "The rename did not span several files.");
            AssertSnapshot(beforeRename, Snapshot(), "Execution-v2 planning changed disk before commit");

            try { TranslationWorkspaceTransaction.CommitForTesting(rename, 1); }
            catch (Exception) { }
            Assert.True(TranslationWorkspaceTransaction.GetPending(root) is not null, "Interrupted execution-v2 commit left no recovery journal.");
            TranslationWorkspaceTransaction.Recover(root, TranslationWorkspaceRecoveryMode.Rollback);
            AssertSnapshot(beforeRename, Snapshot(), "Execution-v2 rollback did not restore the mounted project byte-identically");

            TranslationWorkspaceTransaction.Commit(Open().Rename(["amount"], "total"));
            foreach (string locale in new[] { "en", "de", "fr" })
                Assert.True(File.ReadAllText(Path.Combine(root, "base", locale + ".ramf2")).StartsWith("total =", StringComparison.Ordinal), "Mounted base resource was not renamed: " + locale);
            Assert.Equal("title = Shop\n", File.ReadAllText(Path.Combine(root, "feature/en.ramf2")), "The rename changed another source root.");
            Assert.Equal(2, Config()["sourceRoots"]!.AsArray().Count, "The commit lost mounted source roots.");
            Assert.True(TranslationWorkspaceTransaction.GetPending(root) is null, "Successful execution-v2 commit retained a transaction journal.");
        }
        finally { Directory.Delete(root, true); }
    }
}
