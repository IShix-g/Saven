import { defineRouteMiddleware } from '@astrojs/starlight/route-data';

type Entry = App.Locals['starlightRoute']['sidebar'][number];

const API_PATH = /^\/(?:[a-z]{2}\/)?api\//;

const isApiHref = (href: string) => API_PATH.test(href);
const hasApiLink = (entry: Entry): boolean =>
	entry.type === 'link' ? isApiHref(entry.href) : entry.entries.some(hasApiLink);
const firstLink = (entry: Entry): Extract<Entry, { type: 'link' }> | undefined =>
	entry.type === 'link' ? entry : entry.entries.map(firstLink).find(Boolean);

// The API reference gets its own sidebar: on API pages only the API groups are shown,
// and elsewhere the API group collapses into a single link to the API overview.
export const onRequest = defineRouteMiddleware((context) => {
	const route = context.locals.starlightRoute;
	const docsHome = route.locale ? `/${route.locale}/` : '/';
	const onApiPage = API_PATH.test(context.url.pathname);
	if (onApiPage || context.url.pathname === docsHome) {
		route.editUrl = undefined;
		route.lastUpdated = undefined;
	}

	const apiIndex = route.sidebar.findIndex(hasApiLink);
	if (apiIndex < 0) return;

	const apiGroup = route.sidebar[apiIndex]!;
	const overview = firstLink(apiGroup)!;

	if (onApiPage) {
		const back: Entry = {
			type: 'link',
			label: route.locale === 'ja' ? '← ドキュメントに戻る' : '← Back to docs',
			href: docsHome,
			isCurrent: false,
			badge: undefined,
			attrs: {},
		};
		route.sidebar = [back, ...(apiGroup.type === 'group' ? apiGroup.entries : [apiGroup])];
		const { prev, next } = route.pagination;
		if (prev && !isApiHref(prev.href)) route.pagination.prev = undefined;
		if (next && !isApiHref(next.href)) route.pagination.next = undefined;
	} else {
		route.sidebar[apiIndex] = { ...overview, label: apiGroup.label, isCurrent: false };
		const ja = route.locale === 'ja';
		const prefix = ja ? '/ja' : '';
		const articles: { slug: string; ja: string; en?: string }[] = [
			{ slug: 'save-data-loss', ja: 'セーブデータが消える・壊れる原因と対策', en: 'Why Save Data Gets Lost or Corrupted' },
			{ slug: 'save-on-quit', ja: 'アプリ終了時にセーブするのは危険？', en: "Why You Shouldn't Save Only on Quit" },
			{ slug: 'save-data-location', ja: 'セーブデータの保存場所はどこ？OS別に解説', en: 'Where Does Unity Store Save Data?' },
			{ slug: 'save-methods', ja: 'セーブデータの保存方法を比較', en: 'PlayerPrefs vs JSON vs Binary vs SQLite' },
			{ slug: 'jsonutility', ja: 'JsonUtilityで保存できない？よくある原因と対策', en: 'JsonUtility Not Saving? Causes and Fixes' },
			{ slug: 'save-encryption', ja: 'セーブデータを暗号化する方法と注意点', en: 'Encrypting Save Data' },
			{ slug: 'save-migration', ja: 'アップデートでセーブデータが壊れる？', en: 'Will Your Update Break Old Saves?' },
			{ slug: 'scene-data', ja: 'シーンを切り替えるとデータが消える？', en: 'Data Lost When Switching Scenes?' },
			{ slug: 'scriptableobject-save', ja: 'ScriptableObjectにセーブできない？', en: 'Can You Save to a ScriptableObject?' },
		];
		// An article without `en` is Japanese only: it is left out of the English sidebar
		// and its page drops the language links.
		const jaOnly = articles.filter(({ en }) => !en).map(({ slug }) => `/ja/${slug}/`);
		if (jaOnly.includes(context.url.pathname)) {
			route.head = route.head.filter(({ attrs }) => !attrs?.hreflang);
		}
		route.sidebar.push({
			type: 'group',
			label: ja ? 'コラム' : 'Articles',
			collapsed: false,
			badge: undefined,
			entries: articles.filter(({ en }) => ja || en).map(({ slug, ...labels }) => {
				const href = `${prefix}/${slug}/`;
				return {
					type: 'link', href, label: ja ? labels.ja : labels.en!,
					isCurrent: context.url.pathname === href, badge: undefined, attrs: {},
				};
			}),
		});
		const { prev, next } = route.pagination;
		if (prev && isApiHref(prev.href)) route.pagination.prev = undefined;
		if (next && isApiHref(next.href)) route.pagination.next = undefined;
	}
});
