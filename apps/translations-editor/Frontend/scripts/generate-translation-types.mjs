import { raxTranslations } from "@runic-artifex/vite-plugin-rax-translations";

const manifest = process.env.RAX_TRANSLATIONS_MANIFEST;
if (manifest === undefined || manifest.length === 0) {
  throw new Error("RAX_TRANSLATIONS_MANIFEST must point to the generated editor web-module manifest.");
}

const plugin = raxTranslations({
  manifest,
  typeDeclarations: "src/generated/rax-translations.d.ts",
});
if (typeof plugin.buildStart !== "function") {
  throw new Error("The Runic Translations plugin does not expose its build preparation hook.");
}
await plugin.buildStart.call({ addWatchFile() {} });
