using System;
using System.Collections.Generic;
using RunicArtifex.Translations.Compiler;

namespace RunicArtifex.Translations.Authoring;

internal enum TranslationWorkspaceEditKind
{
    Create,
    Replace,
    Delete,
}

internal sealed class TranslationWorkspaceEdit
{
    private readonly byte[]? _utf8Bytes;

    internal TranslationWorkspaceEdit(
        string relativePath,
        TranslationWorkspaceEditKind kind,
        string? expectedRevision,
        byte[]? utf8Bytes)
    {
        RelativePath = relativePath;
        Kind = kind;
        ExpectedRevision = expectedRevision;
        _utf8Bytes = utf8Bytes;
    }

    public string RelativePath { get; }
    public TranslationWorkspaceEditKind Kind { get; }
    public string? ExpectedRevision { get; }
    public byte[]? GetUtf8Bytes() => _utf8Bytes is null ? null : (byte[])_utf8Bytes.Clone();
    internal byte[]? Bytes => _utf8Bytes;
}

internal sealed class TranslationWorkspaceTransactionPlan
{
    private readonly ValidationReceipt _validation;

    internal TranslationWorkspaceTransactionPlan(
        string root,
        string catalogId,
        IReadOnlyList<TranslationWorkspaceEdit> edits,
        Ramf2ProjectCompilation compilation)
    {
        Root = root;
        CatalogId = catalogId;
        Edits = SnapshotEdits(edits);
        _validation = ValidationReceipt.From(compilation);
    }

    public string Root { get; }
    public string CatalogId { get; }
    public IReadOnlyList<TranslationWorkspaceEdit> Edits { get; }
    /// <summary>Whether the selected RAMF2 contract validated the proposed edits.</summary>
    public bool IsValid => _validation.Success;
    internal bool IsCompilerValid => _validation.Success;

    private static System.Collections.ObjectModel.ReadOnlyCollection<TranslationWorkspaceEdit> SnapshotEdits(IReadOnlyList<TranslationWorkspaceEdit> edits)
    {
        ArgumentNullException.ThrowIfNull(edits);
        var snapshot = new TranslationWorkspaceEdit[edits.Count];
        for (int index = 0; index < edits.Count; index++)
            snapshot[index] = edits[index] ?? throw new ArgumentException("A workspace transaction edit cannot be null.", nameof(edits));
        return Array.AsReadOnly(snapshot);
    }

    private readonly record struct ValidationReceipt
    {
        private ValidationReceipt(bool success) => Success = success;
        internal bool Success { get; }
        internal static ValidationReceipt From(Ramf2ProjectCompilation compilation) =>
            new((compilation ?? throw new ArgumentNullException(nameof(compilation))).Success);
    }
}

internal enum TranslationWorkspaceRecoveryMode
{
    Complete,
    Rollback,
}

internal sealed record TranslationPendingTransaction(
    string Root,
    string CatalogId,
    IReadOnlyList<string> Paths);
