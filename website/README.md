# Saven Docs

Documentation site for Saven, built with [Astro](https://astro.build) + [Starlight](https://starlight.astro.build).
Published at https://ishix-g.github.io/Saven/ by `.github/workflows/deploy-docs.yaml` on every push to `main` that touches `website/`.

## Structure

| Path | Content |
| --- | --- |
| `src/content/docs/*.md(x)` | English pages (served at `/Saven/`) |
| `src/content/docs/ja/*.md(x)` | Japanese pages (served at `/Saven/ja/`) |
| `src/assets/` | Images used by pages and the repository README |
| `astro.config.mjs` | Site settings, languages and sidebar |

The site is the main documentation. The repository README (`README.md` in English, `README_ja.md` in Japanese) is a short entry point (overview, installation, quick start) that links here. The top pages (`index.mdx`, `ja/index.mdx`) are a short overview: features, installation, quick start, and links to the detailed pages. They are MDX so they can use Starlight components (`Card`, `Steps`, `LinkButton`, `LinkCard`). Keep details on their own pages rather than adding them here. When you change the installation steps or quick start, update both READMEs as well.

To show images side by side, wrap each one in a `<div>` inside `<div class="image-grid">`; the grid switches to one column on narrow screens.

Each page needs a `title` in its frontmatter. To add a page, create it in both languages with the same file name and add its slug to `sidebar` in `astro.config.mjs`.
Mermaid code blocks (```` ```mermaid ````) are rendered as diagrams. Clicking a diagram opens it in a zoomable viewer (`src/scripts/diagram-viewer.ts`).

Images are zoomable with [starlight-image-zoom](https://github.com/HiDeoo/starlight-image-zoom), added in `src/components/MarkdownContent.astro`. To keep an image from zooming, wrap it in an element with the `not-content` class in `.md` pages. In `.mdx` pages that wrapper is not detected, so use `<Image src={...} alt="..." data-zoom-off />` instead (the top pages do this for the logo).

The badges above the top page titles come from the `badges` frontmatter field, rendered by `src/components/PageTitle.astro`.

UI strings for our own components live in `src/content/i18n/en.json` (default) and `ja.json`. A key missing from `ja.json` falls back to English.

The notice above every page comes from `siteNotice` in those files (`src/components/Banner.astro`). Set it to `""` in both files to hide it.

## Commands

Run from this `website/` directory.

| Command | Action |
| --- | --- |
| `npm install` | Install dependencies |
| `npm run dev` | Start the local dev server at `http://localhost:4321/Saven/` |
| `npm run build` | Build the site into `dist/` |
| `npm run preview` | Preview the build locally |
