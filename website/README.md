# Saven Docs

Documentation site for Saven, built with [Astro](https://astro.build) + [Starlight](https://starlight.astro.build).
Published at https://saven.ishix-jp.com/ by `.github/workflows/deploy-docs.yaml` on every push to `main` that touches `website/`.

## Structure

| Path | Content |
| --- | --- |
| `src/content/docs/*.md(x)` | English pages (served at `/`) |
| `src/content/docs/ja/*.md(x)` | Japanese pages (served at `/ja/`) |
| `src/content/docs/api/` | Generated API reference (see [API reference](#api-reference)) |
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

## Markdown exports

Astro builds `index.md` alongside each HTML page. Each language has a Markdown index (`/llms.txt`, `/ja/llms.txt`) and a complete copy (`/llms-full.txt`, `/ja/llms-full.txt`). The Japanese exports include the English API reference, just like the site.

Edit the source pages under `src/content/docs/`. When adding MDX components, update the conversion in `src/markdown.ts` and check the output in `dist/` after `npm run build`. The crawler rules and sitemap URL live in `public/robots.txt`.

## API reference

The pages under `src/content/docs/api/` are generated from the XML documentation comments in `Packages/com.ishix.saven/Runtime`. The Japanese site displays the same English API reference through Starlight's locale fallback. Do not edit the generated pages by hand. After changing the public API or its comments, regenerate them from the repository root and commit the result:

```bash
scripts/generate-api-docs
```

The script needs the .NET SDK and runs [DocFX](https://dotnet.github.io/docfx/) as a local tool pinned in `.config/dotnet-tools.json`. It also needs `Saven.csproj`, which Unity generates when the project is opened: DocFX resolves UnityEngine and package types through the DLLs that project references. Because of this, the pages are generated locally rather than in the deploy workflow. A git worktree has no `Saven.csproj`, so pass the main checkout's: `scripts/generate-api-docs --csproj <main checkout>/Saven.csproj`.

Pages are grouped by Runtime source folder. The groups, their order and their labels are listed in `api-groups.json`, which both the script and the sidebar in `astro.config.mjs` read. The script stops if it finds a type in a folder that is not listed there. On API pages the sidebar shows only the API groups, and on other pages the API reference is a single link (`src/routeData.ts`).

## Commands

Run from this `website/` directory.

| Command | Action |
| --- | --- |
| `npm install` | Install dependencies |
| `npm run dev` | Start the local dev server at `http://localhost:4321/` |
| `npm run build` | Build the site into `dist/` |
| `npm run preview` | Preview the build locally |
