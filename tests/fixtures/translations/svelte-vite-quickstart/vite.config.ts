import { svelte } from "@sveltejs/vite-plugin-svelte";
import { raxTranslations } from "@runic-artifex/vite-plugin-rax-translations";
import { defineConfig } from "vite";

export default defineConfig({
  plugins: [raxTranslations(), svelte()],
});
