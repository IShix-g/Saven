import type { APIRoute } from 'astro';
import { documents, renderPage } from '../../markdown';

export async function getStaticPaths() {
	return (await documents()).flat().map(page => ({
		params: { slug: page.slug || undefined },
		props: { text: renderPage(page) },
	}));
}

export const GET: APIRoute = ({ props }) =>
	new Response(props.text, { headers: { 'Content-Type': 'text/markdown; charset=utf-8' } });
