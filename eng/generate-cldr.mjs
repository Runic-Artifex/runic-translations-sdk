import { readFile, writeFile } from "node:fs/promises";
import { dirname, relative, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { brotliCompressSync, brotliDecompressSync, constants as zlibConstants, deflateRawSync, inflateRawSync } from "node:zlib";
import {
  csharpRuleBody,
  encodeRuleSet,
  javascriptRuleFunction,
  parseRuleSet,
  pluralCategories,
} from "./cldr-plural-rules.mjs";
import { chain, dataId, parseTag } from "./cldr-locales.mjs";

const root = resolve(dirname(fileURLToPath(import.meta.url)), "..");
const sourcePath = resolve(root, "specs/translations/cldr/rax-subset-48.2.json");
const registryPath = resolve(root, "tools/RunicArtifex.Translations.Compiler/TranslationCapabilityRegistry.cs");
const runtimePath = resolve(root, "packages/dotnet/RunicArtifex.Translations/Formatting/GeneratedLocaleData.cs");
const tablesPath = resolve(root, "packages/dotnet/RunicArtifex.Translations/Formatting/GeneratedLocaleTables.cs");
const resourcePath = resolve(root, "packages/dotnet/RunicArtifex.Translations/Formatting/GeneratedLocaleData.bin");
// The tables and selectors as the generator emitted them before they became data (D072.2, T4): the runtime tests
// compare the data and its interpreter with them for every locale and a sweep of operands.
const oraclePath = resolve(root, "tests/dotnet/RunicArtifex.Translations.Runtime.Tests/Generated/CldrOracle.g.cs");
// Capability matrix version 1 is frozen (its schema's backends tuple is closed, R7 T1-9): it stays generated, with the
// same members, for its consumers. Version 2 lists the implementations as an open set with a status each.
const matrixPath = resolve(root, "specs/translations/capabilities-v1.json");
const matrixV2Path = resolve(root, "specs/translations/capabilities-v2.json");
const formatsSourcePath = resolve(root, "specs/translations/cldr/rax-formats-48.2.json");
// Currency, unit and compact-notation data for the compiler only: a catalog embeds the entries it uses (D055.4).
const formatResourcePath = resolve(root, "tools/RunicArtifex.Translations.Compiler/GeneratedFormatData.bin");
// The matrix describes the SDK release built from this checkout.
const releaseTarget = (
  await readFile(resolve(root, "eng/Versions.props"), "utf8")
).match(/<RaxTranslationsVersion>([^<]+)<\/RaxTranslationsVersion>/)?.[1];
if (!releaseTarget) throw new Error("eng/Versions.props has no RaxTranslationsVersion.");
const check = process.argv.slice(2).includes("--check");

if (process.argv.length > (check ? 3 : 2))
  throw new Error("Usage: bun eng/generate-cldr.mjs [--check]");

const source = JSON.parse(await readFile(sourcePath, "utf8"));
if (!source.source || typeof source.source !== "object")
  throw new Error("CLDR subset has no source metadata.");
for (const name of ["cldrVersion", "cldrJsonTag", "archive", "archiveSha512", "license"])
  if (typeof source.source[name] !== "string" || source.source[name].length === 0)
    throw new Error(`CLDR subset source metadata '${name}' must be a non-empty string.`);

const ordinalSort = (a, b) => (a < b ? -1 : a > b ? 1 : 0);
const sortedKeys = (object, label) => {
  const keys = Object.keys(object);
  keys.forEach((key, index) => {
    if (index > 0 && keys[index - 1] >= key) throw new Error(`${label} must be unique and ordinal-sorted.`);
  });
  return keys;
};

// CLDR's right-to-left scripts (scriptMetadata rtl: YES), for the ESM runtime's localeDirection.
const rightToLeftScripts = source.rightToLeftScripts;
if (
  !Array.isArray(rightToLeftScripts) || rightToLeftScripts.length === 0 ||
  rightToLeftScripts.some((script, index) => typeof script !== "string" || !/^[A-Z][a-z]{3}$/.test(script) ||
    (index > 0 && rightToLeftScripts[index - 1] >= script))
)
  throw new Error("CLDR subset rightToLeftScripts must be sorted, unique ISO 15924 codes.");

const tagPattern = /^[a-z]{2,3}(?:-[A-Z][a-z]{3})?(?:-(?:[A-Z]{2}|\d{3}))?(?:-[a-z0-9]{4,8})*$/;
const checkTable = (name, pattern) => {
  const table = source[name];
  if (!table || typeof table !== "object") throw new Error(`CLDR subset has no ${name}.`);
  for (const key of sortedKeys(table, name))
    if (!tagPattern.test(key) || typeof table[key] !== "string" || !pattern.test(table[key]))
      throw new Error(`Invalid ${name} entry '${key}'.`);
  return table;
};
const likely = checkTable("likelySubtags", /^[a-z]{2,3}-[A-Z][a-z]{3}-(?:[A-Z]{2}|\d{3})$/);
const parents = checkTable("parentLocales", /^(?:root|[a-z]{2,3}(?:-[A-Z][a-z]{3})?(?:-(?:[A-Z]{2}|\d{3}))?)$/);
const aliases = checkTable("languageAliases", /^[a-z]{2,3}(?:-[A-Z][a-z]{3})?(?:-(?:[A-Z]{2}|\d{3}))?$/);
for (const key of Object.keys(likely)) if (likely[parseTag(key).language] === undefined)
  throw new Error(`Likely subtags for '${key}' have no language entry.`);

if (!Array.isArray(source.availableLocales) || source.availableLocales.some((id, index) => typeof id !== "string" || !tagPattern.test(id) ||
  (index > 0 && source.availableLocales[index - 1] >= id)))
  throw new Error("CLDR subset availableLocales must be sorted, unique data IDs.");

// Plural rules by CLDR data ID. Identical rule sets share one generated selector; rule 0 is
// CLDR's root rule (`other` only), which ordinals of a language without ordinal rules use.
const rules = [];
const ruleIndex = new Map();
const addRule = (ruleSet) => {
  const key = csharpRuleBody(ruleSet, "");
  if (!ruleIndex.has(key)) {
    ruleIndex.set(key, rules.length);
    rules.push({
      csharp: csharpRuleBody(ruleSet, "        "),
      javascript: javascriptRuleFunction(ruleSet),
      bytes: encodeRuleSet(ruleSet),
      source: ruleSet.filter((rule) => rule.condition !== null).map((rule) => `${rule.category}: ${rule.source}`).join("; ") || "other",
      categories: ruleSet.map((rule) => rule.category),
    });
  }
  return ruleIndex.get(key);
};
addRule(parseRuleSet({ other: "" }, "root"));
const pluralTable = (type) => {
  const table = source.plurals?.[type];
  if (!table || typeof table !== "object") throw new Error(`CLDR subset has no ${type} plural rules.`);
  return Object.fromEntries(sortedKeys(table, `plurals.${type}`).map((id) => {
    if (!tagPattern.test(id)) throw new Error(`Invalid plural locale '${id}'.`);
    return [id, addRule(parseRuleSet(table[id], `${id} ${type}`))];
  }));
};
const cardinal = pluralTable("cardinal");
const ordinal = pluralTable("ordinal");

// Per-locale data by CLDR data ID, stored where it differs from the parent's.
const units = ["second", "minute", "hour", "day", "week", "month", "year"];
const offsets = ["-2", "-1", "0", "1", "2"];
const listTypes = ["conjunction", "disjunction", "unit"];
const listStyles = ["long", "short", "narrow"];
const locales = source.locales;
if (!locales || typeof locales !== "object") throw new Error("CLDR subset has no locales.");
const numberingSystems = source.numberingSystems;
if (!numberingSystems || typeof numberingSystems !== "object") throw new Error("CLDR subset has no numberingSystems.");
for (const name of sortedKeys(numberingSystems, "numberingSystems")) {
  const digits = [...numberingSystems[name]];
  // Ten digits, all in the Basic Multilingual Plane or all outside it, so a runtime can split them by length.
  if (!/^[a-z]{3,8}$/.test(name) || digits.length !== 10 || new Set(digits.map((digit) => digit.length)).size !== 1)
    throw new Error(`Numbering system '${name}' needs ten digits of one width.`);
}
const grouping = {}, list = {}, relativeTime = {}, numbers = {}, weekdays = {}, dayPeriods = {};
for (const id of sortedKeys(locales, "locales")) {
  if (!tagPattern.test(id)) throw new Error(`Invalid locale '${id}'.`);
  const data = locales[id];
  if (data.minimumGroupingDigits !== undefined) {
    // CLDR numbers.minimumGroupingDigits: `useGrouping=auto` groups only when the
    // integer part has at least this many digits above the primary group.
    if (!Number.isInteger(data.minimumGroupingDigits) || data.minimumGroupingDigits < 1 || data.minimumGroupingDigits > 4)
      throw new Error(`Locale '${id}' needs minimumGroupingDigits 1..4.`);
    // Kept only where it differs from the value the parent chain gives (1 at the root).
    const inherited = chain(id, parents).slice(1).find((candidate) => locales[candidate]?.minimumGroupingDigits !== undefined);
    if (data.minimumGroupingDigits !== (inherited === undefined ? 1 : locales[inherited].minimumGroupingDigits))
      grouping[id] = data.minimumGroupingDigits;
  }
  // Number formats as one record: the default numbering system, then its fields and, when it is not latn, latn's
  // (for -u-nu-latn). See numberFields.
  if (data.numbers !== undefined) {
    const system = data.numbers.system;
    if (Object.keys(data.numbers).join() !== ["system", ...new Set([system, "latn"])].join())
      throw new Error(`Numbers for '${id}' must list the system, then its formats and latn's.`);
    numbers[id] = [system, ...numberFields(id, system, data.numbers[system]), ...(system === "latn" ? [] : numberFields(id, "latn", data.numbers.latn))];
  }
  // .NET only: the format-context weekday names (Sunday first) where .NET's stand-alone dddd names differ, and the
  // flexible day periods of a B time pattern as [from minute, name] pairs. An empty array overrides an ancestor's.
  if (data.weekdays !== undefined) {
    if (!Array.isArray(data.weekdays) || ![0, 7].includes(data.weekdays.length) || data.weekdays.some((name) => typeof name !== "string" || name.length === 0))
      throw new Error(`Weekdays for '${id}' must be seven names or empty.`);
    weekdays[id] = data.weekdays;
  }
  if (data.dayPeriods !== undefined) {
    if (!Array.isArray(data.dayPeriods) || data.dayPeriods.some(([from, name], index) => !Number.isInteger(from) || from < 0 || from >= 1440 ||
      (index === 0 ? from !== 0 : from <= data.dayPeriods[index - 1][0]) || typeof name !== "string" || name.length === 0))
      throw new Error(`Day periods for '${id}' must start at 0 and ascend.`);
    dayPeriods[id] = data.dayPeriods.flatMap(([from, name]) => [String(from), name]);
  }
  if (data.listPatterns !== undefined) list[id] = listRecord(id, data.listPatterns);
  if (data.relativeTime !== undefined) relativeTime[id] = relativeTimeRecord(id, data.relativeTime);
}

// CLDR list patterns as [start, middle, end, 2] for each Intl.ListFormat type and style, 36
// patterns in all. Each has {0} before {1}; some add text before, between or after (mi, ti).
function listRecord(id, listPatterns) {
  if (Object.keys(listPatterns).join() !== listTypes.join())
    throw new Error(`List patterns for '${id}' must list ${listTypes.join(", ")}.`);
  return listTypes.flatMap((type) => {
    if (Object.keys(listPatterns[type]).join() !== listStyles.join())
      throw new Error(`List patterns '${id}/${type}' must list ${listStyles.join(", ")}.`);
    return listStyles.flatMap((style) => {
      const patterns = listPatterns[type][style];
      if (!Array.isArray(patterns) || patterns.length !== 4)
        throw new Error(`List patterns '${id}/${type}/${style}' must be [start, middle, end, 2].`);
      for (const pattern of patterns) {
        const first = typeof pattern === "string" ? pattern.indexOf("{0}") : -1, second = first < 0 ? -1 : pattern.indexOf("{1}");
        if (first < 0 || second < first || /[{}]/.test(pattern.replace("{0}", "").replace("{1}", "")))
          throw new Error(`List pattern '${id}/${type}/${style}' must contain {0} and then {1}.`);
      }
      return patterns;
    });
  });
}

// Relative time as 17 slots per unit: the past patterns by plural category (zero … other), the future patterns
// likewise, then the texts of relative-type -2 … 2; absent entries are null.
function relativeTimeRecord(id, data) {
  if (Object.keys(data).join() !== units.join())
    throw new Error(`Relative time for '${id}' must list ${units.join(", ")}.`);
  return units.flatMap((unit) => {
    const field = data[unit];
    const patterns = (direction) => pluralCategories.map((category) => {
      const pattern = field[direction]?.[category];
      if (pattern !== undefined && (typeof pattern !== "string" || pattern.split("{0}").length > 2 || /[{}]/.test(pattern.replace("{0}", ""))))
        throw new Error(`Relative-time pattern '${id}/${unit}/${direction}/${category}' may contain {0} at most once.`);
      return pattern ?? null;
    });
    const past = patterns("past"), future = patterns("future");
    if (past[5] === null || future[5] === null) throw new Error(`Relative time '${id}/${unit}' needs 'other' patterns.`);
    for (const key of Object.keys(field.relative ?? {})) if (!offsets.includes(key)) throw new Error(`Unknown relative type '${id}/${unit}/${key}'.`);
    return [...past, ...future, ...offsets.map((offset) => field.relative?.[offset] ?? null)];
  });
}

// CLDR root's lists and relative times, for a locale outside a .NET application's CLDR subset
// (RaxTranslationsCldrSubset): stored as the records "root", which no locale's parent chain reaches, so they are in
// no ID table. Root's relative-type texts ("yesterday", "now") are English, so they are left out: numeric=auto then
// writes the number ("-1 d"). Its disjunction keeps CLDR's "or".
if (!source.root || typeof source.root !== "object") throw new Error("CLDR subset has no root data.");
list.root = listRecord("root", source.root.listPatterns);
relativeTime.root = relativeTimeRecord("root", source.root.relativeTime).map((value, index) => index % 17 >= 12 ? null : value);
const tableIds = (records) => Object.keys(records).filter((id) => id !== "root");

// The 12 fields of a numbering system's formats in a locale: its digits, the decimal, group and minus symbols, the
// primary and secondary group sizes of the standard decimal pattern and of the percent pattern, and the prefix and
// suffix of the positive and negative percent patterns with the percent and minus signs in place. A pattern without
// a negative subpattern puts the minus sign before the positive prefix, as ICU does.
function numberFields(id, system, formats) {
  const label = `${id}/${system}`;
  if (!Object.hasOwn(numberingSystems, system)) throw new Error(`Numbers '${label}' use an unknown numbering system.`);
  for (const name of ["decimal", "group", "minusSign", "percentSign", "decimalFormat", "percentFormat"])
    if (typeof formats?.[name] !== "string" || formats[name].length === 0 || formats[name].length > 16) throw new Error(`Numbers '${label}' need ${name}.`);
  const affix = (text) => {
    if (/[#0-9,.¤‰E@*;]/.test(text.replace(/'[^']*'/g, ""))) throw new Error(`Unsupported pattern affix in '${label}': ${text}`);
    return text.replace(/'([^']*)'|%|-/g, (match, quoted) => quoted !== undefined ? quoted : match === "%" ? formats.percentSign : formats.minusSign);
  };
  const subpattern = (pattern) => {
    const first = pattern.search(/[#0,.]/), last = Math.max(...["#", "0", ",", "."].map((item) => pattern.lastIndexOf(item)));
    const body = pattern.slice(first, last + 1);
    if (first < 0 || !/^[#,]*0+(?:\.[0#]*)?$/.test(body)) throw new Error(`Unsupported number pattern in '${label}': ${pattern}`);
    const groups = body.split(".")[0].split(",");
    const primary = groups.length > 1 ? groups.at(-1).length : 0, secondary = groups.length > 2 ? groups.at(-2).length : primary;
    return { prefix: pattern.slice(0, first), suffix: pattern.slice(last + 1), primary, secondary };
  };
  const decimal = subpattern(formats.decimalFormat);
  if (formats.decimalFormat.includes(";") || decimal.prefix !== "" || decimal.suffix !== "") throw new Error(`Unsupported decimal pattern in '${label}'.`);
  const [positiveText, negativeText] = formats.percentFormat.split(";"), positive = subpattern(positiveText);
  if (!positiveText.includes("%")) throw new Error(`The percent pattern of '${label}' has no percent sign.`);
  const negative = negativeText === undefined ? { prefix: "-" + positive.prefix, suffix: positive.suffix } : subpattern(negativeText);
  return [numberingSystems[system], formats.decimal, formats.group, formats.minusSign, String(decimal.primary), String(decimal.secondary),
    String(positive.primary), String(positive.secondary), affix(positive.prefix), affix(positive.suffix), affix(negative.prefix), affix(negative.suffix)];
}

// Currencies, units and compact notation (rax-formats-48.2.json): checked here, then compressed whole into the
// compiler's resource, which selects the entries a catalog uses (Ramf2FormatDataV1.Select).
const formatsSource = JSON.parse(await readFile(formatsSourcePath, "utf8"));
if (formatsSource.source?.cldrVersion !== source.source.cldrVersion) throw new Error("The formats pin and the CLDR subset differ in version.");
for (const [code, digits] of Object.entries(formatsSource.currencies ?? {}))
  if (!/^[A-Z]{3}$/.test(code) || !Number.isInteger(digits) || digits < 0 || digits > 4) throw new Error(`Invalid currency '${code}'.`);
sortedKeys(formatsSource.currencies, "currencies");
if (!Array.isArray(formatsSource.units) || formatsSource.units.some((unit, index) => !/^[a-z]+(?:-[a-z0-9]+)*$/.test(unit) || (index > 0 && formatsSource.units[index - 1] >= unit)))
  throw new Error("Formats units must be sorted, unique unit identifiers.");
const patternSlot = (value, label) => { if (value !== null && (typeof value !== "string" || value.length === 0 || value.length > 128)) throw new Error(`Invalid pattern ${label}.`); };
const slotArray = (value, maximum, label) => {
  if (!Array.isArray(value) || value.length === 0 || value.length > maximum || value.at(-1) === null) throw new Error(`Invalid record ${label}.`);
  value.forEach((item, index) => patternSlot(item, `${label}[${index}]`));
  if (value[0] === null) throw new Error(`Record ${label} needs its first value.`);
};
for (const id of sortedKeys(formatsSource.locales, "formats locales")) {
  if (!tagPattern.test(id)) throw new Error(`Invalid formats locale '${id}'.`);
  const data = formatsSource.locales[id];
  for (const section of Object.keys(data)) if (!["currencyFormats", "currencies", "units", "per", "compact"].includes(section)) throw new Error(`Unknown formats section ${id}/${section}.`);
  for (const [system, record] of Object.entries(data.currencyFormats ?? {})) {
    if (!Object.hasOwn(numberingSystems, system)) throw new Error(`Currency formats ${id}/${system} use an unknown numbering system.`);
    slotArray(record, 10, `${id}/currencyFormats/${system}`);
    for (const pattern of record.slice(0, 2)) if (!/¤/.test(pattern)) throw new Error(`Currency pattern ${id}/${system} has no currency sign.`);
  }
  for (const [code, record] of Object.entries(data.currencies ?? {})) {
    if (!Object.hasOwn(formatsSource.currencies, code)) throw new Error(`Currency ${id}/${code} is not pinned.`);
    slotArray(record, 11, `${id}/currencies/${code}`);
  }
  for (const [unit, record] of Object.entries(data.units ?? {})) {
    if (!formatsSource.units.includes(unit) || !Array.isArray(record) || record.length === 0 || record.length > 3 || record[0] === null) throw new Error(`Invalid unit ${id}/${unit}.`);
    record.forEach((width, index) => { if (width !== null) slotArray(width, 7, `${id}/units/${unit}/${index}`); });
  }
  for (const [width, pattern] of Object.entries(data.per ?? {})) if (!["long", "short", "narrow"].includes(width) || !/\{0\}/.test(pattern) || !/\{1\}/.test(pattern)) throw new Error(`Invalid per pattern ${id}/${width}.`);
  for (const [system, styles] of Object.entries(data.compact ?? {})) for (const [style, magnitudes] of Object.entries(styles)) {
    if (!["short", "long"].includes(style) || !Array.isArray(magnitudes) || magnitudes.length < 12) throw new Error(`Invalid compact table ${id}/${system}/${style}.`);
    magnitudes.forEach((record, index) => slotArray(record, 7, `${id}/compact/${system}/${style}/${index + 3}`));
  }
}
const formatResourceJson = JSON.stringify(formatsSource);
// Brotli (BrotliStream in the compiler) is about a third smaller than deflate for this data.
const formatResource = brotliCompressSync(Buffer.from(formatResourceJson, "utf8"), {
  params: { [zlibConstants.BROTLI_PARAM_QUALITY]: 11, [zlibConstants.BROTLI_PARAM_SIZE_HINT]: formatResourceJson.length },
});

// The compressed resource holds the number formats, lists and relative times; .NET reads it lazily.
const resourceJson = JSON.stringify({ numbers, weekdays, dayPeriods, list, relativeTime });
const resource = deflateRawSync(Buffer.from(resourceJson, "utf8"), { level: 9 });

// No-break spaces and bidi marks stay visible as escapes.
const csString = (value) =>
  JSON.stringify(value)
    .replaceAll("\u00a0", "\\u00a0").replaceAll("\u202f", "\\u202f")
    .replaceAll("\u200e", "\\u200e").replaceAll("\u200f", "\\u200f")
    .replaceAll("\u2028", "\\u2028").replaceAll("\u2029", "\\u2029");
const wrap = (items, indent) => {
  const lines = []; let line = "";
  for (const item of items) {
    if (line.length + item.length + 2 > 116 - indent.length) { lines.push(line.trimEnd()); line = ""; }
    line += item + ", ";
  }
  if (line) lines.push(line.replace(/, $/, ""));
  return lines.map((text) => indent + text).join("\n");
};
const csArray = (type, values, indent = "        ") =>
  values.length === 0 ? "[]" : `\n    [\n${wrap(values.map((value) => (type === "string" ? csString(value) : String(value))), indent)}\n    ]`;
// The string tables of GeneratedLocaleTables, each sorted by key in ordinal order. `values` is a parallel array of the
// keys' values; a byte table stores small numbers. The summaries document the generated fields.
const stringTables = [
  ["Likely", likely, "string", "CLDR likelySubtags of the languages with CLDR data, without entries that shorter keys imply."],
  ["Parent", parents, "string", "CLDR parentLocales as data IDs, without the parents the default rules give; <c>root</c> ends a chain."],
  ["Alias", aliases, "string", "Deprecated and legacy language codes and their replacements: <c>iw</c> → <c>he</c>, <c>sh</c> → <c>sr-Latn</c>."],
  ["Cardinal", cardinal, "byte", "The cardinal plural rule set of each CLDR plural locale."],
  ["Ordinal", ordinal, "byte", "The ordinal plural rule set of each CLDR ordinal locale."],
  ["Grouping", grouping, "byte", "CLDR <c>minimumGroupingDigits</c> where it differs from the parent locale's (1 at the root)."],
  ["NumberIds", Object.keys(numbers), null, "The data IDs with number formats in <c>GeneratedLocaleData.bin</c>."],
  ["WeekdayIds", Object.keys(weekdays), null, "The data IDs with format-context weekday names (or an empty override) in <c>GeneratedLocaleData.bin</c>."],
  ["DayPeriodIds", Object.keys(dayPeriods), null, "The data IDs with flexible day periods (or an empty override) in <c>GeneratedLocaleData.bin</c>."],
  ["ListIds", tableIds(list), null, "The data IDs with list patterns in <c>GeneratedLocaleData.bin</c>."],
  ["RelativeTimeIds", tableIds(relativeTime), null, "The data IDs with relative-time data in <c>GeneratedLocaleData.bin</c>."],
  ["RightToLeftScripts", rightToLeftScripts, null, "CLDR's right-to-left scripts (ISO 15924), sorted: a locale is right-to-left when its script, explicit or likely, is one of them."],
];
// Each string once, in ordinal order: the tables hold 16-bit indexes into it.
const stringPool = [...new Set(stringTables.flatMap(([, table, type]) =>
  type === null ? table : [...Object.keys(table), ...(type === "string" ? Object.values(table) : [])]))].sort(ordinalSort);
if (stringPool.length > 65535 || stringPool.some((value) => !/^[A-Za-z0-9-]+$/.test(value)))
  throw new Error("The CLDR table strings must be ASCII tags, at most 65,535 of them.");
const poolIndex = new Map(stringPool.map((value, index) => [value, index]));
const indexBytes = (values) => values.flatMap((value) => [poolIndex.get(value) & 255, poolIndex.get(value) >> 8]);
const byteSpan = (bytes, indent = "        ") => bytes.length === 0 ? "[]" : `\n    [\n${wrap(bytes.map(String), indent)}\n    ]`;
const tableFields = stringTables.map(([name, table, type, summary]) => {
  const doc = `    /// <summary>${summary}</summary>\n`;
  if (type === null) return `${doc}    internal static readonly string[] ${name} = Table(${byteSpan(indexBytes(table)).replace(/\n {4}\]$/, "\n    ]")});`;
  const keys = `    internal static readonly string[] ${name}Keys = Table(${byteSpan(indexBytes(Object.keys(table)))});`;
  const values = type === "string"
    ? `    internal static readonly string[] ${name}Values = Table(${byteSpan(indexBytes(Object.values(table)))});`
    : `    internal static readonly byte[] ${name}Values =${csArray("byte", Object.values(table))};`;
  return `${doc}${keys}\n${values}`;
}).join("\n");

const tables = `// <auto-generated by eng/generate-cldr.mjs from CLDR ${source.source.cldrVersion} />
// Linked into RunicArtifex.Translations, RunicArtifex.Translations.Compiler and RunicArtifex.Translations.Build; each assembly gets its own internal copy.
#if RAX_TRANSLATIONS_COMPILER
namespace RunicArtifex.Translations.Compiler;
#elif RAX_TRANSLATIONS_BUILD
namespace RunicArtifex.Translations.Build;
#else
namespace RunicArtifex.Translations;
#endif

/// <summary>Pinned CLDR locale tables, each sorted by key in ordinal order.</summary>
/// <remarks>
/// The tables are data, not code (D072.2, T4): every string once, in ordinal order and separated by spaces, and each
/// table as 16-bit little-endian indexes into them. Array initializers of string literals compiled to 38 KB of
/// NativeAOT code; the data is about 10 KB, and the first use of a table decodes every table in some microseconds.
/// </remarks>
internal static class GeneratedLocaleTables
{
    internal const string CldrVersion = ${csString(source.source.cldrVersion)};
    /// <summary>The number of plural rule sets; rule 0 is the root rule (<c>other</c> only).</summary>
    internal const int PluralRuleCount = ${rules.length};
    // Initialized first: the tables below index it.
    private static readonly string[] s_strings = Strings(${csString(stringPool.join(" "))}u8, ${stringPool.length});
${tableFields}

    private static string[] Strings(System.ReadOnlySpan<byte> text, int count)
    {
        string[] result = new string[count];
        for (int index = 0; index < count; index++)
        {
            int end = System.MemoryExtensions.IndexOf(text, (byte)' ');
            if (end < 0) end = text.Length;
            result[index] = System.Text.Encoding.UTF8.GetString(text[..end]);
            text = end < text.Length ? text[(end + 1)..] : default;
        }
        return result;
    }

    private static string[] Table(System.ReadOnlySpan<byte> indexes)
    {
        string[] result = new string[indexes.Length / 2];
        for (int index = 0; index < result.Length; index++) result[index] = s_strings[indexes[2 * index] | (indexes[(2 * index) + 1] << 8)];
        return result;
    }
}
`;

// The plural rule bytecode (encodeRuleSet): a 16-bit little-endian offset per rule set, then the rule sets.
const ruleBytes = [];
const ruleOffsets = [];
for (const rule of rules) { ruleOffsets.push(rules.length * 2 + ruleBytes.length); ruleBytes.push(...rule.bytes); }
if (rules.length * 2 + ruleBytes.length > 65535) throw new Error("The plural rule bytecode exceeds 64 KB.");
const ruleLines = rules.map((rule, index) => `        ${rule.bytes.join(", ")}, // ${index}: ${rule.source}`.replace(/^ {8}, /, "        "));
const runtime = `// <auto-generated by eng/generate-cldr.mjs from CLDR ${source.source.cldrVersion} />
#nullable enable
namespace RunicArtifex.Translations;

internal static partial class GeneratedLocaleData
{
    internal const string CldrVersion = ${csString(source.source.cldrVersion)};

    /// <summary>
    /// The bytecode of the pinned CLDR plural rule sets, which <see cref="ApplyPluralRule"/> interprets: a 16-bit
    /// little-endian offset per rule set, then each rule set (eng/cldr-plural-rules.mjs, encodeRuleSet).
    /// </summary>
    private static System.ReadOnlySpan<byte> PluralRules =>
    [
${wrap(ruleOffsets.flatMap((offset) => [String(offset & 255), String(offset >> 8)]), "        ")},
${ruleLines.join("\n")}
    ];
}
`;

// The test oracle: the tables and selectors as code, as eng/generate-cldr.mjs emitted them before D072.2 (T4).
const oracleArrays = stringTables.map(([name, table, type]) => type === null
  ? `    internal static readonly string[] ${name} =${csArray("string", table)};`
  : `    internal static readonly string[] ${name}Keys =${csArray("string", Object.keys(table))};\n` +
    `    internal static readonly ${type}[] ${name}Values =${csArray(type, Object.values(table))};`).join("\n");
const ruleCases = rules.map((_, index) => `        ${index} => Rule${index}(in operands),`).join("\n");
const ruleMethods = rules.map((rule, index) => `
    private static string Rule${index}(in PluralOperands o)
    {
${rule.csharp}
    }`).join("\n");
const oracle = `// <auto-generated by eng/generate-cldr.mjs from CLDR ${source.source.cldrVersion} />
#nullable enable
namespace RunicArtifex.Translations.Runtime.Tests;

/// <summary>
/// The CLDR tables and plural selectors as compiled code, generated from the same pinned data as the runtime's tables
/// and plural rule bytecode: CldrDataEquivalenceTests compares the two for every locale and a sweep of operands.
/// </summary>
internal static class CldrOracle
{
${oracleArrays}

    internal static string ApplyPluralRule(int rule, in PluralOperands operands) => rule switch
    {
${ruleCases}
        _ => throw new System.ArgumentOutOfRangeException(nameof(rule)),
    };
${ruleMethods}
}
`;

const esmPluralRuleSources = rules.map((rule) => rule.javascript);
const registry = `// <auto-generated by eng/generate-cldr.mjs from CLDR ${source.source.cldrVersion} />
namespace RunicArtifex.Translations.Compiler;

internal static partial class TranslationCapabilityRegistry
{
    internal const string CldrVersion = ${csString(source.source.cldrVersion)};
    /// <summary>CLDR's right-to-left scripts, for the ESM runtime's <c>localeDirection</c>.</summary>
    internal const string RightToLeftScriptsJson = ${csString(JSON.stringify(rightToLeftScripts))};
    /// <summary>The JavaScript selector of each plural rule set over BigInt operands <c>{ i, v, w, f, t, e }</c>.</summary>
    internal static readonly string[] EsmPluralRuleSources =${csArray("string", esmPluralRuleSources)};
    /// <summary>The categories each plural rule set can select, in CLDR order.</summary>
    internal static readonly string[][] PluralRuleCategories =${csArray("raw", rules.map((rule) => `[${rule.categories.map(csString).join(", ")}]`))};
}
`;

// The capability matrix lists every CLDR language and script locale (regional variants inherit).
const pluralLanguage = (table, id) => chain(dataId(id, likely), {}, true).some((candidate) => Object.hasOwn(table, candidate));
const dataLocale = (table, id) => chain(dataId(id, likely), parents).some((candidate) => Object.hasOwn(table, candidate));
const matrixTags = [...new Set([...Object.keys(cardinal), ...source.availableLocales])]
  .filter((id) => parseTag(id).region === null && parseTag(id).variants.length === 0)
  .sort(ordinalSort);
const cldrSource = {
  version: source.source.cldrVersion,
  jsonTag: source.source.cldrJsonTag,
  source: source.source.archive,
  sha512: source.source.archiveSha512,
  license: source.source.license,
};
const equivalence = {
  exact: "Backends produce the same canonical value for every accepted portable input.",
  semantic: "Backends preserve meaning but platform globalization can change punctuation, spacing, names, or representable decimal precision.",
};
const formatterProfile = {
  string: { default: "exact" },
  boolean: { default: "exact" },
  integer: { plain: "exact", grouped: "exact" },
  number: { plain: "exact", grouped: "exact", fixed: "exact", percent: "exact" },
  date: { iso: "exact", localized: "semantic" },
  time: { iso: "exact", localized: "semantic" },
  datetime: { iso: "semantic", localized: "semantic" },
  uuid: { d: "exact", n: "exact" },
  currency: { symbol: "exact", narrowSymbol: "exact", code: "exact", name: "exact", accounting: "exact" },
  unit: { short: "exact", long: "exact", narrow: "exact", compound: "exact" },
  compact: { short: "exact", long: "exact" },
};
const messageProfile = { cardinal: "exact", ordinal: "exact", relativeTime: "exact", list: "exact" };
const matrixLocales = matrixTags.map((tag) => {
  // A locale with CLDR data but no plural rules of its own (agq, rw) uses the root rule, `other` only.
  const plural = pluralLanguage(cardinal, tag) || dataLocale(list, tag) || dataLocale(relativeTime, tag);
  return {
    tag,
    cardinal: plural,
    ordinal: plural,
    relativeTime: plural && dataLocale(relativeTime, tag),
    list: dataLocale(list, tag),
  };
});
// Version 2's implementations (specs/translations/capabilities.md): an open set of keys, each with its status. A new
// implementation, such as rust, is a new key here and needs no new matrix version.
const implementations = {
  dotnet: {
    name: "RunicArtifex.Translations (.NET)",
    status: "stable",
    dateTimeSource: "platform globalization: .NET's ICU on Linux and macOS, ICU or NLS on Windows; time zones from TimeZoneInfo",
    conformance: "conformance/status/dotnet-translations.json",
  },
  esm: {
    name: "the generated ESM runtime (generate --emit-esm)",
    status: "stable",
    dateTimeSource: "the JavaScript engine's Intl.DateTimeFormat and its time zone data",
    conformance: "conformance/status/esm-translations.json",
  },
};
const matrix =
  JSON.stringify(
    {
      capabilityMatrixVersion: 1,
      releaseTarget,
      cldr: cldrSource,
      backends: ["dotnet", "esm"],
      equivalence,
      formatterProfile,
      messageProfile,
      locales: matrixLocales,
    },
    null,
    2,
  ) + "\n";
const matrixV2 =
  JSON.stringify(
    {
      capabilityMatrixVersion: 2,
      releaseTarget,
      cldr: cldrSource,
      implementations,
      equivalence,
      formatterProfile,
      messageProfile,
      locales: matrixLocales,
    },
    null,
    2,
  ) + "\n";

await Promise.all([
  emit(registryPath, registry),
  emit(runtimePath, runtime),
  emit(tablesPath, tables),
  emit(oraclePath, oracle),
  emitResource(resourcePath, resource, resourceJson, inflateRawSync),
  emitResource(formatResourcePath, formatResource, formatResourceJson, brotliDecompressSync),
  emit(matrixPath, matrix),
  emit(matrixV2Path, matrixV2),
]);

async function emit(file, content) {
  if (check) {
    const current = await readFile(file, "utf8").catch(() => "");
    if (current !== content) throw new Error(`${relative(root, file)} is stale; run bun eng/generate-cldr.mjs`);
    return;
  }
  await writeFile(file, content, "utf8");
}

// The check compares the decompressed content, so another zlib or brotli build cannot make it fail.
async function emitResource(file, content, json, decompress) {
  if (check) {
    const current = await readFile(file).catch(() => null);
    let text = null;
    try { text = current === null ? null : decompress(current).toString("utf8"); } catch { text = null; }
    if (text !== json)
      throw new Error(`${relative(root, file)} is stale; run bun eng/generate-cldr.mjs`);
    return;
  }
  await writeFile(file, content);
}
