// Motion for reordering rows in the recipe editors (DESIGN §9, PROJECT D-47).
// Rows slide to their new place when they change order; under `prefers-reduced-motion: reduce`
// the duration is 0. The global CSS rule in app.css does not cover JS-driven (WAAPI) animations,
// so the check is made here.

import { tick } from 'svelte';
import { flip } from 'svelte/animate';

export const REORDER_MS = 200;

/** Duration of a reorder slide in ms: 0 when the user asks for reduced motion. */
export function reorderDuration(): number {
	if (typeof matchMedia !== 'function') return REORDER_MS;
	return matchMedia('(prefers-reduced-motion: reduce)').matches ? 0 : REORDER_MS;
}

/**
 * The `animate:` directive for keyed rows: a FLIP slide that also lifts the moving row above its
 * neighbours (`z-index`, needs `relative` on the row) so it is not painted under them.
 */
export function reorder(node: Element, fromTo: { from: DOMRect; to: DOMRect }) {
	const slide = flip(node, fromTo, { duration: reorderDuration() });
	return {
		...slide,
		css: (t: number, u: number) => `z-index: 1; ${slide.css?.(t, u) ?? ''}`
	};
}

/**
 * Runs `update` (which reorders the list), then gives focus back to the control that was pressed.
 * Moving a keyed node in the DOM drops focus, so repeated presses would otherwise stop working by
 * keyboard. A disabled control (the row reached the end) cannot take focus, so the next enabled
 * button beside it (the opposite arrow) takes it instead of focus falling back to the page.
 */
export async function keepFocusAfter(control: EventTarget | null, update: () => void) {
	update();
	await tick();
	if (!(control instanceof HTMLButtonElement) || !control.isConnected) return;
	if (control.disabled) {
		control.parentElement?.querySelector<HTMLButtonElement>('button:not(:disabled)')?.focus();
	} else {
		control.focus();
	}
}
