import { describe, expect, it } from 'vitest';
import type { components } from '$lib/api/schema';
import type { ProductRef } from '$lib/domain/types';
import { draftFromImport, validateDraft } from './draft';
import { isLockedFile, sourceLink } from './transfer';

type Row = components['schemas']['RecipeImportIngredient'];

const flour: ProductRef = {
	id: 'p-flour',
	name: 'mąka',
	measureKind: 'mass',
	hasSizes: false,
	allowHalf: false,
	category: 'other',
	displayClass: 'weight',
	gramsPerMl: null,
	gramsPerPiece: null,
	defaultPackageAmount: null,
	pieceForms: null,
	isVerified: true
};

const row: Row = {
	rawText: '200 g mąki',
	productName: 'mąki',
	product: flour,
	quantity: { value: 200, unit: 'g' },
	note: null
};

const imported: components['schemas']['RecipeImportDraft'] = {
	sourceUrl: 'https://example.com/a',
	title: 'Placki',
	description: null,
	coverImage: null,
	prepMinutes: 5,
	cookMinutes: null,
	servings: 2,
	tags: ['obiad'],
	ingredients: [row],
	prepSteps: [],
	instructionSteps: [{ text: 'Smaż.' }]
};

function draftWith(over: Partial<Row>) {
	return draftFromImport({ ...imported, ingredients: [{ ...row, ...over }] });
}

function single(over: Partial<Row>) {
	const first = draftWith(over).ingredients[0];
	if (!first) throw new Error('no row');
	return first;
}

describe('draftFromImport', () => {
	it('fills the recipe fields and keeps a complete row free of hints', () => {
		const draft = draftFromImport(imported);
		expect(draft).toMatchObject({
			title: 'Placki',
			description: '',
			prepMinutes: 5,
			servings: 2,
			tags: ['obiad'],
			prepSteps: []
		});
		expect(draft.instructionSteps[0]?.blocks[0]).toMatchObject({ type: 'text', text: 'Smaż.' });
		const first = draft.ingredients[0];
		expect(first).toMatchObject({ product: flour, value: 200, unit: 'g', toTaste: false });
		expect(first?.rawText).toBeUndefined();
		expect(first?.productQuery).toBeUndefined();
	});

	it('shows the line and prefills the name when no product was recognised', () => {
		const first = single({ product: null });
		expect(first.product).toBeNull();
		expect(first.value).toBe(200);
		expect(first.rawText).toBe('200 g mąki');
		expect(first.productQuery).toBe('mąki');
	});

	it('shows the line when the amount of a recognised product was dropped, and asks for it', () => {
		const over = { quantity: null, rawText: '1 szklanka mąki' };
		expect(single(over).rawText).toBe('1 szklanka mąki');
		expect(single(over).toTaste).toBe(false);
		expect(validateDraft(draftWith(over))).toHaveProperty(['ingredients[0].quantity']);
	});

	it.each([
		['sól', true],
		['sól do smaku', true],
		['1 łyżka soli Do Smaku', true],
		['szczypta soli', true],
		['2 puszki pomidorów', false],
		['½ puszki pomidorów', false]
	])('"%s" without a quantity: to taste is %s', (rawText, toTaste) => {
		expect(single({ quantity: null, rawText }).toTaste).toBe(toTaste);
	});

	it('starts with an empty row and step when the page had none, so the form works', () => {
		const draft = draftFromImport({ ...imported, ingredients: [], instructionSteps: [] });
		expect(draft.ingredients).toHaveLength(1);
		expect(draft.instructionSteps).toHaveLength(1);
	});

	it('blocks saving while a row has no product', () => {
		expect(validateDraft(draftWith({ product: null }))).toHaveProperty(['ingredients[0].product']);
	});
});

describe('sourceLink', () => {
	it('gives the host without www and the link', () => {
		expect(sourceLink('https://www.example.com/a?b=1')).toEqual({
			href: 'https://www.example.com/a?b=1',
			host: 'example.com'
		});
		expect(sourceLink('http://przepisy.example.com')?.host).toBe('przepisy.example.com');
	});

	it.each(['javascript:alert(1)', 'data:text/html,x', 'ftp://example.com/', 'nie adres', '', null])(
		'is null for %s',
		(url) => {
			expect(sourceLink(url)).toBeNull();
		}
	);
});

describe('isLockedFile', () => {
	it('is true only for a file whose recipe says so', () => {
		expect(isLockedFile({ recipe: { importLocked: true } })).toBe(true);
		expect(isLockedFile({ recipe: { importLocked: false } })).toBe(false);
		expect(isLockedFile({ recipe: {} })).toBe(false);
		expect(isLockedFile(null)).toBe(false);
		expect(isLockedFile('tekst')).toBe(false);
	});
});
