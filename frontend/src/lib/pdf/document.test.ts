// @vitest-environment node
import { describe, expect, it } from 'vitest';
import { formatIngredientAmount } from '$lib/domain/format';
import type { Ingredient, ProductRef, Step } from '$lib/domain/types';
import { buildRecipeDocument, pdfFileName, type PdfModel } from './document';

const product = (over: Partial<ProductRef>): ProductRef =>
	({
		id: 'p',
		name: 'mleko',
		measureKind: 'volume',
		displayClass: 'liquid',
		hasSizes: false,
		allowHalf: false,
		gramsPerMl: 1,
		gramsPerPiece: null,
		pieceForms: null,
		...over
	}) as ProductRef;

const milk: Ingredient = {
	id: 'i1',
	product: product({}),
	quantity: { value: 1, unit: 'glass' },
	baseAmount: 250,
	note: 'ciepłe',
	optional: true
};
const salt: Ingredient = {
	id: 'i2',
	product: product({ name: 'sól', measureKind: 'mass', displayClass: 'spice' }),
	quantity: null,
	baseAmount: null,
	note: null,
	optional: false
};

const text = (s: string): Step['blocks'][number] => ({ type: 'text', text: s });
const stepWithPhoto: Step = {
	id: 's1',
	blocks: [
		text('Wymieszaj wszystko.'),
		{ type: 'image', imageId: 'img-1', caption: 'PODPIS-ZDJECIA' } as Step['blocks'][number],
		text('Odstaw na chwilę.')
	]
};

const model = (over: Partial<PdfModel> = {}): PdfModel => ({
	title: 'Żółta zupa łódzka',
	description: 'Opis przepisu',
	variant: { name: 'Przepis podstawowy', isBase: true },
	cover: null,
	prepMinutes: 10,
	cookMinutes: 20,
	servings: { value: 4, approximate: false },
	scalingNote: null,
	utensils: ['garnek'],
	factor: 1,
	liquidUnits: 'kitchen',
	rows: [
		{ ingredient: milk, label: 'mleko' },
		{ ingredient: salt, label: 'sól' },
		{ ingredient: null, label: 'cebula' }
	],
	prepSteps: [],
	instructionSteps: [stepWithPhoto],
	...over
});

type Node = { [key: string]: unknown };

/** Every object node of the definition tree, depth first. */
function nodes(value: unknown): Node[] {
	if (Array.isArray(value)) return value.flatMap(nodes);
	if (value && typeof value === 'object') {
		const own = value as Node;
		return [own, ...Object.values(own).flatMap(nodes)];
	}
	return [];
}
const images = (m: PdfModel) => nodes(buildRecipeDocument(m).content).filter((n) => 'image' in n);
const strings = (m: PdfModel) =>
	nodes(buildRecipeDocument(m).content).flatMap((n) => {
		if (typeof n.text === 'string') return [n.text];
		// A text node can mix plain strings with styled runs.
		return Array.isArray(n.text) ? n.text.filter((p): p is string => typeof p === 'string') : [];
	});
const everything = (m: PdfModel) => strings(m).join('\n');

describe('buildRecipeDocument', () => {
	it('is A4 and carries the title, variant line, times, servings, utensils and description', () => {
		expect(buildRecipeDocument(model()).pageSize).toBe('A4');
		const all = everything(model());
		for (const part of [
			'Żółta zupa łódzka',
			'Wariant: Przepis podstawowy',
			'Przygotowanie: 10 min',
			'Gotowanie: 20 min',
			'Porcje: 4',
			'Przybory: ',
			'garnek',
			'Opis przepisu',
			'Składniki',
			'Wykonanie'
		]) {
			expect(all).toContain(part);
		}
	});

	it('prints amounts with the screen formatter: notes, optional, "do smaku" and removed rows', () => {
		const all = everything(model());
		expect(all).toContain('1 szklanka');
		expect(all).toContain(', ciepłe');
		expect(all).toContain('(opcjonalnie)');
		expect(all).toContain('do smaku');
		expect(all).toContain('cebula');
		expect(all).toContain('pominięty w tym wyborze');
	});

	it('scaled amounts equal the formatter output, with the ~ marker', () => {
		const scaled = formatIngredientAmount(milk, 1.5, { liquidUnits: 'kitchen' });
		expect(scaled?.text).toBe('1 ½ szklanki');
		expect(everything(model({ factor: 1.5 }))).toContain('1 ½ szklanki');
		const odd = formatIngredientAmount(milk, 1.13, { liquidUnits: 'kitchen' });
		expect(odd?.approximate).toBe(true);
		expect(everything(model({ factor: 1.13 }))).toContain(`~${odd?.text}`);
	});

	it('metric and kitchen settings differ', () => {
		const kitchen = everything(model({ liquidUnits: 'kitchen', factor: 1.5 }));
		const metric = everything(model({ liquidUnits: 'metric', factor: 1.5 }));
		expect(kitchen).not.toEqual(metric);
		expect(metric).toContain('ml');
	});

	it('shows the scaling banner text and the scaled servings', () => {
		const m = model({
			scalingNote: 'Przeliczono ×1,5 według: 6 porcji',
			servings: { value: 6, approximate: false }
		});
		expect(everything(m)).toContain('Przeliczono ×1,5 według: 6 porcji');
		expect(everything(m)).toContain('Porcje: 6');
		expect(everything(model())).not.toContain('Przeliczono');
	});

	it('names a variant or the custom mix on the variant line', () => {
		expect(everything(model({ variant: { name: 'Wegańska', isBase: false } }))).toContain(
			'Wariant: Wegańska'
		);
		expect(everything(model({ variant: { name: 'Własna kombinacja', isBase: false } }))).toContain(
			'Wariant: Własna kombinacja'
		);
	});

	it('embeds the cover only; step photos and captions are absent', () => {
		const withCover = model({ cover: 'data:image/jpeg;base64,AAAA' });
		expect(images(withCover)).toHaveLength(1);
		const all = everything(withCover);
		expect(all).not.toContain('PODPIS-ZDJECIA');
		expect(all).not.toContain('img-1');
		expect(all).toContain('Wymieszaj wszystko.');
		expect(all).toContain('Odstaw na chwilę.');
	});

	it('has no image node without a cover', () => {
		expect(images(model({ cover: null }))).toHaveLength(0);
	});

	it('leaves out empty sections and omits Przygotowanie without prep steps', () => {
		const all = everything(
			model({ prepMinutes: null, cookMinutes: null, servings: null, utensils: [] })
		);
		expect(all).not.toContain('Gotowanie');
		expect(all).not.toContain('Porcje');
		expect(all).not.toContain('Przybory');
		expect(all).not.toContain('Przygotowanie');
		expect(everything(model({ prepSteps: [stepWithPhoto] }))).toContain('Przygotowanie');
	});
});

describe('pdfFileName', () => {
	it('slugs the title, folding Polish letters', () => {
		expect(pdfFileName(model())).toBe('zolta-zupa-lodzka.pdf');
	});
	it('adds the variant name unless the base recipe is shown', () => {
		expect(pdfFileName(model({ variant: { name: 'Wegańska', isBase: false } }))).toBe(
			'zolta-zupa-lodzka-weganska.pdf'
		);
		expect(pdfFileName(model({ variant: { name: 'Własna kombinacja', isBase: false } }))).toBe(
			'zolta-zupa-lodzka-wlasna-kombinacja.pdf'
		);
	});
	it('is safe for odd titles', () => {
		expect(pdfFileName(model({ title: '../ "x"/\\ ??' }))).toBe('x.pdf');
		expect(pdfFileName(model({ title: '???' }))).toBe('przepis.pdf');
		expect(pdfFileName(model({ title: 'a'.repeat(200) })).length).toBeLessThanOrEqual(64);
	});
});
