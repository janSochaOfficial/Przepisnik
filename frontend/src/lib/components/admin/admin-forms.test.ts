import { describe, expect, it } from 'vitest';
import type { ProductRef } from '$lib/domain/types';
import { cleanPieceForms, mergeTargets, unitsOfKind } from './admin-forms';

describe('unitsOfKind', () => {
	it('stays within the measure kind', () => {
		expect(unitsOfKind('mass')).toEqual(['g', 'kg']);
		expect(unitsOfKind('count')).toEqual(['piece']);
		expect(unitsOfKind('volume')).toContain('glass');
		expect(unitsOfKind('volume')).not.toContain('g');
	});
});

describe('mergeTargets', () => {
	it('leaves out the source', () => {
		const products = [{ id: 'a' }, { id: 'b' }] as ProductRef[];
		expect(mergeTargets(products, 'a').map((p) => p.id)).toEqual(['b']);
	});
});

describe('cleanPieceForms', () => {
	const blank = { one: ' ', few: '', many: '', fraction: '' };

	it('is null when every form is blank', () => {
		expect(cleanPieceForms(blank)).toBeNull();
	});

	it('reports partly filled forms', () => {
		expect(cleanPieceForms({ ...blank, one: 'ząbek' })).toBe('partial');
	});

	it('trims complete forms', () => {
		expect(
			cleanPieceForms({ one: ' ząbek ', few: 'ząbki', many: 'ząbków', fraction: 'ząbka' })
		).toEqual({
			one: 'ząbek',
			few: 'ząbki',
			many: 'ząbków',
			fraction: 'ząbka'
		});
	});
});
