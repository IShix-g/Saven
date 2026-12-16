import { defineCollection } from 'astro:content';
import { z } from 'astro/zod';
import { docsLoader, i18nLoader } from '@astrojs/starlight/loaders';
import { docsSchema, i18nSchema } from '@astrojs/starlight/schema';

export const collections = {
	docs: defineCollection({
		loader: docsLoader(),
		schema: docsSchema({
			extend: z.object({
				// Small badge images shown in a row above the page title (src/components/PageTitle.astro).
				badges: z.array(z.object({ src: z.string(), alt: z.string() })).optional(),
			}),
		}),
	}),
	// UI strings for our own components. English (en.json) is the default; other languages override it.
	i18n: defineCollection({
		loader: i18nLoader(),
		schema: i18nSchema({
			extend: z
				.object({
					'diagramViewer.open': z.string(),
					'diagramViewer.dialog': z.string(),
					'diagramViewer.zoomIn': z.string(),
					'diagramViewer.zoomOut': z.string(),
					'diagramViewer.fit': z.string(),
					'diagramViewer.close': z.string(),
					'diagramViewer.hint': z.string(),
					'siteNotice': z.string(),
				})
				.partial(),
		}),
	}),
};
