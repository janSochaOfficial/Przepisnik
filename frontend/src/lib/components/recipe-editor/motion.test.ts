import { afterEach, describe, expect, it, vi } from 'vitest';
import { keepFocusAfter, REORDER_MS, reorderDuration } from './motion';

function stubReducedMotion(reduce: boolean) {
	vi.stubGlobal(
		'matchMedia',
		vi.fn(() => ({ matches: reduce }))
	);
}

afterEach(() => {
	vi.unstubAllGlobals();
	document.body.innerHTML = '';
});

describe('reorderDuration', () => {
	it('is about 200 ms by default', () => {
		stubReducedMotion(false);
		expect(reorderDuration()).toBe(REORDER_MS);
	});

	it('is 0 under prefers-reduced-motion: reduce', () => {
		stubReducedMotion(true);
		expect(reorderDuration()).toBe(0);
	});
});

describe('keepFocusAfter', () => {
	it('runs the update and focuses the pressed button again', async () => {
		const button = document.createElement('button');
		document.body.append(button);
		const update = vi.fn(() => button.blur());
		await keepFocusAfter(button, update);
		expect(update).toHaveBeenCalledOnce();
		expect(document.activeElement).toBe(button);
	});

	it('leaves focus alone when the pressed button is now disabled', async () => {
		const button = document.createElement('button');
		document.body.append(button);
		await keepFocusAfter(button, () => (button.disabled = true));
		expect(document.activeElement).not.toBe(button);
	});
});
