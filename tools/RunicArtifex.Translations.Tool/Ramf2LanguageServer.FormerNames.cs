using System;
using System.Text.Json.Nodes;

namespace RunicArtifex.Translations.Tool;

// The Runic Artifex protocol's names in two spellings (D096.5): the current ones (rax/… requests, rax.… commands,
// experimental.rax, rax-library: documents, raxConfigurationSync) and the former ones that a client built before the
// Runic Artifex rename uses (DevKit 0.24: `runic/…` requests, `runic.…` commands, `experimental.runic`, `runic-library:`,  // rax-rename: keep
// `runicProtocol` and `runicConfigurationSync`). The server answers both through 1.0.x, so DevKit 0.24 and a renamed DevKit  // rax-rename: keep
// both work (D079.13, D093.5). Every name is handled in its current spelling; a client that names its initialization
// options in the former spelling only gets the names the server writes (its capabilities, the commands of its code
// actions, the URIs of library documents) in that spelling too. The lines that spell the former names are marked.
internal sealed partial class Ramf2LanguageServer
{
    private const string CurrentNamespace = "rax";
    private const string FormerNamespace = "runic";  // rax-rename: keep
    internal const string FormerLibraryScheme = "runic-library";  // rax-rename: keep
    private const string FormerConfigurationSyncOption = "runicConfigurationSync";  // rax-rename: keep
    private const string FormerProtocolOption = "runicProtocol";  // rax-rename: keep

    // Whether the client named its initialization options in the former spelling only.
    private bool _formerClient;

    /// <summary>A request, notification or command name in the current spelling: a former <c>/x</c> request or <c>.x</c> command is the current one; every other name is unchanged.</summary>
    internal static string CurrentName(string name) =>
        name.Length > FormerNamespace.Length && name.StartsWith(FormerNamespace, StringComparison.Ordinal) && name[FormerNamespace.Length] is '/' or '.'
            ? string.Concat(CurrentNamespace, name.AsSpan(FormerNamespace.Length)) : name;

    /// <summary>A request or command name in the former spelling, the inverse of <see cref="CurrentName"/>.</summary>
    internal static string FormerName(string name) =>
        name.Length > CurrentNamespace.Length && name.StartsWith(CurrentNamespace, StringComparison.Ordinal) && name[CurrentNamespace.Length] is '/' or '.'
            ? string.Concat(FormerNamespace, name.AsSpan(CurrentNamespace.Length)) : name;

    // A request or command name the server writes, in the client's spelling.
    private string ClientName(string name) => _formerClient ? FormerName(name) : name;

    // The scheme of the library documents the server writes, in the client's spelling.
    private string ClientLibraryScheme => _formerClient ? FormerLibraryScheme : LibraryScheme;

    private static bool IsLibraryScheme(string scheme) => scheme == LibraryScheme || scheme == FormerLibraryScheme;

    // Reads the initialization options in either spelling: the configuration synchronization opt-in, and whether the
    // client is a former one (a former option and no current one).
    private void ReadInitializationOptions(JsonNode? options)
    {
        static bool Present(JsonNode? options, string name) => options is JsonObject values && values.ContainsKey(name);
        static bool True(JsonNode? options, string name) => options?[name] is JsonValue value && value.TryGetValue(out bool set) && set;
        _configurationSync = True(options, "raxConfigurationSync") || True(options, FormerConfigurationSyncOption);
        _formerClient = (Present(options, FormerProtocolOption) || Present(options, FormerConfigurationSyncOption)) &&
            !Present(options, "raxProtocol") && !Present(options, "raxConfigurationSync");
    }
}
