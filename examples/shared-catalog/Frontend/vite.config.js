import { raxTranslations } from '@runic-artifex/vite-plugin-rax-translations';
import { defineConfig } from 'vite';

// The plugin compiles translations/rax.json, the catalog that ../Tray formats in C# as well.
export default defineConfig({
  plugins: [raxTranslations({ project: 'translations' })],
});
