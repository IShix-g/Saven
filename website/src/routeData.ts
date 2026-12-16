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
	const apiIndex = route.sidebar.findIndex(hasApiLink);
	if (apiIndex < 0) return;

	const apiGroup = route.sidebar[apiIndex]!;
	const overview = firstLink(apiGroup)!;
	const onApiPage = API_PATH.test(context.url.pathname);

	if (onApiPage) {
		const docsHome = route.locale ? `/${route.locale}/` : '/';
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
		const { prev, next } = route.pagination;
		if (prev && isApiHref(prev.href)) route.pagination.prev = undefined;
		if (next && isApiHref(next.href)) route.pagination.next = undefined;
	}
});
