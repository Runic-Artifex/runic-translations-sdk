import adapter from '@sveltejs/adapter-node';
import { raxTranslations } from '@runic-artifex/vite-plugin-rax-translations';
import { sveltekit } from '@sveltejs/kit/vite';
import { defineConfig } from 'vite';

export default defineConfig({
	plugins: [
		raxTranslations(),
		sveltekit({
			compilerOptions: {
				runes: ({ filename }) =>
					filename.split(/[/\\]/).includes('node_modules') ? undefined : true
			},
			adapter: adapter(),
			prerender: { entries: ['*', '/de'] }
		})
	]
});
