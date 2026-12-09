- Third-party dependencies are on their latest stable versions (D088.5), none
  published the same day as the update (D038). `RunicArtifex.Translations.Hosting`
  depends on `Microsoft.Extensions.DependencyInjection.Abstractions` 10.0.15 or
  later (was 10.0.14). The npm packages are built and tested with Svelte 5.60.2,
  SvelteKit 3.5.1 and Vite 8.4.1; their peer ranges are unchanged, and the
  package consumer and quick-start checks still install Svelte 5.57.1 and
  SvelteKit 3.0.0, the oldest supported versions. The Vite quick start installs
  Vite 8.4.1.
