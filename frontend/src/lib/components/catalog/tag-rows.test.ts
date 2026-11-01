import { describe, expect, it } from 'vitest';
import {
	baseRows,
	clipHeight,
	frontLoadSelected,
	mergeOrder,
	rowCount,
	rowIndices,
	rowLimit,
	rowStep,
	sameSequence
} from './tag-rows';

const tag = (id: string) => ({ id, name: id });

describe('row limits', () => {
	it('shows 1 row on desktop and 2 on mobile when collapsed', () => {
		expect(baseRows(true)).toBe(1);
		expect(baseRows(false)).toBe(2);
		expect(rowLimit(true, 0)).toBe(1);
		expect(rowLimit(false, 0)).toBe(2);
	});

	it('adds 2 rows per press on desktop and 4 on mobile', () => {
		expect(rowStep(true)).toBe(2);
		expect(rowStep(false)).toBe(4);
		expect(rowLimit(true, 1)).toBe(3);
		expect(rowLimit(true, 2)).toBe(5);
		expect(rowLimit(false, 1)).toBe(6);
		expect(rowLimit(false, 2)).toBe(10);
	});
});

describe('rowIndices', () => {
	it('groups chips by their top', () => {
		expect(rowIndices([6, 6, 6, 50, 50, 94])).toEqual([0, 0, 0, 1, 1, 2]);
	});

	it('returns no rows for no chips', () => {
		expect(rowIndices([])).toEqual([]);
		expect(rowCount([])).toBe(0);
	});

	it('counts rows from the last chip', () => {
		expect(rowCount(rowIndices([6, 6, 50]))).toBe(2);
		expect(rowCount(rowIndices([6]))).toBe(1);
	});
});

describe('clipHeight', () => {
	const tops = [6, 6, 6, 50, 50, 94, 94];
	const rows = rowIndices(tops);

	it('clips at the first chip of the first hidden row', () => {
		expect(clipHeight(tops, rows, 1)).toBe(50);
		expect(clipHeight(tops, rows, 2)).toBe(94);
	});

	it('clips nothing when every row is visible', () => {
		expect(clipHeight(tops, rows, 3)).toBeUndefined();
		expect(clipHeight([], [], 1)).toBeUndefined();
	});
});

describe('frontLoadSelected', () => {
	const items = ['a', 'b', 'c', 'd', 'e'].map(tag);
	// Two rows of two chips each, then a third row with one chip; the limit is 2 rows.
	const rows = [0, 0, 1, 1, 2];

	it('moves selected chips that are hidden to the front, keeping the rest in order', () => {
		const result = frontLoadSelected(items, ['d', 'e'], rows, 2);
		expect(result.map((item) => item.id)).toEqual(['e', 'a', 'b', 'c', 'd']);
	});

	it('moves every hidden selected chip, in its own order', () => {
		const result = frontLoadSelected(items, ['e', 'c'], rows, 1);
		expect(result.map((item) => item.id)).toEqual(['c', 'e', 'a', 'b', 'd']);
	});

	it('leaves the order alone when every selected chip is visible', () => {
		const result = frontLoadSelected(items, ['b'], rows, 2);
		expect(result.map((item) => item.id)).toEqual(['a', 'b', 'c', 'd', 'e']);
	});

	it('leaves the order alone when nothing is selected', () => {
		const result = frontLoadSelected(items, [], rows, 1);
		expect(result.map((item) => item.id)).toEqual(['a', 'b', 'c', 'd', 'e']);
	});

	it('is stable once applied', () => {
		const once = frontLoadSelected(items, ['e'], rows, 2);
		const rowsAfter = [0, 0, 1, 1, 2];
		const twice = frontLoadSelected(once, ['e'], rowsAfter, 2);
		expect(twice.map((item) => item.id)).toEqual(['e', 'a', 'b', 'c', 'd']);
	});
});

describe('mergeOrder', () => {
	it('keeps the remembered order and appends new items in their own order', () => {
		const items = ['a', 'b', 'c', 'd'].map(tag);
		const merged = mergeOrder(items, ['c', 'a', 'gone']);
		expect(merged.map((item) => item.id)).toEqual(['c', 'a', 'b', 'd']);
	});

	it('returns the items in their own order when nothing is remembered', () => {
		const items = ['a', 'b'].map(tag);
		expect(mergeOrder(items, []).map((item) => item.id)).toEqual(['a', 'b']);
	});

	it('returns the same item objects', () => {
		const items = ['a', 'b'].map(tag);
		expect(mergeOrder(items, ['b'])[0]).toBe(items[1]);
	});
});

describe('sameSequence', () => {
	it('compares values in order', () => {
		expect(sameSequence([1, 2], [1, 2])).toBe(true);
		expect(sameSequence([1, 2], [2, 1])).toBe(false);
		expect(sameSequence([1], [1, 2])).toBe(false);
		expect(sameSequence([], [])).toBe(true);
	});
});
