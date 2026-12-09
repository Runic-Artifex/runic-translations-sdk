import type {
  EditorDocument,
  EditorMessageDraft,
  EditorMessageOperation,
  EditorMessageProjection,
  EditorNotice,
  EditorProjectCreationRequest,
  EditorReviewSaveRequest,
  EditorReviewSnapshot,
  WorkspaceSnapshot,
  EditorLibraryOverrideRequest,
  EditorLibraryResult,
  EditorLibraryView,
} from "./contracts";

const manifest = document("rax.json", undefined, undefined, {
  $schema: "https://runic-artifex.eu/schemas/translations/project-v1.schema.json",
  schemaVersion: 1,
  catalog: "customer-product",
  code: { namespace: "Customer.Product", className: "ProductText" },
  baseLocale: "de",
  locales: ["de", "en", "fr"],
  validation: { translationCompleteness: "warning", extraLocaleKeys: "error", emptyValues: "error" },
});
manifest.isManifest = true;

let snapshot: WorkspaceSnapshot = {
  root: "/mock/customer-product/translations",
  catalog: {
    id: "customer-product",
    schemaVersion: 1,
    defaultLocale: "de",
    locales: [{ tag: "de" }, { tag: "en", fallback: "de" }, { tag: "fr", fallback: "de" }],
    layers: [{ name: "base", priority: 0 }],
  },
  catalogs: [{
    id: "customer-product",
    manifestPaths: ["rax.json"],
    documentCount: 12,
    localeCount: 3,
    messageCount: 4,
    errorCount: 0,
    warningCount: 0,
    success: true,
  }],
  documents: [
    manifest,
    mf2Document("de/common_save.mf2", "de", "Speichern"),
    mf2Document("de/common_cancel.mf2", "de", "Abbrechen"),
    mf2Document("de/dashboard_welcome.mf2", "de", ".input {$name :string}\nWillkommen zurück, {$name}"),
    mf2Document("de/files_selected.mf2", "de", ".input {$count :integer select=plural}\n.match $count\none {{Eine Datei ausgewählt}}\n* {{{$count} Dateien ausgewählt}}"),
    mf2Document("en/common_save.mf2", "en", "Save"),
    mf2Document("en/common_cancel.mf2", "en", "Cancel"),
    mf2Document("en/dashboard_welcome.mf2", "en", ".input {$name :string}\nWelcome back, {$name}"),
    mf2Document("en/files_selected.mf2", "en", ".input {$count :integer select=plural}\n.match $count\none {{One file selected}}\n* {{{$count} files selected}}"),
    mf2Document("fr/common_save.mf2", "fr", "Enregistrer"),
    mf2Document("fr/common_cancel.mf2", "fr", "Annuler"),
    mf2Document("fr/dashboard_welcome.mf2", "fr", ".input {$name :string}\nBienvenue, {$name}"),
    mf2Document("fr/files_selected.mf2", "fr", ".input {$count :integer select=plural}\n.match $count\none {{Un fichier sélectionné}}\n* {{{$count} fichiers sélectionnés}}"),
  ],
  // The SDK's per-message diagnostics carry their row: a stale review state (RAXTR0090).
  diagnostics: [
    { id: "RAXTR0090", severity: "warning", message: "The 'de' translation of 'common_save' (approved) predates a change to its source; review it, then record it with rax-translations review mark --key common_save --locale de --state <state>.", path: "de/common_save.mf2", line: 1, column: 1, endLine: 1, endColumn: 10, key: "common_save", locale: "de", messagePath: ["common_save"] },
  ],
  success: true,
  review: {
    path: "customer-product.review.json",
    revision: "mock-review-1",
    entries: [
      { key: "common_save", locale: "de", state: "approved", sourceFingerprint: "sha256:outdated", samples: {}, stale: true },
      { key: "dashboard_welcome", locale: "en", state: "needs-review", note: "Check the tone.", samples: { name: "Ada" } },
    ],
    terminology: [{ source: "Save", preferred: "Speichern", locale: "de", note: "Use for action buttons." }],
    // The base text the stale approval was recorded for (#225 P20).
    recordedSources: { common_save: { "sha256:outdated": "Save all changes" } },
  },
  history: { canUndo: false, canRedo: false },
};
const MAXIMUM_HISTORY_ENTRIES = 64;
const MAXIMUM_HISTORY_BYTES = 32 * 1024 * 1024;

let destructiveConfirmation: { token: string; request: string; fingerprint: string } | undefined;
let preparedXliffImport: { token: string; fingerprint: string } | undefined;
let preparedReviewImport: { token: string; fingerprint: string } | undefined;
type MockHistoryEntry =
  | { kind: "document"; label: EditorNotice; path: string; before: EditorDocument; after: EditorDocument; bytes: number }
  | { kind: "review"; label: EditorNotice; before: EditorReviewSnapshot | undefined; after: EditorReviewSnapshot | undefined; bytes: number };
let undoStack: MockHistoryEntry[] = [];
let redoStack: MockHistoryEntry[] = [];
let historyBytes = 0;
let localState = new Map<string, string>();

// Spell checking without a host: English is installed, every other language downloads in a second when asked, and a
// few typos are marked.
const mockMisspelled = new Map([["teh", ["the", "tech"]], ["recieve", ["receive"]], ["documentaton", ["documentation"]], ["fehller", ["Fehler"]]]);
const mockUserWords = new Set<string>();
const mockDownloads = new Map<string, number>();

function mockSpellingLanguage(locale: string): { locale: string; state: string; systemLanguage: boolean; automatic: boolean; dictionary?: string; source?: string; downloadName?: string; downloadSize?: number; bytesReceived?: number; license?: string } {
  const systemLanguage = locale.split("-")[0] === "en";
  if (systemLanguage) return { locale, state: "ready", systemLanguage, automatic: false, dictionary: "en_US", source: "bundled" };
  const started = mockDownloads.get(locale);
  const downloadName = locale.replace("-", "_");
  const downloadSize = 4_400_000;
  if (started === undefined) return { locale, state: "downloadable", systemLanguage, automatic: false, downloadName, downloadSize, license: "GPL-2.0-or-later" };
  const elapsed = Date.now() - started;
  if (elapsed >= 1000) return { locale, state: "ready", systemLanguage, automatic: false, dictionary: downloadName, source: "downloaded" };
  return { locale, state: "downloading", systemLanguage, automatic: false, downloadName, downloadSize, bytesReceived: Math.round(downloadSize * elapsed / 1000) };
}

function mockSpellingStatus(locales: string[]): { systemLanguage: string; languages: ReturnType<typeof mockSpellingLanguage>[] } {
  return { systemLanguage: "en-US", languages: [...new Set(locales)].map(mockSpellingLanguage) };
}

function mockCheckSpelling(request: { locale: string; texts: { id: string; text: string }[] }): unknown {
  const state = mockSpellingLanguage(request.locale).state;
  return {
    locale: request.locale, state,
    results: request.texts.map(({ id, text }) => ({
      id,
      misspellings: state !== "ready" ? [] : [...text.matchAll(/\{[^}]*\}|[\p{L}']+/gu)]
        .filter((match) => !match[0].startsWith("{") && mockMisspelled.has(match[0].toLowerCase()) && !mockUserWords.has(match[0]))
        .map((match) => ({ start: match.index, length: match[0].length, word: match[0] })),
    })),
  };
}

function historySize(value: unknown): number {
  return new TextEncoder().encode(JSON.stringify(value)).byteLength;
}

function clearRedo(): void {
  for (const entry of redoStack) historyBytes -= entry.bytes;
  redoStack = [];
}

function clearHistory(): void {
  undoStack = [];
  redoStack = [];
  historyBytes = 0;
}

function recordHistory(entry: MockHistoryEntry | undefined): void {
  clearRedo();
  if (entry === undefined || entry.bytes > MAXIMUM_HISTORY_BYTES) {
    syncHistory();
    return;
  }
  undoStack = [...undoStack, entry];
  historyBytes += entry.bytes;
  while (undoStack.length > MAXIMUM_HISTORY_ENTRIES || historyBytes > MAXIMUM_HISTORY_BYTES) {
    const oldest = undoStack.shift();
    if (oldest !== undefined) historyBytes -= oldest.bytes;
  }
  syncHistory();
}

function recordDocumentHistory(before: EditorDocument, after: EditorDocument): void {
  const entry = {
    kind: "document" as const,
    label: { code: "ui_backend_history_save", args: [{ name: "path", value: after.path }] },
    path: after.path,
    before: structuredClone(before),
    after: structuredClone(after),
  };
  recordHistory({ ...entry, bytes: historySize(entry) });
}

function recordReviewHistory(before: EditorReviewSnapshot | undefined, after: EditorReviewSnapshot | undefined): void {
  const entry = {
    kind: "review" as const,
    label: { code: "ui_backend_history_review", args: [] },
    before: structuredClone(before),
    after: structuredClone(after),
  };
  recordHistory({ ...entry, bytes: historySize(entry) });
}

function applyHistoryEntry(entry: MockHistoryEntry, undo: boolean): boolean {
  if (entry.kind === "document") {
    const current = snapshot.documents.find((document) => document.path === entry.path);
    const expected = undo ? entry.after : entry.before;
    const replacement = undo ? entry.before : entry.after;
    if (current?.revision !== expected.revision) return false;
    snapshot.documents = snapshot.documents.map((document) =>
      document.path === entry.path ? structuredClone(replacement) : document);
    return true;
  }

  const expected = undo ? entry.after : entry.before;
  const replacement = undo ? entry.before : entry.after;
  if (snapshot.review?.revision !== expected?.revision) return false;
  snapshot.review = structuredClone(replacement);
  return true;
}

function syncHistory(): void {
  snapshot.history = {
    canUndo: undoStack.length > 0,
    canRedo: redoStack.length > 0,
    undoLabel: undoStack.at(-1)?.label,
    redoLabel: redoStack.at(-1)?.label,
  };
}

function workspaceFingerprint(): string {
  return JSON.stringify({
    root: snapshot.root,
    catalog: snapshot.catalog,
    reviewRevision: snapshot.review?.revision,
    documents: snapshot.documents.map((document) => [document.path, document.revision]),
  });
}

function normalizeMockDocumentPath(path: string): string | undefined {
  const normalized = path.replaceAll("\\", "/").replace(/^\/+/, "");
  if (normalized === "" || normalized.split("/").includes("..")) return undefined;
  return normalized;
}

function syncMockManifest(): void {
  const catalog = snapshot.catalog;
  const manifest = snapshot.documents.find((document) => document.isManifest);
  if (catalog === undefined || manifest === undefined) return;
  const root = JSON.parse(manifest.content) as Record<string, unknown>;
  root.baseLocale = catalog.defaultLocale;
  root.locales = catalog.locales.map((locale) => locale.fallback !== undefined && locale.fallback !== catalog.defaultLocale
    ? { tag: locale.tag, fallback: locale.fallback }
    : locale.tag);
  manifest.content = JSON.stringify(root, null, 2) + "\n";
  manifest.revision = crypto.randomUUID();
  const summary = snapshot.catalogs.find((candidate) => candidate.id === catalog.id);
  if (summary !== undefined) {
    summary.localeCount = catalog.locales.length;
    summary.documentCount = snapshot.documents.length;
  }
}

function applyMockMutation(request: { kind: string; locale?: string; fallback?: string; replacementFallback?: string; copyFromLocale?: string; sourceKey?: string; targetKey?: string; initialValue?: string; layer?: string }): void {
  if (request.kind === "add-locale" && request.locale !== undefined && snapshot.catalog !== undefined) {
    const sourceLocale = request.copyFromLocale ?? snapshot.catalog.defaultLocale;
    const source = snapshot.documents.filter((document) => document.locale === sourceLocale && document.path.endsWith(".mf2"));
    const added = source.map((document) => mf2Document(
      `${request.locale}/${document.path.slice(document.path.lastIndexOf("/") + 1)}`,
      request.locale!,
      document.content,
    ));
    snapshot.documents = [...snapshot.documents, ...added];
    snapshot.catalog.locales = [...snapshot.catalog.locales, { tag: request.locale, fallback: request.fallback }];
    return;
  }
  if (request.kind === "remove-locale" && request.locale !== undefined && snapshot.catalog !== undefined) {
    snapshot.documents = snapshot.documents.filter((document) => document.locale !== request.locale);
    snapshot.catalog.locales = snapshot.catalog.locales
      .filter((locale) => locale.tag !== request.locale)
      .map((locale) => locale.fallback === request.locale ? { ...locale, fallback: request.replacementFallback } : locale);
    return;
  }
  if (request.kind === "set-fallback" && request.locale !== undefined && snapshot.catalog !== undefined) {
    snapshot.catalog.locales = snapshot.catalog.locales.map((locale) =>
      locale.tag === request.locale ? { ...locale, fallback: request.fallback } : locale);
    return;
  }
  if (request.kind === "create-key" && request.targetKey !== undefined) {
    const locales = snapshot.catalog?.locales ?? [];
    snapshot.documents = [
      ...snapshot.documents,
      ...locales.map((locale) => mf2Document(`${locale.tag}/${request.targetKey}.mf2`, locale.tag, request.initialValue ?? "")),
    ];
    return;
  }
  if (request.sourceKey === undefined) return;
  const suffix = `/${request.sourceKey}.mf2`;
  const matching = snapshot.documents.filter((document) => document.path.endsWith(suffix));
  if (request.kind === "delete-key") {
    snapshot.documents = snapshot.documents.filter((document) => !matching.includes(document));
    return;
  }
  if (request.targetKey === undefined) return;
  if (request.kind === "duplicate-key") {
    snapshot.documents = [...snapshot.documents, ...matching.map((document) => mf2Document(
      `${document.locale}/${request.targetKey}.mf2`,
      document.locale!,
      document.content,
    ))];
    return;
  }
  for (const document of matching) {
    document.path = `${document.locale}/${request.targetKey}.mf2`;
    document.revision = crypto.randomUUID();
  }
}

async function load(): Promise<WorkspaceSnapshot> {
  return structuredClone({ ...snapshot, libraries: [mockLibrarySummary()] });
}

// A library catalog of an installed package (T5d), with the application's overrides as layer 1.
const mockLibraryMessages = [
  { key: "empty", path: "empty", inputs: [] as string[], content: "inline", structured: false, baseText: "No rows", texts: { en: "No rows", de: "Keine Zeilen" } as Record<string, string> },
  { key: "header_sort", path: "header.sort", inputs: ["$column: string"], content: "inline", structured: false, baseText: "Sort by {$column}", texts: { en: "Sort by {$column}", de: "Sortieren nach {$column}" } as Record<string, string> },
];
let mockOverrides: { key: string; locale: string; text: string; changed?: boolean }[] = [{ key: "empty", locale: "de", text: "Nichts da", changed: true }];
let mockAddedLocales: string[] = [];

function mockLibrarySummary() {
  return { catalog: "acme.table", package: "Acme.Table", version: "1.0.0", origin: "nuget" as const, overridden: true, overrideSources: 1 };
}

function mockLibraryView(): EditorLibraryView {
  const tags = ["en", "de", ...mockAddedLocales];
  return {
    catalog: "acme.table", package: "Acme.Table", version: "1.0.0", origin: "nuget", listed: true, baseLocale: "en",
    layers: [{ name: "library", priority: 0 }, { name: "override", priority: 1 }],
    locales: tags.map(tag => {
      const library = tag === "en" || tag === "de";
      const overridden = mockOverrides.filter(item => item.locale === tag).length;
      const libraryTranslated = library ? mockLibraryMessages.length : 0;
      return { tag, fallback: tag === "en" ? undefined : tag.startsWith("de-") ? "de" : "en", origin: library ? "library" as const : "application" as const,
        messages: mockLibraryMessages.length, libraryTranslated, overridden, covered: library ? libraryTranslated : overridden, pending: !library && overridden === 0,
        revision: overridden > 0 || mockAddedLocales.includes(tag) ? `mock-source-${tag}-${mockOverrides.filter(item => item.locale === tag).map(item => item.text).join("|")}` : undefined };
    }),
    messages: mockLibraryMessages.map(message => ({ ...message, texts: { ...message.texts },
      overrides: mockOverrides.filter(item => item.key === message.key).map(item => ({ locale: item.locale, text: item.text,
        path: `overrides/acme.table/${item.locale}.ramf2`, revision: `mock-${item.locale}-${item.text}`, changed: item.changed, known: true })) })),
    diagnostics: mockOverrides.filter(item => item.changed).map(item => ({ id: "RAXTR0090", severity: "warning", message: `The library text of '${item.key}' changed since this override was written.`,
      path: `overrides/acme.table/${item.locale}.ramf2`, line: 1, column: 1, endLine: 1, endColumn: 1, key: item.key, locale: item.locale })),
  };
}

function mockLibrary(operation: string, value: Record<string, unknown>): EditorLibraryResult {
  const request = value as unknown as EditorLibraryOverrideRequest;
  if ((value.catalog as string) !== "acme.table") return { ok: false, message: { code: "ui_backend_library_missing", args: [{ name: "catalog", value: String(value.catalog) }] } };
  const canonical = (tag: string) => { try { return Intl.getCanonicalLocales(tag.trim().replace(/_/g, "-"))[0]; } catch { return undefined; } };
  const locale = typeof value.locale === "string" ? canonical(value.locale) : undefined;
  if (typeof value.locale === "string" && !locale) return { ok: false, message: { code: "ui_backend_library_invalid_locale", args: [{ name: "locale", value: value.locale }] } };
  const index = mockOverrides.findIndex(item => item.key === request.key && item.locale === locale);
  switch (operation) {
    case "OverrideLibraryMessage": {
      const message = mockLibraryMessages.find(item => item.key === request.key)!;
      if (index < 0) mockOverrides.push({ key: request.key, locale: locale!, text: request.text ?? message.texts[locale!] ?? message.texts[locale!.split("-")[0]] ?? message.baseText });
      break;
    }
    case "SaveLibraryOverride": if (index >= 0) mockOverrides[index] = { ...mockOverrides[index], text: request.text ?? "" }; break;
    case "RevertLibraryOverride": mockOverrides = mockOverrides.filter((_, position) => position !== index); break;
    case "KeepLibraryOverride": if (index >= 0) mockOverrides[index] = { ...mockOverrides[index], changed: false }; break;
    case "AddLibraryLocale": if (!mockAddedLocales.includes(locale!)) mockAddedLocales = [...mockAddedLocales, locale!]; break;
  }
  return { ok: true, library: mockLibraryView(), locale };
}

async function checkExternalChanges() {
  return { overflowed: false, paths: [], changes: [] };
}

async function pickWorkspace() {
  return { ok: true, cancelled: false, directory: "/mock/project" };
}

async function previewMutation(request: MockMutationRequest) {
  const path = request.kind.includes("locale") || request.kind === "set-fallback"
    ? "rax.json"
    : `de/${request.sourceKey ?? request.targetKey ?? "message"}.mf2`;
  const requiresIrreversibleConfirmation = true;
  const confirmationToken = crypto.randomUUID();
  destructiveConfirmation = {
    token: confirmationToken,
    request: JSON.stringify({ ...request, confirmationToken: undefined }),
    fingerprint: workspaceFingerprint(),
  };
  return {
    ok: true,
    files: [{ path, kind: "replace", beforeBytes: 512, afterBytes: 548 }],
    requiresIrreversibleConfirmation,
    confirmationToken,
  };
}

async function applyMutation(request: MockMutationRequest & { confirmationToken?: string | undefined }) {
  if (destructiveConfirmation === undefined ||
    destructiveConfirmation.token !== request.confirmationToken ||
    destructiveConfirmation.request !== JSON.stringify({ ...request, confirmationToken: undefined }) ||
    destructiveConfirmation.fingerprint !== workspaceFingerprint()) {
    destructiveConfirmation = undefined;
    return { ok: false, kind: "irreversible-confirmation", message: "Preview this destructive change again and confirm the exact affected files." };
  }
  // One-use after a validated attempt, including an operation that later fails.
  destructiveConfirmation = undefined;
  const before = structuredClone(snapshot);
  applyMockMutation(request as Parameters<typeof applyMockMutation>[0]);
  syncMockManifest();
  if (snapshot.documents.some((document) => new TextEncoder().encode(document.content).byteLength > 8 * 1024 * 1024)) {
    snapshot = before;
    return { ok: false, kind: "resource-limit", message: "Mock workspace exceeds the editor size limit." };
  }
  recordHistory(undefined);
  return { ok: true, kind: "mutated", snapshot: structuredClone(snapshot) };
}

async function recoverTransaction() {
  snapshot.pendingTransaction = undefined;
  destructiveConfirmation = undefined;
  clearHistory();
  syncHistory();
  return { ok: true, kind: "recovered", snapshot: structuredClone(snapshot) };
}

async function undo() {
  const entry = undoStack.pop();
  if (entry === undefined) return { ok: false, kind: "nothing-to-undo", message: "There is no saved change to undo.", history: snapshot.history };
  if (!applyHistoryEntry(entry, true)) {
    clearHistory();
    syncHistory();
    return { ok: false, kind: "conflict", message: "The saved target changed after this operation; history was cleared.", history: snapshot.history };
  }
  destructiveConfirmation = undefined;
  redoStack.push(entry);
  syncHistory();
  return { ok: true, kind: "undone", snapshot: structuredClone(snapshot), history: snapshot.history };
}

async function redo() {
  const entry = redoStack.pop();
  if (entry === undefined) return { ok: false, kind: "nothing-to-redo", message: "There is no saved change to redo.", history: snapshot.history };
  if (!applyHistoryEntry(entry, false)) {
    clearHistory();
    syncHistory();
    return { ok: false, kind: "conflict", message: "The saved target changed after this operation; history was cleared.", history: snapshot.history };
  }
  destructiveConfirmation = undefined;
  undoStack.push(entry);
  syncHistory();
  return { ok: true, kind: "redone", snapshot: structuredClone(snapshot), history: snapshot.history };
}

async function validate(path: string, content: string) {
  if (path.endsWith(".mf2")) {
    return { success: content.trim().length > 0, diagnostics: content.trim().length > 0 ? [] : [{
      id: "MF2-EMPTY", severity: "error", message: "An MF2 message cannot be empty.", path,
      line: 1, column: 1, endLine: 1, endColumn: 1,
    }] };
  }
  try {
    JSON.parse(content);
    return { success: true, diagnostics: [] };
  } catch (error) {
    return {
      success: false,
      diagnostics: [{
        id: "JSON",
        severity: "error",
        message: error instanceof Error ? error.message : "Invalid JSON",
        path,
        line: 1,
        column: 1,
        endLine: 1,
        endColumn: 1,
      }],
    };
  }
}

// The mock has no compiler: a small locale list, and plural categories from the browser's Intl.PluralRules.
const mockLocales = ["ar", "de", "de-AT", "de-CH", "en", "en-GB", "es", "es-419", "fr", "he", "ja", "pl", "ru", "zh", "zh-Hant"];
function describeMockLocale(tag: string | undefined) {
  let canonical: string;
  try { canonical = Intl.getCanonicalLocales(tag?.trim() ?? "")[0] ?? ""; }
  catch { canonical = ""; }
  if (canonical === "") return { valid: false, direction: "ltr", cardinal: [], ordinal: [], message: { code: "ui_backend_locale_invalid", args: [{ name: "locale", value: tag ?? "" }] } };
  const categories = (type: Intl.PluralRuleType) => {
    const order = ["zero", "one", "two", "few", "many", "other"];
    const found = new Intl.PluralRules(canonical, { type }).resolvedOptions().pluralCategories as string[];
    return order.filter((category) => found.includes(category));
  };
  const script = new Intl.Locale(canonical).maximize().script;
  return {
    valid: true, canonical, dataId: canonical, cldrLocale: canonical,
    direction: script === "Arab" || script === "Hebr" ? "rtl" : "ltr",
    cardinal: categories("cardinal"), ordinal: categories("ordinal"),
  };
}

// The mock's missing-translation drafts (the host builds them with the compiler): the base document's declarations and
// .match, one empty variant per key the target locale needs (Intl plural categories for :integer/:number selectors),
// and set-pattern as the only operation.
function mockDraftProjection(locale: string, text: string): EditorMessageProjection {
  const encoder = new TextEncoder();
  const variants: EditorMessageProjection["variants"] = [];
  const selectors = /^\.match\s+(.+)$/m.exec(text)?.[1].split(/\s+/).map(selector => selector.slice(1)) ?? [];
  if (selectors.length === 0) {
    const quoted = text.lastIndexOf("{{");
    const pattern = quoted < 0 ? text : text.slice(quoted + 2, text.lastIndexOf("}}"));
    const start = quoted < 0 ? 0 : encoder.encode(text.slice(0, quoted + 2)).length;
    variants.push({ id: "0", keys: [], pattern, startByte: start, lengthBytes: encoder.encode(pattern).length });
  } else {
    let offset = 0;
    for (const line of text.split("\n")) {
      const variant = /^(.*?) \{\{(.*)\}\}$/.exec(line);
      if (variant !== null && !line.startsWith(".")) {
        const start = offset + encoder.encode(variant[1] + " {{").length;
        variants.push({ id: String(variants.length), keys: variant[1].split(" "), pattern: variant[2], startByte: start, lengthBytes: encoder.encode(variant[2]).length });
      }
      offset += encoder.encode(line + "\n").length;
    }
  }
  const cardinal = describeMockLocale(locale).cardinal ?? [];
  return {
    revision: `mock-draft-${text}`, supported: true,
    inputs: mockPreviewInputs(text).map(input => ({ name: input.name, type: input.type, declared: true })),
    selectors, selectorFunctions: selectors.map(() => "plural"), variants,
    pluralCategories: cardinal, selectorPluralCategories: selectors.map(() => cardinal), cldrVersion: "48.2",
    empty: variants.every(variant => variant.pattern.trim() === ""),
  };
}

function createMockMessageDraft(key: string, locale: string): EditorMessageDraft {
  const base = snapshot.documents.find(document => document.path === `${snapshot.catalog?.defaultLocale}/${key}.mf2`);
  if (base === undefined || !snapshot.catalog?.locales.some(item => item.tag === locale)) {
    return { success: false, key, locale, text: "", diagnostics: [{ id: "EDITOR-DRAFT", severity: "error", message: "", path: "", line: 1, column: 1, endLine: 1, endColumn: 1,
      notice: { code: "ui_backend_preview_key_missing", args: [{ name: "key", value: key }] } }] };
  }
  const lines = base.content.trimEnd().split("\n");
  const declarations = lines.filter(line => line.startsWith(".input") || line.startsWith(".local"));
  const match = lines.find(line => line.startsWith(".match"));
  let text: string;
  if (match === undefined) text = declarations.length === 0 ? "" : [...declarations, "{{}}"].join("\n");
  else {
    const categories = (describeMockLocale(locale).cardinal ?? []).filter(category => category !== "other");
    text = [...declarations, match, ...categories.map(category => `${category} {{}}`), "* {{}}"].join("\n");
  }
  return { success: true, key, locale, text, projection: mockDraftProjection(locale, text), diagnostics: [] };
}

function applyMockMessageDraftOperation(key: string, locale: string, text: string, expectedRevision: string, operation: EditorMessageOperation): EditorMessageDraft {
  const projection = mockDraftProjection(locale, text);
  const variant = projection.variants.find(item => item.id === operation.variantId);
  const refuse = (message: string): EditorMessageDraft => ({ success: false, key, locale, text, projection,
    diagnostics: [{ id: "EDITOR-AUTHORING", severity: "error", message, path: `${locale}/${key}.mf2`, line: 1, column: 1, endLine: 1, endColumn: 1, key, locale }] });
  if (expectedRevision !== projection.revision) return refuse("The message changed after this edit was prepared. Refresh the composer and try again.");
  if (operation.kind !== "set-pattern" || variant === undefined || operation.pattern === undefined)
    return refuse("Only pattern edits of draft messages are available in mock mode.");
  const bytes = new TextEncoder().encode(text);
  const changed = new TextDecoder().decode(bytes.slice(0, variant.startByte)) + operation.pattern + new TextDecoder().decode(bytes.slice(variant.startByte + variant.lengthBytes));
  return { success: true, key, locale, text: changed, projection: mockDraftProjection(locale, changed), diagnostics: [] };
}

async function previewMessage(path: string, content: string, locale: string, key: string, samplesJson?: string, requestedLocale?: string, timeZone?: string) {
  try {
    const inputs = mockPreviewInputs(content);
    const astJson = JSON.stringify({ astVersion: 5, profile: "ramf2-execution-v2", inputs });
    const formatting = {
      requestedLocale: requestedLocale ?? locale,
      resolution: requestedLocale === undefined || requestedLocale === locale ? "exact" : requestedLocale.startsWith(`${locale}-`) ? "parent" : "related",
      formattingLocale: requestedLocale?.split("-")[0] === locale.split("-")[0] ? requestedLocale : locale,
      direction: describeMockLocale(locale).direction,
      ...(timeZone === undefined ? {} : { timeZone }),
    };
    const renderedJson = samplesJson === undefined
      ? undefined
      : JSON.stringify({ key, locale, runs: [{ text: mockPreviewText(content, parseMockSamples(samplesJson)) }], ...formatting });
    return { success: true, locale, astJson, renderedJson, diagnostics: [] };
  } catch (error) {
    return {
      success: false,
      diagnostics: [{
        id: "PREVIEW", severity: "error",
        message: error instanceof Error ? error.message : String(error),
        path, line: 1, column: 1, endLine: 1, endColumn: 1,
      }],
    };
  }
}

function mockPreviewInputs(content: string): Array<{ name: string; type: string }> {
  const types = new Map<string, string>();
  const typeNames: Record<string, string> = {
    string: "string", boolean: "bool", integer: "int64", number: "decimal",
    date: "date", time: "time", datetime: "instant", uuid: "uuid",
  };
  for (const match of content.matchAll(/\.input\s+\{\$([\p{L}_][\p{L}\p{N}_-]*)(?:\s+:([\p{L}_][\p{L}\p{N}_-]*))?[^}]*\}/gu)) {
    types.set(match[1], typeNames[match[2] ?? "string"] ?? "string");
  }
  for (const match of content.matchAll(/\{\$([\p{L}_][\p{L}\p{N}_-]*)/gu)) {
    if (!types.has(match[1])) types.set(match[1], "string");
  }
  return [...types].map(([name, type]) => ({ name, type }));
}

function parseMockSamples(samplesJson: string): Record<string, string> {
  const value: unknown = JSON.parse(samplesJson);
  if (value === null || typeof value !== "object" || Array.isArray(value) ||
      Object.values(value).some((sample) => typeof sample !== "string")) {
    throw new TypeError("Preview samples must be a JSON object of strings.");
  }
  return value as Record<string, string>;
}

function mockPreviewText(content: string, samples: Record<string, string>): string {
  const fallback = /^\s*\*\s+\{\{([\s\S]*?)\}\}\s*$/mu.exec(content)?.[1];
  const exactOne = /^\s*one\s+\{\{([\s\S]*?)\}\}\s*$/mu.exec(content)?.[1];
  const count = Object.hasOwn(samples, "count") ? samples.count : undefined;
  const selected = count === "1" && exactOne !== undefined ? exactOne : fallback;
  const pattern = selected ?? content.split("\n").filter((line) => !line.trimStart().startsWith(".")).join("\n");
  return pattern.replace(/\{\$([\p{L}_][\p{L}\p{N}_-]*)(?:\s+:[^}]*)?\}/gu, (_, name: string) =>
    Object.hasOwn(samples, name) ? samples[name] : `{${name}}`);
}

async function saveReview(request: EditorReviewSaveRequest) {
  if (request.expectedRevision !== snapshot.review?.revision) {
    return {
      ok: false,
      message: "The editor-state sidecar changed on disk. Reload before saving review data.",
      history: snapshot.history,
    };
  }
  const before = structuredClone(snapshot.review);
  snapshot.review = {
    path: snapshot.review?.path ?? ".rax-translations/customer-product.editor-state.json",
    revision: crypto.randomUUID(),
    entries: structuredClone(request.entries),
    terminology: structuredClone(request.terminology),
    // The recorded texts of entries that are still stale stay available, as the editor's backend keeps them.
    recordedSources: before?.recordedSources === undefined ? undefined : structuredClone(before.recordedSources),
  };
  recordReviewHistory(before, snapshot.review);
  destructiveConfirmation = undefined;
  return { ok: true, review: structuredClone(snapshot.review), history: snapshot.history };
}

async function about() {
  return {
    product: "Runic Artifex Translations Editor",
    version: "1.0.0+mock",
    updateChannel: "preview",
    commit: "mock",
    runtime: ".NET 10 (mock bridge)",
    runtimeIdentifier: "browser-mock",
    operatingSystem: navigator.platform || "Browser",
    architecture: "unknown",
  };
}

async function createDiagnosticBundle() {
  return { ok: true, path: "/mock/state/RunicArtifex/RunicArtifex.Translations.Editor/Diagnostics/rax-translations-editor-diagnostics-mock.zip" };
}

async function revealDiagnosticBundle() {
  return { ok: true };
}

async function deleteDiagnosticBundle() {
  return { ok: true };
}

async function exportXliff(directory: string | undefined) {
  const catalog = snapshot.catalog;
  if (catalog === undefined) return { ok: false, message: "Choose a catalog before exporting XLIFF.", documents: [], losses: [], lossless: false };
  const outputDirectory = directory?.trim() || "interchange/xliff";
  return {
    ok: true,
    catalogId: catalog.id,
    documents: catalog.locales
      .filter((locale) => locale.tag !== catalog.defaultLocale)
      .map((locale) => ({ path: `${outputDirectory}/${catalog.id}.${locale.tag}.xliff`, locale: locale.tag, byteCount: 512 })),
    losses: [],
    lossless: true,
  };
}

async function previewXliffImport(path: string) {
  if (path.trim() === "") {
    return { ok: false, message: "Choose an XLIFF file to import.", requiresIrreversibleConfirmation: false, changes: [], addedCount: 0, changedCount: 0, removedCount: 0, unchangedCount: 0, reviewUpdateCount: 0, changesOverflowed: false, refusals: [{ code: "EDITOR-IO", message: "The import path is empty." }] };
  }
  if (path.includes("structured")) {
    return { ok: false, message: "This mock file contains a structured message that XLIFF 2.1 cannot safely import.", requiresIrreversibleConfirmation: false, changes: [], addedCount: 0, changedCount: 0, removedCount: 0, unchangedCount: 0, reviewUpdateCount: 0, changesOverflowed: false, refusals: [{ code: "XLIFF21-STRUCTURED-IMPORT", message: "Structured messages require a lossless interchange format and were not imported." }] };
  }
  const token = crypto.randomUUID();
  preparedXliffImport = { token, fingerprint: workspaceFingerprint() };
  return {
    ok: true, catalogId: snapshot.catalog?.id, sourceLocale: "de", targetLocale: "en", layer: "base",
    requiresIrreversibleConfirmation: true, confirmationToken: token,
    changes: [
      { key: "dashboard_welcome", kind: "changed", before: "Welcome back, {$name}", after: "Welcome again, {$name}" },
      { key: "common_save", kind: "state-change", stateBefore: "draft", stateAfter: "needs-review" },
    ],
    addedCount: 0, changedCount: 1, removedCount: 0, unchangedCount: 3, reviewUpdateCount: 1,
    changesOverflowed: false, refusals: [],
  };
}

async function applyXliffImport(confirmationToken: string) {
  if (preparedXliffImport?.token !== confirmationToken || preparedXliffImport.fingerprint !== workspaceFingerprint()) {
    preparedXliffImport = undefined;
    return { ok: false, kind: "irreversible-confirmation", message: "Preview this import again to obtain a valid confirmation token.", history: snapshot.history };
  }
  preparedXliffImport = undefined;
  const document = snapshot.documents.find((candidate) => candidate.path === "en/dashboard_welcome.mf2");
  if (document !== undefined) {
    const before = structuredClone(document);
    document.content = ".input {$name :string}\nWelcome again, {$name}\n";
    document.revision = crypto.randomUUID();
    recordDocumentHistory(before, document);
  }
  return { ok: true, kind: "imported", snapshot: structuredClone(snapshot), history: snapshot.history };
}

async function exportReviewJson(path: string | undefined) {
  return {
    ok: true,
    path: path?.trim() || "interchange/review.json",
    entryCount: snapshot.review?.entries.length ?? 0,
  };
}

async function previewReviewJsonImport(path: string) {
  if (path.trim() === "") {
    return { ok: false, message: "Choose a review JSON file to import.", requiresIrreversibleConfirmation: false, changes: [], addedCount: 0, changedCount: 0, removedCount: 0, changesOverflowed: false, refusals: [{ code: "EDITOR-IO", message: "The import path is empty." }] };
  }
  const token = crypto.randomUUID();
  preparedReviewImport = { token, fingerprint: workspaceFingerprint() };
  return {
    ok: true, catalogId: snapshot.catalog?.id, requiresIrreversibleConfirmation: true, confirmationToken: token,
    changes: [{ key: "Dashboard.Welcome", locale: "en", kind: "changed", stateBefore: "needs-review", stateAfter: "approved" }],
    addedCount: 0, changedCount: 1, removedCount: 0, changesOverflowed: false, refusals: [],
  };
}

async function applyReviewJsonImport(confirmationToken: string) {
  if (preparedReviewImport?.token !== confirmationToken || preparedReviewImport.fingerprint !== workspaceFingerprint()) {
    preparedReviewImport = undefined;
    return { ok: false, message: "Preview this import again to obtain a valid confirmation token.", history: snapshot.history };
  }
  preparedReviewImport = undefined;
  const before = structuredClone(snapshot.review);
  const entries = structuredClone(snapshot.review?.entries ?? []).map((entry) =>
    entry.key === "Dashboard.Welcome" && entry.locale === "en" ? { ...entry, state: "approved" as const } : entry);
  snapshot.review = {
    path: snapshot.review?.path ?? ".rax-translations/customer-product.editor-state.json",
    revision: crypto.randomUUID(), entries, terminology: structuredClone(snapshot.review?.terminology ?? []),
  };
  recordReviewHistory(before, snapshot.review);
  return { ok: true, review: structuredClone(snapshot.review), history: snapshot.history };
}

async function save(path: string, content: string, revision: string) {
  const normalizedPath = normalizeMockDocumentPath(path);
  if (normalizedPath === undefined) return { ok: false, kind: "invalid-request", message: "Workspace paths must stay within the mock workspace." };
  const current = snapshot.documents.find((candidate) => candidate.path === normalizedPath);
  if (current === undefined) return { ok: false, kind: "not-found", message: "Document not found." };
  if (current.revision !== revision) return { ok: false, kind: "conflict", message: "Mock document changed." };
  if (new TextEncoder().encode(content).byteLength > 8 * 1024 * 1024) {
    return { ok: false, kind: "resource-limit", message: "Mock document exceeds the editor size limit." };
  }
  const before = structuredClone(current);
  current.content = content;
  current.revision = crypto.randomUUID();
  snapshot = structuredClone(snapshot);
  recordDocumentHistory(before, current);
  destructiveConfirmation = undefined;
  return { ok: true, kind: "saved", snapshot: structuredClone(snapshot) };
}

async function previewProject(request: EditorProjectCreationRequest) {
  const locales = projectLocales(request);
  return {
    ok: request.directory.trim().length > 0,
    message: request.directory.trim().length > 0 ? undefined : "Choose a project directory.",
    directory: request.directory,
    catalogId: request.catalogId,
    locales,
    files: [
      "rax.json",
      ...(request.includeStarterMessage ? locales.map((locale) => `${locale.tag}/application_title.mf2`) : []),
    ].sort(),
  };
}

async function createProject(request: EditorProjectCreationRequest) {
  const locales = projectLocales(request);
  const manifestValue = {
    $schema: "https://runic-artifex.eu/schemas/translations/project-v1.schema.json",
    schemaVersion: 1,
    catalog: request.catalogId,
    code: { namespace: request.codeNamespace, className: request.className },
    baseLocale: request.defaultLocale,
    locales: locales.map((locale) => "fallback" in locale && locale.fallback && locale.fallback !== request.defaultLocale
      ? { tag: locale.tag, fallback: locale.fallback }
      : locale.tag),
  };
  const nextManifest = document("rax.json", undefined, undefined, manifestValue);
  nextManifest.isManifest = true;
  snapshot = {
    root: request.directory,
    catalog: {
      id: request.catalogId,
      schemaVersion: 1,
      defaultLocale: request.defaultLocale,
      locales,
      layers: [{ name: "base", priority: 0 }],
    },
    catalogs: [{
      id: request.catalogId,
      manifestPaths: ["rax.json"],
      documentCount: request.includeStarterMessage ? locales.length : 0,
      localeCount: locales.length,
      messageCount: request.includeStarterMessage ? 1 : 0,
      errorCount: 0,
      warningCount: 0,
      success: true,
    }],
    documents: [
      nextManifest,
      ...(request.includeStarterMessage ? locales.map((locale) => ({
        path: `${locale.tag}/application_title.mf2`,
        locale: locale.tag,
        layer: "base",
        isManifest: false,
        isMalformed: false,
        revision: `mock-${locale.tag}-application-title`,
        content: `${request.className}\n`,
      })) : []),
    ],
    diagnostics: [],
    success: true,
  };
  clearHistory();
  destructiveConfirmation = undefined;
  syncHistory();
  return { ok: true, kind: "created", snapshot: structuredClone(snapshot) };
}

async function openWorkspace(request: { readonly directory: string; readonly catalogId?: string | undefined }) {
  if (request.catalogId === undefined && request.directory.includes("multi")) {
    const choice = structuredClone(snapshot);
    choice.root = request.directory;
    choice.catalog = undefined;
    choice.catalogs = [
      { id: "storefront", manifestPaths: ["storefront/rax.json"], documentCount: 36, localeCount: 2, messageCount: 18, errorCount: 0, warningCount: 0, success: true },
      { id: "backoffice", manifestPaths: ["admin/rax.json"], documentCount: 9, localeCount: 1, messageCount: 9, errorCount: 1, warningCount: 0, success: false },
    ];
    snapshot = choice;
    clearHistory();
    destructiveConfirmation = undefined;
    syncHistory();
    return { ok: true, kind: "opened", snapshot: choice };
  }
  const opened = structuredClone(snapshot);
  opened.root = request.directory;
  if (request.catalogId !== undefined) {
    const catalogId = request.catalogId;
    opened.catalog = {
      ...(opened.catalog ?? {
        schemaVersion: 1,
        defaultLocale: "en",
        locales: [{ tag: "en" }],
        layers: [{ name: "base", priority: 0 }],
      }),
      id: catalogId,
    };
  }
  snapshot = opened;
  clearHistory();
  destructiveConfirmation = undefined;
  syncHistory();
  return { ok: true, kind: "opened", snapshot: opened };
}

type MockMutationRequest = {
  kind: string;
  locale?: string | undefined;
  fallback?: string | undefined;
  replacementFallback?: string | undefined;
  layer?: string | undefined;
  copyFromLocale?: string | undefined;
  sourceKey?: string | undefined;
  targetKey?: string | undefined;
  initialValue?: string | undefined;
  confirmationToken?: string | undefined;
};

export async function mockExecute(operation: string, argument: unknown): Promise<unknown> {
  const value = argument as Record<string, unknown>;
  switch (operation) {
    case "LoadWorkspace": return load();
    case "CheckExternalChanges": return checkExternalChanges();
    case "PickWorkspace": return pickWorkspace();
    case "PreviewMutation": return previewMutation(argument as MockMutationRequest);
    case "ApplyMutation": return applyMutation(argument as MockMutationRequest);
    case "RecoverTransaction": return recoverTransaction();
    case "Undo": return undo();
    case "Redo": return redo();
    case "ValidateDocument": return validate(value.path as string, value.content as string);
    case "ApplyAuthoringOperation":
    case "ApplyDiagnosticFix":
      return { success: false, content: value.content as string, entries: [], diagnostics: [{
        id: operation === "ApplyAuthoringOperation" ? "EDITOR-AUTHORING" : "EDITOR-FIX",
        severity: "error", message: "Compiler-backed source operations require a hosted Editor session. Use the source editor in mock mode.",
        path: value.path as string, line: 1, column: 1, endLine: 1, endColumn: 1,
      }] };
    case "TransformDocument": {
      const content = value.value === undefined ? value.content as string
        : (value.value as string).endsWith("\n") ? value.value as string : `${value.value}\n`;
      const validation = await validate(value.path as string, content);
      const path = value.path as string;
      const key = path.slice(path.lastIndexOf("/") + 1, -4);
      return { ...validation, content, entries: path.endsWith(".mf2")
        ? [{ key, path: [key], content, valueStartByte: 0, valueLengthBytes: new TextEncoder().encode(content).length }] : [] };
    }
    case "CreateMessageDraft": return createMockMessageDraft(value.key as string, value.locale as string);
    case "ApplyMessageDraftOperation": return applyMockMessageDraftOperation(value.key as string, value.locale as string, value.text as string,
      value.expectedRevision as string, value.operation as EditorMessageOperation);
    case "PreviewMessage": return previewMessage(value.path as string, value.content as string, value.locale as string, value.key as string, value.samplesJson as string | undefined, value.requestedLocale as string | undefined, value.timeZone as string | undefined);
    case "ListLocales": return { cldrVersion: "48.2", locales: mockLocales };
    // The mock has no importer: it reports a two-message dry run and applies nothing.
    case "PreviewCatalogImport": return {
      ok: true, confirmationToken: "mock-catalog-import", from: value.from, source: value.source,
      locales: [{ locale: "en", added: 2, changed: 0, unchanged: 0, kept: 0 }],
      entries: [{ locale: "en", key: "greeting", outcome: "added" }, { locale: "en", key: "farewell", outcome: "added" }],
      entriesOverflowed: false, files: ["en.ramf2"], skipped: 0, refused: 0, diagnostics: [],
    };
    case "ApplyCatalogImport": return { ok: false, kind: "catalog-import", message: { code: "ui_backend_import_messages_invalid", args: [] } };
    case "DescribeLocale": return describeMockLocale(value.tag as string | undefined);
    case "SaveDocument": return save(value.path as string, value.content as string, value.revision as string);
    case "SaveReview": return saveReview(argument as EditorReviewSaveRequest);
    case "About": return about();
    case "CreateDiagnosticBundle": return createDiagnosticBundle();
    case "RevealDiagnosticBundle": return revealDiagnosticBundle();
    case "DeleteDiagnosticBundle": return deleteDiagnosticBundle();
    case "LoadLocalState": return localStateSnapshot(false);
    case "SaveLocalState": {
      localState = new Map((argument as { key: string; value: string }[]).map(entry => [entry.key, entry.value]));
      return localStateSnapshot(false);
    }
    case "ClearLocalState": {
      const removedEntries = localState.size;
      localState.clear();
      return { removedEntries, recovered: false };
    }
    case "SpellingStatus": return mockSpellingStatus((argument as { locales: string[] }).locales);
    case "CheckSpelling": return mockCheckSpelling(argument as { locale: string; texts: { id: string; text: string }[] });
    case "SuggestSpelling": {
      const { locale, word } = argument as { locale: string; word: string };
      return { locale, word, suggestions: mockMisspelled.get(word.toLowerCase()) ?? [] };
    }
    case "DownloadSpellingDictionary": {
      const locale = (argument as { locale: string }).locale;
      if (mockSpellingLanguage(locale).state === "downloadable") mockDownloads.set(locale, Date.now());
      return mockSpellingLanguage(locale);
    }
    case "AddSpellingWord": {
      const word = (argument as { word: string }).word;
      const added = !mockUserWords.has(word);
      mockUserWords.add(word);
      return { word, added };
    }
    case "PreviewProject": return previewProject(argument as EditorProjectCreationRequest);
    case "CreateProject": return createProject(argument as EditorProjectCreationRequest);
    case "OpenWorkspace": return openWorkspace(argument as { directory: string; catalogId?: string });
    case "ExportXliff": return exportXliff(value.directory as string | undefined);
    case "PreviewXliffImport": return previewXliffImport(value.path as string);
    case "ApplyXliffImport": return applyXliffImport(value.confirmationToken as string);
    case "ExportReviewJson": return exportReviewJson(value.path as string | undefined);
    case "PreviewReviewJsonImport": return previewReviewJsonImport(value.path as string);
    case "ApplyReviewJsonImport": return applyReviewJsonImport(value.confirmationToken as string);
    case "LoadLibrary":
    case "OverrideLibraryMessage":
    case "SaveLibraryOverride":
    case "RevertLibraryOverride":
    case "KeepLibraryOverride":
    case "AddLibraryLocale":
      return mockLibrary(operation, value);
    default: throw new Error(`Unknown mock editor operation: ${operation}`);
  }
}

function localStateSnapshot(recovered: boolean): { entries: { key: string; value: string }[]; recovered: boolean } {
  return { entries: [...localState].map(([key, value]) => ({ key, value })), recovered };
}

function projectLocales(request: EditorProjectCreationRequest) {
  return [
    { tag: request.defaultLocale },
    ...request.additionalLocales.map((locale) => ({
      tag: locale.tag,
      fallback: locale.fallback ?? request.defaultLocale,
    })),
  ];
}

function document(
  path: string,
  locale: string | undefined,
  layer: string | undefined,
  value: Record<string, unknown>,
): EditorDocument {
  return {
    path,
    locale,
    layer,
    isManifest: false,
    isMalformed: false,
    revision: `mock-${path}`,
    content: `${JSON.stringify(value, null, 2)}\n`,
  };
}

function mf2Document(path: string, locale: string, content: string): EditorDocument {
  return {
    path,
    locale,
    layer: "base",
    isManifest: false,
    isMalformed: false,
    revision: `mock-${path}`,
    content: content.endsWith("\n") ? content : `${content}\n`,
  };
}
