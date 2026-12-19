import type { APIRoute } from 'astro';
import { documents, renderPage, type Page } from '../markdown';

function index(pages: Page[]) {
	const home = pages[0]!;
	const ja = home.slug === 'ja';
	const link = (page: Page) =>
		`- [${page.title}](${page.url}index.md)` + (page.description ? ' — ' + page.description : '');
	const api = (page: Page) => page.slug.split('/').includes('api');
	return [
		'# Saven',
		'> ' + home.description,
		ja ? '## ドキュメント' : '## Documentation',
		pages.filter(page => !api(page)).map(link).join('\n'),
		ja ? '## API リファレンス（英語）' : '## API Reference',
		pages.filter(api).map(link).join('\n'),
		ja ? '## 関連リンク' : '## Resources',
		`- [${ja ? '全文' : 'Full documentation'}](${home.url}llms-full.txt)\n` +
			'- [GitHub](https://github.com/IShix-g/Saven)',
	].join('\n\n') + '\n';
}

export async function getStaticPaths() {
	return (await documents()).flatMap(pages => {
		const prefix = pages[0]!.url.pathname.slice(1);
		return [
			{ params: { path: prefix + 'llms' }, props: { text: index(pages) } },
			{ params: { path: prefix + 'llms-full' }, props: { text: pages.map(renderPage).join('\n---\n\n') } },
		];
	});
}

export const GET: APIRoute = ({ props }) =>
	new Response(props.text, { headers: { 'Content-Type': 'text/plain; charset=utf-8' } });
