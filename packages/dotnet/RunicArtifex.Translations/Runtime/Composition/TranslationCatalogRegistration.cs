using System;

namespace RunicArtifex.Translations;

/// <summary>Creates the provider of a generated catalog, with the signature of the generated <c>CreateProvider</c>.</summary>
public delegate ITranslationProvider TranslationProviderFactory(
    ITextValueFormatter? valueFormatter,
    ITranslationSnapshotFactory? snapshotFactory,
    TranslationOptions? options);

/// <summary>
/// Describes a generated catalog to a <see cref="TranslationContext"/>: its ID, its contract and how to create its provider.
/// </summary>
/// <remarks>
/// Generated code exposes one as <c>XCatalog.Registration</c>, public when the catalog is public, so an application can
/// register a library's catalog and attach overlays to it without code in the library. For a catalog generated before
/// <c>Registration</c> existed, create one from the generated constants and <c>CreateProvider</c>:
/// <c>new TranslationCatalogRegistration(XCatalog.CatalogId, XCatalog.DefaultLocale, XCatalog.ContractFingerprint,
/// XCatalog.Ramf2MarkupContract, XCatalog.CreateProvider)</c>.
/// </remarks>
public sealed class TranslationCatalogRegistration
{
    private readonly TranslationProviderFactory _providerFactory;
    // Generated registrations read the generated contract through this, so a Hot Reload update that changes it is seen.
    private readonly Func<string>? _markupContractSource;
    private readonly string? _markupContract;
    private readonly Func<ITranslationManager, IReadableMessages>? _readableMessagesFactory;

    /// <summary>Describes a catalog.</summary>
    /// <param name="catalogId">The stable catalog ID (<c>XCatalog.CatalogId</c>).</param>
    /// <param name="defaultLocale">The canonical default locale (<c>XCatalog.DefaultLocale</c>).</param>
    /// <param name="contractFingerprint">The generated contract fingerprint (<c>XCatalog.ContractFingerprint</c>), used to resolve references.</param>
    /// <param name="ramf2MarkupContract">The generated markup contract (<c>XCatalog.Ramf2MarkupContract</c>), used to check overlays.</param>
    /// <param name="providerFactory">Creates the catalog's provider (<c>XCatalog.CreateProvider</c>).</param>
    public TranslationCatalogRegistration(
        string catalogId,
        string defaultLocale,
        string contractFingerprint,
        string ramf2MarkupContract,
        TranslationProviderFactory providerFactory)
        : this(catalogId, defaultLocale, contractFingerprint, ramf2MarkupContract, providerFactory, readableMessagesFactory: null)
    {
    }

    /// <summary>Describes a catalog and how to create its readable message surface.</summary>
    /// <param name="catalogId">The stable catalog ID (<c>XCatalog.CatalogId</c>).</param>
    /// <param name="defaultLocale">The canonical default locale (<c>XCatalog.DefaultLocale</c>).</param>
    /// <param name="contractFingerprint">The generated contract fingerprint (<c>XCatalog.ContractFingerprint</c>), used to resolve references.</param>
    /// <param name="ramf2MarkupContract">The generated markup contract (<c>XCatalog.Ramf2MarkupContract</c>), used to check overlays.</param>
    /// <param name="providerFactory">Creates the catalog's provider (<c>XCatalog.CreateProvider</c>).</param>
    /// <param name="readableMessagesFactory">
    /// Creates the generated readable surface over a manager of this catalog (<c>manager =&gt; new XText(manager).Messages</c>),
    /// so adapters such as the WPF <c>TranslationSource.ForCatalog</c> can resolve the catalog's messages by name; or
    /// <see langword="null"/> when the catalog has no readable surface.
    /// </param>
    public TranslationCatalogRegistration(
        string catalogId,
        string defaultLocale,
        string contractFingerprint,
        string ramf2MarkupContract,
        TranslationProviderFactory providerFactory,
        Func<ITranslationManager, IReadableMessages>? readableMessagesFactory)
        : this(catalogId, defaultLocale, contractFingerprint, providerFactory, readableMessagesFactory)
    {
        ArgumentNullException.ThrowIfNull(ramf2MarkupContract);
        _markupContract = ramf2MarkupContract;
    }

    /// <summary>Describes a catalog whose markup contract is read when it is used, as generated registrations do.</summary>
    /// <param name="catalogId">The stable catalog ID (<c>XCatalog.CatalogId</c>).</param>
    /// <param name="defaultLocale">The canonical default locale (<c>XCatalog.DefaultLocale</c>).</param>
    /// <param name="contractFingerprint">The generated contract fingerprint (<c>XCatalog.ContractFingerprint</c>), used to resolve references.</param>
    /// <param name="ramf2MarkupContract">
    /// Returns the generated markup contract (<c>() =&gt; XCatalog.Ramf2MarkupContract</c>), used to check overlays. A .NET Hot
    /// Reload update can change the contract without a restart; overlays are then checked against the new one.
    /// </param>
    /// <param name="providerFactory">Creates the catalog's provider (<c>XCatalog.CreateProvider</c>).</param>
    public TranslationCatalogRegistration(
        string catalogId,
        string defaultLocale,
        string contractFingerprint,
        Func<string> ramf2MarkupContract,
        TranslationProviderFactory providerFactory)
        : this(catalogId, defaultLocale, contractFingerprint, ramf2MarkupContract, providerFactory, readableMessagesFactory: null)
    {
    }

    /// <summary>
    /// Describes a catalog whose markup contract is read when it is used, and how to create its readable message surface,
    /// as generated registrations do.
    /// </summary>
    /// <param name="catalogId">The stable catalog ID (<c>XCatalog.CatalogId</c>).</param>
    /// <param name="defaultLocale">The canonical default locale (<c>XCatalog.DefaultLocale</c>).</param>
    /// <param name="contractFingerprint">The generated contract fingerprint (<c>XCatalog.ContractFingerprint</c>), used to resolve references.</param>
    /// <param name="ramf2MarkupContract">
    /// Returns the generated markup contract (<c>() =&gt; XCatalog.Ramf2MarkupContract</c>), used to check overlays. A .NET Hot
    /// Reload update can change the contract without a restart; overlays are then checked against the new one.
    /// </param>
    /// <param name="providerFactory">Creates the catalog's provider (<c>XCatalog.CreateProvider</c>).</param>
    /// <param name="readableMessagesFactory">
    /// Creates the generated readable surface over a manager of this catalog (<c>manager =&gt; new XText(manager).Messages</c>),
    /// so adapters such as the WPF <c>TranslationSource.ForCatalog</c> can resolve the catalog's messages by name; or
    /// <see langword="null"/> when the catalog has no readable surface.
    /// </param>
    public TranslationCatalogRegistration(
        string catalogId,
        string defaultLocale,
        string contractFingerprint,
        Func<string> ramf2MarkupContract,
        TranslationProviderFactory providerFactory,
        Func<ITranslationManager, IReadableMessages>? readableMessagesFactory)
        : this(catalogId, defaultLocale, contractFingerprint, providerFactory, readableMessagesFactory)
    {
        ArgumentNullException.ThrowIfNull(ramf2MarkupContract);
        _markupContractSource = ramf2MarkupContract;
    }

    private TranslationCatalogRegistration(
        string catalogId,
        string defaultLocale,
        string contractFingerprint,
        TranslationProviderFactory providerFactory,
        Func<ITranslationManager, IReadableMessages>? readableMessagesFactory)
    {
        ArgumentNullException.ThrowIfNull(catalogId);
        ArgumentNullException.ThrowIfNull(defaultLocale);
        ArgumentNullException.ThrowIfNull(contractFingerprint);
        ArgumentNullException.ThrowIfNull(providerFactory);
        if (!TranslationDataValidation.IsCatalog(catalogId))
            throw new ArgumentException("The catalog identifier is not canonical.", nameof(catalogId));
        if (!LocaleTag.TryCanonicalize(defaultLocale, out string canonical) || !string.Equals(canonical, defaultLocale, StringComparison.Ordinal))
            throw new ArgumentException("The default locale must be a canonical BCP 47 tag.", nameof(defaultLocale));
        if (!TranslationPackValidation.IsFingerprint(contractFingerprint))
            throw new ArgumentException("The contract fingerprint must be lowercase sha256 hexadecimal text.", nameof(contractFingerprint));
        CatalogId = catalogId;
        DefaultLocale = defaultLocale;
        ContractFingerprint = contractFingerprint;
        _providerFactory = providerFactory;
        _readableMessagesFactory = readableMessagesFactory;
    }

    /// <summary>The stable catalog ID.</summary>
    public string CatalogId { get; }

    /// <summary>The canonical default locale.</summary>
    public string DefaultLocale { get; }

    /// <summary>The generated contract fingerprint.</summary>
    public string ContractFingerprint { get; }

    /// <summary>The generated RAMF2 markup contract JSON, read again on each use when the registration was given a source.</summary>
    public string Ramf2MarkupContract => _markupContract ?? _markupContractSource!() ??
        throw new InvalidOperationException($"The markup contract source of catalog '{CatalogId}' returned null.");

    /// <summary>Links the markup contract; one from a source follows Hot Reload updates (<see cref="RunicArtifex.Translations.Ramf2MarkupContract.Link(Func{string})"/>).</summary>
    internal RunicArtifex.Translations.Ramf2MarkupContract LinkMarkupContract() => _markupContractSource is { } source
        ? RunicArtifex.Translations.Ramf2MarkupContract.Link(source)
        : RunicArtifex.Translations.Ramf2MarkupContract.Link(_markupContract!);

    /// <summary>Creates a provider for the catalog, as the generated <c>CreateProvider</c> does.</summary>
    public ITranslationProvider CreateProvider(
        ITextValueFormatter? valueFormatter = null,
        ITranslationSnapshotFactory? snapshotFactory = null,
        TranslationOptions? options = null) =>
        _providerFactory(valueFormatter, snapshotFactory, options) ??
            throw new InvalidOperationException($"The provider factory of catalog '{CatalogId}' returned null.");

    /// <summary>Whether <see cref="CreateReadableMessages"/> can create the catalog's readable surface.</summary>
    public bool HasReadableMessages => _readableMessagesFactory is not null;

    /// <summary>
    /// Creates the generated readable surface (<c>new XText(manager).Messages</c>) over a manager of this catalog, or returns
    /// <see langword="null"/> when the registration has none: the catalog was generated without a readable surface, or the
    /// registration was created by hand without a factory.
    /// </summary>
    /// <param name="manager">A manager of this catalog, such as <c>context.GetManager(CatalogId)</c>.</param>
    public IReadableMessages? CreateReadableMessages(ITranslationManager manager)
    {
        ArgumentNullException.ThrowIfNull(manager);
        if (_readableMessagesFactory is null) return null;
        return _readableMessagesFactory(manager) ??
            throw new InvalidOperationException($"The readable message factory of catalog '{CatalogId}' returned null.");
    }
}
