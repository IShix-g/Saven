// @ts-check
import { defineConfig } from 'astro/config';
import starlight from '@astrojs/starlight';
import mermaid from 'astro-mermaid';
import starlightImageZoom from 'starlight-image-zoom';

// https://astro.build/config
export default defineConfig({
	site: 'https://ishix-g.github.io',
	base: '/Saven',
	// Pages use relative links such as `save-file-viewer/`, which resolve wrongly from `/Saven/ja` (no slash).
	trailingSlash: 'always',
	integrations: [
		// Must come before Starlight so ```mermaid blocks are not turned into code blocks.
		mermaid({ autoTheme: true }),
		starlight({
			title: 'Saven',
			plugins: [starlightImageZoom()],
			description: 'Save data management plugin for Unity.',
			logo: { src: './src/assets/saven-logo.webp', replacesTitle: true },
			favicon: '/favicon.png',
			head: [
				{ tag: 'link', attrs: { rel: 'apple-touch-icon', href: '/Saven/apple-touch-icon.png' } },
			],
			social: [{ icon: 'github', label: 'GitHub', href: 'https://github.com/IShix-g/Saven' }],
			editLink: { baseUrl: 'https://github.com/IShix-g/Saven/edit/main/website/' },
			defaultLocale: 'root',
			locales: {
				root: { label: 'English', lang: 'en' },
				ja: { label: '日本語', lang: 'ja' },
			},
			customCss: ['./src/styles/custom.css'],
			components: {
				Banner: './src/components/Banner.astro',
				MarkdownContent: './src/components/MarkdownContent.astro',
				PageTitle: './src/components/PageTitle.astro',
			},
			sidebar: [
				{ label: 'Overview', translations: { ja: '概要' }, slug: 'index' },
				{ label: 'Guides by Goal', translations: { ja: '目的別ガイド' }, slug: 'guides' },
				{
					label: 'Basics',
					translations: { ja: '基本' },
					items: ['getting-started', 'auto-save', 'save-file-viewer', 'settings'],
				},
				{
					label: 'Data Safety',
					translations: { ja: 'データの保護' },
					items: ['data-safety', 'save-recovery', 'dialogs', 'encryption'],
				},
				{
					label: 'Integration & Migration',
					translations: { ja: '連携と移行' },
					items: ['serializers', 'importer', 'schema-migration', 'cloud-save', 'di'],
				},
				{
					label: 'Reference',
					translations: { ja: 'リファレンス' },
					items: ['advanced-api', 'autosave-performance', 'deserialization-performance'],
				},
			],
		}),
	],
});
