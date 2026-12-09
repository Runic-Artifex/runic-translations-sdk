import type { UiText } from "./ui-text";
import type { EditorDocument, EditorMessageEntry, EditorStatusProject, WorkspaceSnapshot } from "./contracts";

export type ResourceValue = string | Record<string, unknown>;

export interface ResourceEntry {
  key: string;
  /** The logical path (`["common", "cancel"]`); `[key]` for a message the compiler has not described. */
  path: string[];
  value: ResourceValue;
  description?: string;
  tags: string[];
  placeholders?: Record<string, unknown>;
  structured: boolean;
  authoring?: EditorMessageEntry["authoring"];
  context?: EditorMessageEntry["context"];
  semantic?: EditorMessageEntry["semantic"];
  /** The effective `@maxLength` of the message in this locale. */
  maxLength?: number;
}

export interface TranslationCell {
  document?: EditorDocument;
  entry?: ResourceEntry;
  inheritedFrom?: string;
}

/**
 * What makes a message more than one line of text, as the message list names it (#225 P13): plural forms, other
 * variants chosen by a selector, or formatting (declared inputs or markup) without variants.
 */
export type MessageStructure = "plural" | "variants" | "formatted";

export interface TranslationRow {
  /** The flattened code identifier (`common_cancel`): the key of review entries and editor requests. */
  key: string;
  /** The logical path (`["common", "cancel"]`, shown as `common.cancel`). */
  path: string[];
  description?: string;
  tags: string[];
  cells: Record<string, TranslationCell>;
  structured: boolean;
  /** Set exactly when `structured` is. */
  structure?: MessageStructure;
}

const newMf2DocumentRevision = "new-mf2-document";

export function buildRows(
  snapshot: WorkspaceSnapshot | undefined,
  drafts: Record<string, string>,
  parsedDrafts: Record<string, { content: string; entries: EditorMessageEntry[] }> = {},
): TranslationRow[] {
  if (snapshot?.catalog === undefined) return [];
  const documents = snapshot.documents.filter((document) => !document.isManifest);
  const byLocale = new Map<string, EditorDocument[]>();
  for (const document of documents) {
    if (document.locale === undefined) continue;
    const group = byLocale.get(document.locale) ?? [];
    group.push(document);
    byLocale.set(document.locale, group);
  }
  for (const group of byLocale.values()) {
    group.sort((left, right) => layerPriority(snapshot, right.layer) - layerPriority(snapshot, left.layer));
  }

  const entriesByLocale = new Map<string, Map<string, ResourceEntry>>();
  const documentsByLocale = new Map<string, Map<string, EditorDocument>>();
  const keys = new Set<string>();
  for (const locale of snapshot.catalog.locales) {
    const entries = new Map<string, ResourceEntry>();
    const entryDocuments = new Map<string, EditorDocument>();
    for (const document of [...(byLocale.get(locale.tag) ?? [])].reverse()) {
      const content = drafts[document.path] ?? document.content;
      const parsed = parsedDrafts[document.path];
      const compilerEntriesCurrent = parsed?.content === content || content === document.content;
      const messageEntries = parsed?.content === content ? parsed.entries : document.entries;
      const safeEntries = compilerEntriesCurrent ? messageEntries : messageEntries?.map(entry => ({
        key: entry.key, path: entry.path, content: entry.content, valueStartByte: entry.valueStartByte, valueLengthBytes: entry.valueLengthBytes,
      }));
      for (const entry of flattenDocument(content, document.path, safeEntries)) {
        entries.set(entry.key, entry);
        entryDocuments.set(entry.key, document);
      }
    }
    entriesByLocale.set(locale.tag, entries);
    documentsByLocale.set(locale.tag, entryDocuments);
    for (const key of entries.keys()) keys.add(key);
  }

  const sourceEntries = entriesByLocale.get(snapshot.catalog.defaultLocale) ?? new Map();
  const mf2Manifest = snapshot.documents.find((document) => document.isManifest && document.path.endsWith("rax.json"));
  return [...keys].sort().map((key) => {
    const source = sourceEntries.get(key);
    const sourceDocument = documentsByLocale.get(snapshot.catalog!.defaultLocale)?.get(key);
    const existingDocument = sourceDocument ?? snapshot.catalog!.locales
      .map((locale) => documentsByLocale.get(locale.tag)?.get(key))
      .find((document) => document !== undefined);
    const cells: Record<string, TranslationCell> = {};
    for (const locale of snapshot.catalog!.locales) {
      const entry = entriesByLocale.get(locale.tag)?.get(key);
      cells[locale.tag] = {
        document: documentsByLocale.get(locale.tag)?.get(key) ??
          (mf2Manifest !== undefined
            ? missingMessageDocument(mf2Manifest, locale.tag, key, existingDocument, sourceDocument, byLocale.get(locale.tag) ?? [])
            : primaryDocument(byLocale.get(locale.tag) ?? [])),
        entry,
        inheritedFrom: entry === undefined ? fallbackWithValue(snapshot, entriesByLocale, locale.tag, key) : undefined,
      };
    }
    return {
      key,
      path: source?.path ?? snapshot.catalog!.locales
        .map((locale) => entriesByLocale.get(locale.tag)?.get(key)?.path)
        .find((path) => path !== undefined) ?? [key],
      description: source?.description,
      tags: source?.tags ?? [],
      cells,
      structured: [...snapshot.catalog!.locales].some((locale) => entriesByLocale.get(locale.tag)?.get(key)?.structured),
      structure: messageStructure(snapshot.catalog!.locales.map((locale) => entriesByLocale.get(locale.tag)?.get(key))),
    };
  });
}

/**
 * The messages of `locale` whose text in an unsaved draft differs from the saved document (the list view's unsaved
 * mark). Only documents with a draft are read, and a draft is kept only while it differs from the saved text (P17),
 * so a message edited back to its saved text is not unsaved. A message the draft adds or removes is unsaved.
 */
export function unsavedMessageKeys(
  snapshot: WorkspaceSnapshot | undefined,
  drafts: Record<string, string>,
  parsedDrafts: Record<string, { content: string; entries: EditorMessageEntry[] }>,
  locale: string,
): Set<string> {
  const keys = new Set<string>();
  if (snapshot === undefined) return keys;
  const fingerprint = (entry: ResourceEntry): string =>
    `${typeof entry.value === "string" ? entry.value : JSON.stringify(entry.value)}\u0000${entry.description ?? ""}`;
  for (const document of snapshot.documents) {
    const content = drafts[document.path];
    if (content === undefined || document.isManifest || document.locale !== locale) continue;
    const parsed = parsedDrafts[document.path];
    // Until the compiler has parsed the draft, its entries are the saved ones (as `buildRows` shows them).
    if (parsed?.content !== content && document.path.toLowerCase().endsWith(".ramf2")) continue;
    const saved = new Map(flattenDocument(document.content, document.path, document.entries).map((entry) => [entry.key, fingerprint(entry)]));
    const current = flattenDocument(content, document.path, parsed?.content === content ? parsed.entries : document.entries);
    for (const entry of current) {
      if (saved.get(entry.key) !== fingerprint(entry)) keys.add(entry.key);
      saved.delete(entry.key);
    }
    for (const key of saved.keys()) keys.add(key);
  }
  return keys;
}

/** The structure of a message over its locales: plural if any locale selects on a plural or ordinal category. */
export function messageStructure(entries: readonly (ResourceEntry | undefined)[]): MessageStructure | undefined {
  const structured = entries.filter((entry): entry is ResourceEntry => entry?.structured === true);
  if (structured.length === 0) return undefined;
  const selects = (entry: ResourceEntry) => entry.authoring?.supported === true
    ? entry.authoring.selectors.length > 0
    : typeof entry.value === "string" && /^\s*\.match\b/m.test(entry.value);
  if (structured.some((entry) => entry.authoring?.supported === true &&
    entry.authoring.selectorFunctions.some((name) => name === "plural" || name === "ordinal"))) return "plural";
  return structured.some(selects) ? "variants" : "formatted";
}

function missingMessageDocument(
  manifest: EditorDocument | undefined,
  locale: string,
  key: string,
  existing?: EditorDocument,
  source?: EditorDocument,
  localeDocuments: EditorDocument[] = [],
): EditorDocument | undefined {
  if (manifest === undefined) return undefined;
  const separator = manifest.path.lastIndexOf("/");
  const directory = separator < 0 ? "" : manifest.path.slice(0, separator + 1);
  const template = source ?? existing;
  const templateIsRamf2 = template?.path.toLowerCase().endsWith(".ramf2") === true;
  const ramf2 = templateIsRamf2 || localeDocuments.some(document => document.path.toLowerCase().endsWith(".ramf2"));
  const ramf2Path = templateIsRamf2 ? `${template.path.slice(0, template.path.lastIndexOf("/") + 1)}${locale}.ramf2` : `${directory}${locale}.ramf2`;
  if (ramf2) {
    const normalizedRamf2Path = ramf2Path.toLowerCase();
    const target = localeDocuments.find(document => document.path.toLowerCase() === normalizedRamf2Path);
    if (target !== undefined) return target;
  }
  const directPath = template?.path.toLowerCase().endsWith(".mf2") === true
    ? directLocalePath(template.path, locale)
    : undefined;
  return {
    path: ramf2 ? ramf2Path : directPath ?? `${directory}${locale}/${key}.mf2`,
    content: "",
    revision: newMf2DocumentRevision,
    isManifest: false,
    isMalformed: false,
    locale,
    layer: "base",
  };
}

export function updateResourceValue(
  content: string,
  _key: string,
  value: ResourceValue,
  _sourceTemplate?: ResourceEntry,
): string {
  if (typeof value !== "string") throw new TypeError("MF2 messages must be edited as MF2 source text.");
  return value.endsWith("\n") ? value : `${value}\n`;
}

export function formatJson(content: string): string {
  return `${content.replaceAll("\r\n", "\n").trimEnd()}\n`;
}

export function preview(entry: ResourceEntry | undefined, ui?: UiText): string {
  if (entry === undefined) return ui?.text("ui_resource_not_translated") ?? "";
  if (typeof entry.value === "string") return entry.value;
  const variants = Array.isArray(entry.value.variants) ? entry.value.variants.length : 0;
  return ui?.text("ui_count_resource_variants", { count: variants }) ?? String(variants);
}

export function coverage(rows: TranslationRow[], locale: string): { translated: number; total: number } {
  return {
    translated: rows.filter((row) => row.cells[locale]?.entry !== undefined).length,
    total: rows.length,
  };
}

/**
 * A locale's coverage as `rax-translations status` reports it (`status`), the same numbers as the command line, or
 * counted from the rows while the catalog has errors that stop the report.
 */
export function localeCoverage(status: EditorStatusProject | undefined, rows: TranslationRow[], locale: string):
  { translated: number; fallback: number; missing: number; total: number; percent: number; stale?: number; completeness?: string; fromStatus: boolean } {
  const reported = status?.locales.find((item) => item.locale === locale);
  if (status !== undefined && reported !== undefined) {
    return {
      translated: reported.translated, fallback: reported.fallback, missing: reported.missing, total: status.messages,
      percent: reported.coverage, stale: reported.stale, completeness: reported.completeness, fromStatus: true,
    };
  }
  const counted = coverage(rows, locale);
  return {
    translated: counted.translated, fallback: 0, missing: counted.total - counted.translated, total: counted.total,
    percent: counted.total === 0 ? 100 : Math.floor((counted.translated / counted.total) * 10000) / 100, fromStatus: false,
  };
}

function flattenDocument(content: string, path: string, entries?: EditorMessageEntry[]): ResourceEntry[] {
  if (path.toLowerCase().endsWith(".ramf2")) return (entries ?? []).map(entry => resourceEntry(entry.key, entry.content, entry));
  if (!path.toLowerCase().endsWith(".mf2")) return [];
  const compilerEntry = entries?.length === 1 ? entries[0] : undefined;
  const key = compilerEntry?.key ?? path.slice(path.lastIndexOf("/") + 1, -".mf2".length);
  return [resourceEntry(key, content, compilerEntry)];
}

function resourceEntry(key: string, value: string, entry?: EditorMessageEntry): ResourceEntry {
  return {
    key, value,
    path: entry?.path !== undefined && entry.path.length > 0 ? [...entry.path] : [key],
    description: entry?.context?.comments.join("\n") || undefined,
    tags: entry?.context?.tags ?? [],
    authoring: entry?.authoring,
    context: entry?.context,
    semantic: entry?.semantic,
    ...(entry?.maxLength === undefined ? {} : { maxLength: entry.maxLength }),
    structured: entry?.authoring?.supported === true
      ? entry.authoring.selectors.length > 0 || entry.authoring.inputs.some(input => input.declared) || (entry.semantic?.slots.length ?? 0) > 0
      : /^\s*\.(?:input|local|match)\b/m.test(value) || value.includes("{#"),
  };
}

function directLocalePath(path: string, locale: string): string | undefined {
  const filenameSeparator = path.lastIndexOf("/");
  if (filenameSeparator < 0) return undefined;
  const localeDirectory = path.slice(0, filenameSeparator);
  const localeSeparator = localeDirectory.lastIndexOf("/");
  const sourceRoot = localeSeparator < 0 ? "" : localeDirectory.slice(0, localeSeparator + 1);
  return `${sourceRoot}${locale}/${path.slice(filenameSeparator + 1)}`;
}

function primaryDocument(documents: EditorDocument[]): EditorDocument | undefined {
  return documents[0];
}

/**
 * The resource layer worth naming next to a message (#225 P8): only a layer that overrides a lower one. A catalog with
 * one layer, or a document in its lowest layer, has nothing to tell the translator, so it yields no badge.
 */
export function overrideLayer(snapshot: WorkspaceSnapshot | undefined, layer: string | undefined): string | undefined {
  const layers = snapshot?.catalog?.layers ?? [];
  if (layer === undefined || layers.length < 2 || !layers.some((candidate) => candidate.name === layer)) return undefined;
  const lowest = Math.min(...layers.map((candidate) => candidate.priority));
  return layerPriority(snapshot!, layer) > lowest ? layer : undefined;
}

function layerPriority(snapshot: WorkspaceSnapshot, layer: string | undefined): number {
  return snapshot.catalog?.layers.find((candidate) => candidate.name === layer)?.priority ?? 0;
}

function fallbackWithValue(
  snapshot: WorkspaceSnapshot,
  entries: Map<string, Map<string, ResourceEntry>>,
  locale: string,
  key: string,
): string | undefined {
  const seen = new Set<string>();
  let current = snapshot.catalog?.locales.find((candidate) => candidate.tag === locale)?.fallback;
  while (current !== undefined && !seen.has(current)) {
    if (entries.get(current)?.has(key)) return current;
    seen.add(current);
    current = snapshot.catalog?.locales.find((candidate) => candidate.tag === current)?.fallback;
  }
  return undefined;
}
