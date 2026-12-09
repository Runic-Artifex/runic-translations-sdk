using System.Text.Json.Serialization;

namespace RunicArtifex.Translations.Authoring;

[JsonSerializable(typeof(TranslationWorkspaceTransaction.TransactionJournal))]
internal sealed partial class AuthoringJsonContext : JsonSerializerContext;
