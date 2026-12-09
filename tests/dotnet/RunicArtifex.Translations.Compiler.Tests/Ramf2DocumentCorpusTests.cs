using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using RunicArtifex.Translations.Compiler.Generation;
using TUnit.Core;

using RunicArtifex.Translations.Generated;

namespace RunicArtifex.Translations.Compiler.Tests;

// The shared ramf2-document-v1 corpus (W220-004 acceptance): compiler diagnostics, linked and
// pack-loaded .NET rendering, generated and dynamic ESM rendering, and the pack rejection
// taxonomy all consume the same index.json.
[Category("ramf2-semantic-v5")]
internal sealed class Ramf2DocumentCorpusTests
{
    private static string Root => RepositoryPaths.Resolve("specs", "translations", "corpus", "ramf2-document-v1");

    [Test, DisplayName("RAMF2 document corpus freezes the linked contract skeletons and artifacts")]
    public void Contract()
    {
        using JsonDocument index = Index();
        Ramf2ProjectV5 project = Compile();
        JsonElement root = index.RootElement;
        Assert.Equal(2, root.GetProperty("corpusVersion").GetInt32());
        Assert.Equal("rax-ramf2-document-v1-conformance", root.GetProperty("identity").GetString());
        JsonElement contracts = root.GetProperty("contracts");
        Assert.Equal(contracts.GetProperty("messageAstVersion").GetInt32(), Ramf2ProjectV5.MessageGrammarVersion);
        Assert.Equal(contracts.GetProperty("localeArtifactVersion").GetInt32(), Ramf2LocaleArtifactV5.ArtifactVersion);
        Assert.Equal(contracts.GetProperty("runtimeAbiVersion").GetInt32(), Ramf2ProjectV5.RuntimeAbiVersion);
        using JsonDocument markup = JsonDocument.Parse(project.MarkupContract);
        Assert.Equal(contracts.GetProperty("markupContractVersion").GetInt32(), markup.RootElement.GetProperty("version").GetInt32());
        foreach (System.Text.Json.JsonProperty message in root.GetProperty("messages").EnumerateObject())
        {
            JsonElement linked = markup.RootElement.GetProperty("messages").GetProperty(message.Name);
            Assert.Equal(message.Value.GetProperty("content").GetString(), linked.GetProperty("content").GetString(), message.Name + " content");
            Assert.Equal(Strings(message.Value.GetProperty("skeletons")), Strings(linked.GetProperty("skeletons")), message.Name + " skeletons");
        }
        Assert.Equal(string.Join('|', root.GetProperty("messages").EnumerateObject().Select(item => item.Name).Order(StringComparer.Ordinal)),
            string.Join('|', project.CanonicalMessages.Select(item => item.Key).Order(StringComparer.Ordinal)), "Corpus message keys");
        JsonElement deterministic = root.GetProperty("determinism");
        Assert.Equal(deterministic.GetProperty("callerFingerprint").GetString(), project.CallerFingerprint, "Caller fingerprint golden");
        foreach (Ramf2LocaleV5 locale in project.Locales)
        {
            Assert.Equal(deterministic.GetProperty("localeArtifactSha256").GetProperty(locale.Tag).GetString(), Ramf2LocaleArtifactV5.Render(project, locale.Tag).Sha256,
                "Locale artifact digest golden for " + locale.Tag);
            Assert.Equal(deterministic.GetProperty("localeArtifactSha256").GetProperty(locale.Tag).GetString(),
                "sha256:" + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(CompiledCorpus.Artifact("ramf2-document-v1/" + locale.Tag))),
                "Committed compiled artifact for " + locale.Tag);
        }
    }

    [Test, DisplayName("RAMF2 document corpus compiler cases report the expected diagnostics")]
    public void CompilerCases()
    {
        using JsonDocument index = Index();
        foreach (JsonElement test in index.RootElement.GetProperty("compilerCases").EnumerateArray())
        {
            string id = test.GetProperty("id").GetString()!;
            const string manifest = "{\"schemaVersion\":1,\"catalog\":\"cases\",\"code\":{\"namespace\":\"Corpus\",\"className\":\"CaseText\"},\"baseLocale\":\"en\",\"locales\":[\"en\",\"de\"],\"validation\":{\"translationCompleteness\":\"allow\"}}";
            TranslationSource[] sources = test.GetProperty("sources").EnumerateObject()
                .Select(source => new TranslationSource("translations/" + source.Name + ".ramf2", Encoding.UTF8.GetBytes(source.Value.GetString()!))).ToArray();
            Ramf2ProjectCompilation result = TranslationCompiler.CompileRamf2ProjectV5(new TranslationSource("translations/rax.json", Encoding.UTF8.GetBytes(manifest)), sources);
            Assert.Equal(Strings(test.GetProperty("diagnostics")), DiagnosticList(result), id + ": " + string.Join("; ", result.Diagnostics.Select(item => item.Id + " " + item.Message)));
            Assert.Equal(test.GetProperty("success").GetBoolean(), result.Success, id + " success");
        }
    }

    [Test, NotInParallel, DisplayName("RAMF2 document corpus agrees across linked .NET loaded packs generated ESM and dynamic ESM packs")]
    public void Execution()
    {
        using JsonDocument index = Index();
        Ramf2ProjectV5 project = Compile();
        var contract = Ramf2MarkupContract.Link(project.MarkupContract);
        var documents = new Ramf2DocumentRenderer(contract);
        var inline = new Ramf2InlineRenderer(contract);
        var verified = new Dictionary<string, VerifiedExternalTranslationPack>(StringComparer.Ordinal);
        // The pack route reads the committed compiled artifacts against their committed contracts.
        foreach (Ramf2LocaleV5 locale in project.Locales) verified.Add(locale.Tag, CompiledCorpus.Load("ramf2-document-v1/" + locale.Tag));
        JsonElement slotDefinitions = index.RootElement.GetProperty("slots");

        foreach (JsonElement test in index.RootElement.GetProperty("executions").EnumerateArray())
        {
            string id = test.GetProperty("id").GetString()!, locale = test.GetProperty("locale").GetString()!, key = test.GetProperty("key").GetString()!;
            JsonElement expected = test.GetProperty("expected");
            Ramf2TranslationV5 linked = project.Locales.Single(item => item.Tag == locale).ResolvedResources.Single(item => item.Key == key);
            Ramf2MessageContractV5 messageContract = project.CanonicalMessages.Single(item => item.Key == key);
            TextArgument[] arguments = Arguments(test.GetProperty("arguments"));
            var slots = new Dictionary<string, MarkupBinding>(StringComparer.Ordinal);
            foreach (JsonElement slot in test.GetProperty("slots").EnumerateArray())
            {
                JsonElement definition = slotDefinitions.GetProperty(slot.GetString()!);
                string label = definition.TryGetProperty("accessibleName", out JsonElement name) ? name.GetString()! : "";
                slots.Add(slot.GetString()!, definition.GetProperty("kind").GetString() switch
                {
                    "rax:link" => new InlineLinkBinding(new Uri(definition.GetProperty("href").GetString()!, UriKind.Absolute)),
                    "rax:icon" => new InlineIconBinding(definition.GetProperty("asset").GetString()!, false, _ => label),
                    _ => new InlineActionBinding(() => { }),
                });
            }
            CompiledRamf2Message direct = Ramf2V1CorpusTests.Lower(linked.Message with { Inputs = messageContract.Inputs }, linked.ContentLocale);
            CompiledRamf2Message loaded = verified[locale].Messages.Single(item => item.Key.Name == key).Message!.Ramf2V5!;
            foreach ((string source, CompiledRamf2Message message) in new[] { ("linked", direct), ("pack", loaded) })
            {
                var content = new LocalizedDocumentContent(message.FormatContent(arguments, locale));
                string name = id + "/" + source;
                Assert.Equal(expected.GetProperty("contentLocale").GetString(), content.Locale, name + " content locale");
                Assert.Equal(Canonical(expected.GetProperty("blocks")), Blocks(documents.Render(key, content, slots)), name + " blocks");
                foreach (JsonElement projection in expected.GetProperty("plainText").EnumerateArray())
                    Assert.Equal(projection.GetProperty("value").GetString(), documents.ToPlainText(key, content, slots, Options(projection.GetProperty("options"))), name + " plain text");
                if (expected.TryGetProperty("plainTextRejected", out JsonElement rejected))
                    foreach (JsonElement projection in rejected.EnumerateArray())
                        Assert.Throws<TranslationFormatException>(() => documents.ToPlainText(key, content, slots, Options(projection.GetProperty("options"))), name + " rejected plain text");
            }
        }

        foreach (JsonElement test in index.RootElement.GetProperty("rendererRejections").EnumerateArray())
        {
            string key = test.GetProperty("key").GetString()!;
            LocalizedTextContent content = verified["en"].Messages.Single(item => item.Key.Name == key).Message!.Ramf2V5!.FormatContent([], "en");
            if (test.GetProperty("renderer").GetString() == "document")
                Assert.Throws<TranslationFormatException>(() => documents.Render(key, new LocalizedDocumentContent(content)), test.GetProperty("id").GetString()!);
            else
                Assert.Throws<TranslationFormatException>(() => inline.Render(key, content), test.GetProperty("id").GetString()!);
        }

        RunEsm(project, index.RootElement);
    }

    // W220-005: the generated DOM document adapter renders every execution to the canonical HTML in
    // html.json (the Svelte adapter checks the same oracle), and retires links and actions on replace and clear.
    [Test, NotInParallel, DisplayName("RAMF2 document corpus renders the shared HTML oracle through the generated DOM adapter and retires callbacks")]
    public void DomAdapter()
    {
        using JsonDocument index = Index();
        Ramf2ProjectV5 project = Compile();
        string directory = Ramf2V1CorpusTests.Write(TranslationOutputRenderer.RenderRamf2V5EsmModules(project));
        try
        {
            File.WriteAllText(Path.Combine(directory, "index.json"), index.RootElement.GetRawText(), new UTF8Encoding(false));
            File.Copy(Path.Combine(Root, "html.json"), Path.Combine(directory, "html.json"));
            foreach (Ramf2LocaleV5 locale in project.Locales)
                File.WriteAllBytes(Path.Combine(directory, locale.Tag + ".json"), CompiledCorpus.Artifact("ramf2-document-v1/" + locale.Tag));
            File.WriteAllText(Path.Combine(directory, "dom.mjs"), EsmDomScript, new UTF8Encoding(false));
            Ramf2V1CorpusTests.Run("bun", [Path.Combine(directory, "dom.mjs")], directory);
        }
        finally { Directory.Delete(directory, true); }
    }

    // The pack cases are recipes over the committed German artifact (packBase), read against its committed contract.
    [Test, DisplayName("RAMF2 document corpus pack rejection taxonomy holds in .NET for the committed artifact and recipes")]
    public void InvalidPacks()
    {
        using JsonDocument index = Index();
        byte[] artifact = PackBase(index);
        TranslationPackContract contract = CompiledCorpus.PackContract("ramf2-document-v1/de");
        foreach (JsonElement test in index.RootElement.GetProperty("invalidPacks").EnumerateArray())
        {
            string id = test.GetProperty("id").GetString()!;
            try
            {
                _ = TranslationPackLoader.VerifyAsync(new ExternalTranslationPack(CompiledCorpus.Apply(artifact, test)), contract).AsTask().GetAwaiter().GetResult();
                throw new InvalidOperationException("Invalid pack was accepted: " + id);
            }
            catch (TranslationPackException exception)
            {
                Assert.Equal(test.GetProperty("rejection").GetString(), exception.RejectionId, id);
            }
        }
        // Equivalent encodings of the same pack that both loaders accept.
        foreach (JsonElement test in index.RootElement.GetProperty("validPacks").EnumerateArray())
        {
            string id = test.GetProperty("id").GetString()!;
            try { _ = TranslationPackLoader.VerifyAsync(new ExternalTranslationPack(CompiledCorpus.Apply(artifact, test)), contract).AsTask().GetAwaiter().GetResult(); }
            catch (TranslationPackException exception) { throw new InvalidOperationException("Valid pack was rejected: " + id + " " + exception.RejectionId, exception); }
        }
    }

    [Test, NotInParallel, DisplayName("RAMF2 document corpus pack rejection taxonomy holds in ESM for the committed artifact and recipes")]
    public void InvalidPacksEsm()
    {
        using JsonDocument index = Index();
        byte[] artifact = PackBase(index);
        string directory = Ramf2V1CorpusTests.Write(TranslationOutputRenderer.RenderRamf2V5EsmModules(Compile()));
        try
        {
            foreach (string section in new[] { "invalidPacks", "validPacks" })
                foreach (JsonElement test in index.RootElement.GetProperty(section).EnumerateArray())
                    File.WriteAllBytes(Path.Combine(directory, test.GetProperty("id").GetString()! + ".json"), CompiledCorpus.Apply(artifact, test));
            File.WriteAllText(Path.Combine(directory, "index.json"), index.RootElement.GetRawText(), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(directory, "invalid.mjs"), EsmInvalidScript, new UTF8Encoding(false));
            Ramf2V1CorpusTests.Run("bun", [Path.Combine(directory, "invalid.mjs")], directory);
        }
        finally { Directory.Delete(directory, true); }
    }

    private static byte[] PackBase(JsonDocument index) => File.ReadAllBytes(Path.Combine(Root, index.RootElement.GetProperty("packBase").GetString()!));

    private static void RunEsm(Ramf2ProjectV5 project, JsonElement index)
    {
        string directory = Ramf2V1CorpusTests.Write(TranslationOutputRenderer.RenderRamf2V5EsmModules(project));
        try
        {
            File.WriteAllText(Path.Combine(directory, "index.json"), index.GetRawText(), new UTF8Encoding(false));
            foreach (Ramf2LocaleV5 locale in project.Locales)
                File.WriteAllBytes(Path.Combine(directory, locale.Tag + ".json"), CompiledCorpus.Artifact("ramf2-document-v1/" + locale.Tag));
            File.WriteAllText(Path.Combine(directory, "corpus.mjs"), EsmExecutionScript, new UTF8Encoding(false));
            Ramf2V1CorpusTests.Run("bun", [Path.Combine(directory, "corpus.mjs")], directory);
        }
        finally { Directory.Delete(directory, true); }
    }

    internal static Ramf2ProjectV5 Compile()
    {
        using JsonDocument index = Index();
        JsonElement project = index.RootElement.GetProperty("project");
        TranslationSource manifest = new("translations/rax.json", File.ReadAllBytes(Path.Combine(Root, project.GetProperty("manifest").GetString()!)));
        TranslationSource[] sources = project.GetProperty("sources").EnumerateArray()
            .Select(path => new TranslationSource("translations/" + path.GetString(), File.ReadAllBytes(Path.Combine(Root, path.GetString()!)))).ToArray();
        Ramf2ProjectCompilation result = TranslationCompiler.CompileRamf2ProjectV5(manifest, sources);
        Assert.True(result.Success, string.Join("; ", result.Diagnostics.Select(item => item.Id + ": " + item.Message)));
        Assert.Equal(Strings(project.GetProperty("diagnostics")), DiagnosticList(result),
            "The corpus project diagnostics: " + string.Join("; ", result.Diagnostics.Select(item => item.Id + ": " + item.Message)));
        return result.Project!;
    }

    private static string DiagnosticList(Ramf2ProjectCompilation result) => string.Join('|', result.Diagnostics
        .Select(diagnostic => diagnostic.Id + ":" + Path.GetFileNameWithoutExtension(diagnostic.Location.Path) + ":" + (diagnostic.Severity == TranslationDiagnosticSeverity.Error ? "error" : "warning"))
        .Order(StringComparer.Ordinal));

    private static JsonDocument Index() => JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Root, "index.json")));

    private static string Strings(JsonElement values) => string.Join('|', values.EnumerateArray().Select(item => item.GetString()));

    private static TextArgument[] Arguments(JsonElement values) => values.EnumerateObject().Select(item =>
    {
        string type = item.Value.GetProperty("type").GetString()!, value = item.Value.GetProperty("value").GetString()!;
        TextArgument carrier = type switch
        {
            "string" => new TextArgument("_", value),
            "int64" => new TextArgument("_", long.Parse(value, CultureInfo.InvariantCulture)),
            _ => throw new InvalidOperationException("Unsupported corpus argument carrier " + type),
        };
        return TextArgument.CreateRamf2(item.Name, carrier);
    }).ToArray();

    private static Ramf2PlainTextOptions Options(JsonElement options) => new()
    {
        AllowActionLabels = options.TryGetProperty("allowActionLabels", out JsonElement actions) && actions.GetBoolean(),
        AnnotateLinkDestinations = options.TryGetProperty("annotateLinkDestinations", out JsonElement links) && links.GetBoolean(),
        ListMarker = options.TryGetProperty("listMarker", out JsonElement marker) ? marker.GetString()! : "- ",
        // A corpus projection is a template in which {text} stands for the projected children.
        Custom = options.TryGetProperty("custom", out JsonElement custom)
            ? custom.EnumerateObject().ToDictionary(item => item.Name, item =>
            {
                string template = item.Value.GetString()!;
                return (Func<Ramf2PlainTextElement, string>)(element => template.Replace("{text}", element.Text, StringComparison.Ordinal));
            }, StringComparer.Ordinal)
            : null,
    };

    private static readonly JsonWriterOptions WriterOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static string Canonical(JsonElement value) => JsonNode.Parse(value.GetRawText())!.ToJsonString(new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    // The corpus tree shape: a list block has "blocks", a leaf block "inlines"; an inline element
    // has "children"; a text run is a string. Options are written in ordinal key order.
    private static string Blocks(IReadOnlyList<DocumentBlock> blocks)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, WriterOptions))
        {
            writer.WriteStartArray();
            foreach (DocumentBlock block in blocks) WriteBlock(writer, block);
            writer.WriteEndArray();
        }
        return Encoding.UTF8.GetString(stream.ToArray());

        static void WriteBlock(Utf8JsonWriter writer, DocumentBlock block)
        {
            Assert.True(block.Binding is null && !block.Implicit, "Document profile v1 blocks are unbound and explicit.");
            writer.WriteStartObject();
            writer.WriteString("name", block.Name);
            WriteOptions(writer, block.Options);
            writer.WriteString("occurrence", block.Occurrence);
            if (block.Name is "rax:ul" or "rax:ol")
            {
                writer.WriteStartArray("blocks");
                foreach (DocumentBlock child in block.Blocks) WriteBlock(writer, child);
            }
            else
            {
                writer.WriteStartArray("inlines");
                foreach (InlineMarkupRun run in block.Inlines) WriteRun(writer, run);
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        static void WriteRun(Utf8JsonWriter writer, InlineMarkupRun run)
        {
            if (run.Text is not null) { writer.WriteStringValue(run.Text); return; }
            writer.WriteStartObject();
            writer.WriteString("name", run.Name);
            WriteOptions(writer, run.Options);
            writer.WriteString("occurrence", run.Occurrence);
            writer.WriteStartArray("children");
            foreach (InlineMarkupRun child in run.Children) WriteRun(writer, child);
            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        static void WriteOptions(Utf8JsonWriter writer, IReadOnlyDictionary<string, string> options)
        {
            writer.WriteStartObject("options");
            foreach (KeyValuePair<string, string> option in options.OrderBy(item => item.Key, StringComparer.Ordinal)) writer.WriteString(option.Key, option.Value);
            writer.WriteEndObject();
        }
    }

    private const string EsmExecutionScript = """
        import { readFile } from "node:fs/promises";
        import { m } from "./documents.esm-v5/messages.js";
        import { actionBinding, bindMarkup, createDocumentRenderer, createInlineRenderer, defineMarkup, iconBinding, linkBinding, toPlainText } from "./documents.esm-v5/runtime.js";
        import { decodeLocalePack, formatDynamicMessage, ramf2Contract } from "./documents.esm-v5/dynamic.js";
        const index=JSON.parse(await readFile(new URL("./index.json",import.meta.url),"utf8"));
        const artifacts=Object.create(null);
        for(const locale of ["en","de","fr"]){const decoded=await decodeLocalePack(new Uint8Array(await readFile(new URL("./"+locale+".json",import.meta.url))),locale);if(!decoded.ok)throw new Error(locale+": "+decoded.reason);artifacts[locale]=decoded.value;}
        const sorted=options=>Object.fromEntries(Object.keys(options).sort().map(name=>[name,options[name]]));
        const lists=new Set(["rax:ul","rax:ol"]);
        const element=({name,options,occurrence,children})=>({name,options:sorted(options),occurrence,children});
        const contractOf=name=>defineMarkup({name,...ramf2Contract.contracts[name]});
        const customNames=Object.keys(ramf2Contract.contracts).filter(name=>!name.startsWith("rax:"));
        const tree=createDocumentRenderer({text:value=>value,element,block:(name,options,children,{occurrence})=>lists.has(name)?{name,options:sorted(options),occurrence,blocks:children}:{name,options:sorted(options),occurrence,inlines:children}},customNames.map(name=>bindMarkup(contractOf(name),element)));
        // A corpus projection is a template in which {text} stands for the projected children.
        const projectionOf=({custom,...options})=>({...options,custom:Object.entries(custom??{}).map(([name,template])=>bindMarkup(contractOf(name),({children})=>template.replaceAll("{text}",children.join(""))))});
        const argsOf=spec=>{const args=Object.create(null);for(const [name,item] of Object.entries(spec))args[name]=item.type==="int64"?BigInt(item.value):item.value;return args;};
        const slotsOf=names=>Object.fromEntries(names.map(name=>{const definition=index.slots[name];return [name,definition.kind==="rax:link"?linkBinding({href:definition.href}):definition.kind==="rax:icon"?iconBinding({asset:definition.asset,decorative:false,accessibleName:()=>definition.accessibleName}):actionBinding({onActivate(){}})];}));
        const check=(value,test,source)=>{
          const id=test.id+"/"+source,slots=slotsOf(test.slots);
          if(value.kind!=="localized-document"||value.locale!==test.expected.contentLocale)throw new Error(id+": kind or content locale "+value.kind+" "+value.locale);
          const actual=JSON.stringify(tree.render(value,{slots}));if(actual!==JSON.stringify(test.expected.blocks))throw new Error(id+": blocks "+actual);
          for(const projection of test.expected.plainText){const text=toPlainText(value,{slots,...projectionOf(projection.options)});if(text!==projection.value)throw new Error(id+": plain text "+JSON.stringify(text));}
          for(const projection of test.expected.plainTextRejected??[]){let failed=false;try{toPlainText(value,{slots,...projectionOf(projection.options)});}catch{failed=true;}if(!failed)throw new Error(id+": plain text accepted");}
        };
        for(const test of index.executions){const args=argsOf(test.arguments);check(formatDynamicMessage(artifacts[test.locale],test.key,args),test,"dynamic");check(Object.keys(test.arguments).length===0?m[test.key]({locale:test.locale}):m[test.key](args,{locale:test.locale}),test,"generated");}
        const inline=createInlineRenderer({text:value=>value,element:({children})=>children.join("")});
        for(const test of index.rendererRejections){const value=m[test.key]({locale:"en"});let failed=false;try{(test.renderer==="document"?tree:inline).render(value,{slots:Object.create(null)});}catch{failed=true;}if(!failed)throw new Error(test.id+": accepted");}
        """;

    private const string EsmDomScript = """
        import { readFile } from "node:fs/promises";
        import { m } from "./documents.esm-v5/messages.js";
        import { actionBinding, bindMarkup, createDomDocumentRenderer, defineMarkup, iconBinding, linkBinding } from "./documents.esm-v5/runtime.js";
        import { decodeLocalePack, formatDynamicMessage, ramf2Contract } from "./documents.esm-v5/dynamic.js";
        const index=JSON.parse(await readFile(new URL("./index.json",import.meta.url),"utf8"));
        const oracle=JSON.parse(await readFile(new URL("./html.json",import.meta.url),"utf8"));
        // A minimal DOM: the adapter only creates elements and text nodes, sets attributes, appends and listens for clicks.
        class FakeElement{constructor(tag){this.tag=tag;this.attributes=new Map();this.children=[];this.listeners=[];}setAttribute(name,value){this.attributes.set(name,String(value));}removeAttribute(name){this.attributes.delete(name);}getAttribute(name){return this.attributes.get(name)??null;}append(...nodes){this.children.push(...nodes);}replaceChildren(...nodes){this.children=[...nodes];}addEventListener(type,listener){if(type==="click")this.listeners.push(listener);}removeEventListener(type,listener){this.listeners=this.listeners.filter(item=>item!==listener);}click(){for(const listener of this.listeners)listener();}}
        const fake={createElement:tag=>new FakeElement(tag),createTextNode:value=>({text:value})};
        // Canonical HTML: attributes in ordinal name order, text escaped for &, < and >, attribute values for & and ".
        const escape=value=>value.replaceAll("&","&amp;").replaceAll("<","&lt;").replaceAll(">","&gt;");
        const html=node=>node.tag===undefined?escape(node.text):"<"+node.tag+[...node.attributes].sort(([a],[b])=>a<b?-1:a>b?1:0).map(([name,value])=>" "+name+"=\""+value.replaceAll("&","&amp;").replaceAll("\"","&quot;")+"\"").join("")+">"+(node.tag==="br"?"":node.children.map(html).join("")+"</"+node.tag+">");
        const find=(node,tag)=>node.tag===tag?node:(node.children??[]).map(child=>find(child,tag)).find(Boolean);
        const contractOf=name=>defineMarkup({name,...ramf2Contract.contracts[name]});
        const customNames=Object.keys(ramf2Contract.contracts).filter(name=>!name.startsWith("rax:"));
        const custom=customNames.map(name=>bindMarkup(contractOf(name),({name,occurrence,children})=>{const node=fake.createElement("span");node.setAttribute("data-rax-markup",name);node.setAttribute("data-rax-occurrence",occurrence);node.append(...children);return node;}));
        const dom=createDomDocumentRenderer(fake,{custom});
        const argsOf=spec=>{const args=Object.create(null);for(const [name,item] of Object.entries(spec))args[name]=item.type==="int64"?BigInt(item.value):item.value;return args;};
        const icon=(definition,accessibleName=()=>definition.accessibleName)=>iconBinding({asset:doc=>{const node=doc.createElement("span");node.append(doc.createTextNode(definition.asset));return node;},decorative:false,accessibleName});
        const slotsOf=names=>Object.fromEntries(names.map(name=>{const definition=index.slots[name];return [name,definition.kind==="rax:link"?linkBinding({href:definition.href}):definition.kind==="rax:icon"?icon(definition):actionBinding({onActivate(){}})];}));
        const artifacts=Object.create(null);
        for(const locale of ["en","de","fr"]){const decoded=await decodeLocalePack(new Uint8Array(await readFile(new URL("./"+locale+".json",import.meta.url))),locale);if(!decoded.ok)throw new Error(locale+": "+decoded.reason);artifacts[locale]=decoded.value;}
        for(const test of index.executions){
          const args=argsOf(test.arguments),slots=slotsOf(test.slots);
          for(const [source,value] of [["dynamic",formatDynamicMessage(artifacts[test.locale],test.key,args)],["generated",Object.keys(test.arguments).length===0?m[test.key]({locale:test.locale}):m[test.key](args,{locale:test.locale})]]){
            const actual=dom.render(value,{slots}).map(html).join("");
            if(actual!==oracle.executions[test.id])throw new Error(test.id+"/"+source+": html "+actual);
          }
        }
        if(Object.keys(oracle.executions).sort().join()!==index.executions.map(test=>test.id).sort().join())throw new Error("html.json must cover every execution");
        // Heading levels are relative to the host's base; beyond h6 the element stays h6 with an explicit aria-level.
        const heading=createDomDocumentRenderer(fake,{headingBase:6}).render(m.whitespace_headings({locale:"en"}),{slots:{}}).map(html).join("");
        if(!heading.startsWith("<h6 class=\"rax-leaf\" data-rax-occurrence=\"h[1]\" lang=\"en\">Title</h6><h6 aria-level=\"7\" class=\"rax-leaf\" data-rax-occurrence=\"h[2]\" lang=\"en\" role=\"heading\">Section</h6>"))throw new Error("heading base: "+heading);
        for(const headingBase of [0,10,1.5,"2"]){let failed=false;try{createDomDocumentRenderer(fake,{headingBase});}catch{failed=true;}if(!failed)throw new Error("headingBase accepted "+headingBase);}
        // A top-level block states dir beside lang when its content direction differs from the page's (default ltr).
        const rtlPage=createDomDocumentRenderer(fake,{pageDirection:"rtl"}).render(m.whitespace_headings({locale:"en"}),{slots:{}}).map(html).join("");
        if(!rtlPage.startsWith("<h2 class=\"rax-leaf\" data-rax-occurrence=\"h[1]\" dir=\"ltr\" lang=\"en\">Title</h2>"))throw new Error("pageDirection rtl: "+rtlPage);
        if(createDomDocumentRenderer(fake,{pageDirection:"rtl"}).extend([]).render(m.whitespace_headings({locale:"en"}),{slots:{}}).map(html).join("")!==rtlPage)throw new Error("extend keeps pageDirection");
        for(const pageDirection of ["auto","RTL",1]){let failed=false;try{createDomDocumentRenderer(fake,{pageDirection});}catch{failed=true;}if(!failed)throw new Error("pageDirection accepted "+pageDirection);}
        // Without pageDirection, the page's direction is read per render from <html dir>, else the active locale's (en here).
        let htmlDir=null;const page={...fake,documentElement:{getAttribute:name=>name==="dir"?htmlDir:null}};
        const byPage=createDomDocumentRenderer(page),english=()=>byPage.render(m.whitespace_headings({locale:"en"}),{slots:{}}).map(html).join("");
        if(english().includes(" dir="))throw new Error("no <html dir>, en active: "+english());
        htmlDir="rtl";if(english()!==rtlPage)throw new Error("<html dir=rtl>: "+english());
        htmlDir="auto";if(english().includes(" dir="))throw new Error("<html dir=auto> falls back to the active locale: "+english());
        if(createDomDocumentRenderer(fake).render(m.whitespace_headings({locale:"en"}),{slots:{}}).map(html).join("").includes(" dir="))throw new Error("a document without documentElement uses the active locale");
        // Callback retirement: setContent and clearContent retire the previous render, even for retained detached nodes.
        let calls=0;
        const live={guide:linkBinding({href:"https://example.test/guide"}),check:actionBinding({onActivate(){calls++;}})};
        const backup=m.guide_backup({fileName:"report.txt"},{locale:"en"}),target=fake.createElement("div");
        dom.setContent(target,backup,{slots:live});
        const first=find(target,"button"),firstLink=find(target,"a");
        first.click();if(calls!==1)throw new Error("the action did not fire once");
        let rejected=false;try{dom.setContent(target,backup,{slots:{guide:live.guide}});}catch{rejected=true;}
        if(!rejected||find(target,"button")!==first)throw new Error("a rejected render replaced the displayed content");
        first.click();if(calls!==2)throw new Error("a rejected render retired the displayed content");
        dom.setContent(target,backup,{slots:live});
        const second=find(target,"button");
        if(second===first)throw new Error("setContent reused the previous action");
        first.click();if(calls!==2)throw new Error("a replaced action remained active");
        if(firstLink.getAttribute("href")!==null||first.getAttribute("disabled")===null)throw new Error("a replaced link or action was not retired");
        if(first.listeners.length!==0)throw new Error("a retired action kept its application callback");
        second.click();if(calls!==3)throw new Error("the replacement action is inactive");
        dom.clearContent(target);
        second.click();if(calls!==3||target.children.length!==0)throw new Error("clearContent left an active action");
        // A nested render from an icon's accessibleName restores the outer render's lifetime: the outer link
        // after the icon is still tracked and retired with its own render.
        let nested=0;
        const reentrant={guide:live.guide,star:icon(index.slots.star,()=>{nested++;dom.render(backup,{slots:live});return "Star";})};
        dom.setContent(target,m.formatting_marks({locale:"en"}),{slots:reentrant});
        const outerLink=find(target,"a");
        if(nested!==1||outerLink.getAttribute("href")!=="https://example.test/guide")throw new Error("a nested render broke the outer render");
        dom.clearContent(target);
        if(outerLink.getAttribute("href")!==null)throw new Error("the outer render lost its lifetime after a nested render");
        """;

    private const string EsmInvalidScript = """
        import { readFile } from "node:fs/promises";
        import { decodeLocalePack } from "./documents.esm-v5/dynamic.js";
        const index=JSON.parse(await readFile(new URL("./index.json",import.meta.url),"utf8"));
        for(const test of index.invalidPacks){const decoded=await decodeLocalePack(new Uint8Array(await readFile(new URL("./"+test.id+".json",import.meta.url))),"de");if(decoded.ok||decoded.reason!==test.rejection)throw new Error(test.id+": "+decoded.reason+" != "+test.rejection);}
        for(const test of index.validPacks){const decoded=await decodeLocalePack(new Uint8Array(await readFile(new URL("./"+test.id+".json",import.meta.url))),"de");if(!decoded.ok)throw new Error(test.id+": valid pack rejected as "+decoded.reason);}
        """;
}
