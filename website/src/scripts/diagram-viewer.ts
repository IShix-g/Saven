// Opens Mermaid diagrams in a full-screen dialog where they can be zoomed and panned.
// astro-mermaid replaces the contents of each `pre.mermaid` when it renders (and again on theme change),
// so everything here works through event delegation on the `pre` element rather than on the SVG.

// UI strings are rendered into the page from src/content/i18n/*.json by MarkdownContent.astro.
const text: Record<'open' | 'dialog' | 'zoomIn' | 'zoomOut' | 'fit' | 'close' | 'hint', string> = JSON.parse(
	document.getElementById('diagram-viewer-text')?.textContent || '{}',
);

const MIN_SCALE = 0.1;
const MAX_SCALE = 8;
const BUTTON_STEP = 1.25;

let dialog: HTMLDialogElement | undefined;
let stage: HTMLDivElement;
let content: HTMLDivElement;
let diagramWidth = 0;
let diagramHeight = 0;
let scale = 1;
let x = 0;
let y = 0;

const pointers = new Map<number, { x: number; y: number }>();
let pinchDistance = 0;

function apply() {
	content.style.transform = `translate(${x}px, ${y}px) scale(${scale})`;
}

/** Zooms so the point (px, py) on the stage stays under the cursor or fingers. */
function zoomAt(nextScale: number, px: number, py: number) {
	const clamped = Math.min(MAX_SCALE, Math.max(MIN_SCALE, nextScale));
	x = px - ((px - x) * clamped) / scale;
	y = py - ((py - y) * clamped) / scale;
	scale = clamped;
	apply();
}

function zoomAtCenter(factor: number) {
	zoomAt(scale * factor, stage.clientWidth / 2, stage.clientHeight / 2);
}

function fit() {
	const padding = 32;
	const availableWidth = Math.max(stage.clientWidth - padding * 2, 1);
	const availableHeight = Math.max(stage.clientHeight - padding * 2, 1);
	scale = Math.min(availableWidth / diagramWidth, availableHeight / diagramHeight, 2);
	x = (stage.clientWidth - diagramWidth * scale) / 2;
	y = (stage.clientHeight - diagramHeight * scale) / 2;
	apply();
}

function stagePoint(event: { clientX: number; clientY: number }) {
	const rect = stage.getBoundingClientRect();
	return { x: event.clientX - rect.left, y: event.clientY - rect.top };
}

function createDialog() {
	const el = document.createElement('dialog');
	el.className = 'diagram-viewer';
	el.setAttribute('aria-label', text.dialog);
	el.innerHTML = `
		<div class="diagram-viewer__toolbar">
			<button type="button" data-action="zoom-in" aria-label="${text.zoomIn}" title="${text.zoomIn}">+</button>
			<button type="button" data-action="zoom-out" aria-label="${text.zoomOut}" title="${text.zoomOut}">−</button>
			<button type="button" data-action="fit">${text.fit}</button>
			<span class="diagram-viewer__hint">${text.hint}</span>
			<button type="button" data-action="close" aria-label="${text.close}" title="${text.close}">×</button>
		</div>
		<div class="diagram-viewer__stage"><div class="diagram-viewer__content"></div></div>`;
	document.body.append(el);

	stage = el.querySelector('.diagram-viewer__stage')!;
	content = el.querySelector('.diagram-viewer__content')!;

	el.querySelector('.diagram-viewer__toolbar')!.addEventListener('click', (event) => {
		const action = (event.target as HTMLElement).closest('button')?.dataset.action;
		if (action === 'zoom-in') zoomAtCenter(BUTTON_STEP);
		else if (action === 'zoom-out') zoomAtCenter(1 / BUTTON_STEP);
		else if (action === 'fit') fit();
		else if (action === 'close') el.close();
	});

	el.addEventListener('keydown', (event) => {
		if (event.key === '+' || event.key === '=') zoomAtCenter(BUTTON_STEP);
		else if (event.key === '-') zoomAtCenter(1 / BUTTON_STEP);
		else if (event.key === '0') fit();
		else return;
		event.preventDefault();
	});

	el.addEventListener('close', () => {
		document.documentElement.classList.remove('diagram-viewer-open');
		content.replaceChildren();
		pointers.clear();
	});

	stage.addEventListener(
		'wheel',
		(event) => {
			event.preventDefault();
			// Trackpad pinch arrives as a wheel event with ctrlKey and small deltas.
			const intensity = event.ctrlKey ? 0.01 : 0.002;
			const p = stagePoint(event);
			zoomAt(scale * Math.exp(-event.deltaY * intensity), p.x, p.y);
		},
		{ passive: false },
	);

	stage.addEventListener('dblclick', (event) => {
		const p = stagePoint(event);
		zoomAt(scale * 2, p.x, p.y);
	});

	stage.addEventListener('pointerdown', (event) => {
		stage.setPointerCapture(event.pointerId);
		pointers.set(event.pointerId, stagePoint(event));
		if (pointers.size === 2) {
			const [a, b] = [...pointers.values()];
			pinchDistance = Math.hypot(a.x - b.x, a.y - b.y);
		}
		stage.classList.add('is-dragging');
	});

	stage.addEventListener('pointermove', (event) => {
		const previous = pointers.get(event.pointerId);
		if (!previous) return;
		const current = stagePoint(event);
		pointers.set(event.pointerId, current);

		if (pointers.size === 1) {
			x += current.x - previous.x;
			y += current.y - previous.y;
			apply();
		} else if (pointers.size === 2) {
			const [a, b] = [...pointers.values()];
			const distance = Math.hypot(a.x - b.x, a.y - b.y);
			if (pinchDistance > 0) zoomAt((scale * distance) / pinchDistance, (a.x + b.x) / 2, (a.y + b.y) / 2);
			pinchDistance = distance;
		}
	});

	const release = (event: PointerEvent) => {
		pointers.delete(event.pointerId);
		pinchDistance = 0;
		if (pointers.size === 0) stage.classList.remove('is-dragging');
	};
	stage.addEventListener('pointerup', release);
	stage.addEventListener('pointercancel', release);

	return el;
}

function open(source: SVGSVGElement) {
	dialog ??= createDialog();

	const svg = source.cloneNode(true) as SVGSVGElement;
	const box = source.viewBox.baseVal;
	const rect = source.getBoundingClientRect();
	diagramWidth = box && box.width > 0 ? box.width : rect.width;
	diagramHeight = box && box.height > 0 ? box.height : rect.height;
	// Mermaid sizes its SVG to the page column; give it its natural size and let the transform scale it.
	svg.removeAttribute('style');
	svg.setAttribute('width', String(diagramWidth));
	svg.setAttribute('height', String(diagramHeight));
	content.replaceChildren(svg);

	document.documentElement.classList.add('diagram-viewer-open');
	dialog.showModal();
	fit();
}

function openFrom(target: EventTarget | null) {
	const pre = (target as Element | null)?.closest?.('pre.mermaid[data-processed]');
	const svg = pre?.querySelector('svg');
	if (svg) open(svg);
}

document.addEventListener('click', (event) => openFrom(event.target));
document.addEventListener('keydown', (event) => {
	if ((event.key === 'Enter' || event.key === ' ') && (event.target as Element).matches?.('pre.mermaid')) {
		event.preventDefault();
		openFrom(event.target);
	}
});

for (const pre of document.querySelectorAll('pre.mermaid')) {
	pre.setAttribute('tabindex', '0');
	pre.setAttribute('role', 'button');
	pre.setAttribute('aria-label', text.open);
	pre.setAttribute('title', text.open);
}
