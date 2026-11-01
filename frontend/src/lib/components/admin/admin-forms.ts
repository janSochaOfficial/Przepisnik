// Types and pure rules of the admin forms.
import type { components } from '$lib/api/schema';
import type { BuiltInUnit, MeasureKind, PluralForms, ProductRef } from '$lib/domain/types';

export type AdminUser = components['schemas']['AdminUser'];
export type AdminUnit = components['schemas']['AdminUnit'];

export const FORM_KEYS = ['one', 'few', 'many', 'fraction'] as const;

const UNITS_OF_KIND: Record<MeasureKind, BuiltInUnit[]> = {
	mass: ['g', 'kg'],
	volume: ['ml', 'l', 'glass', 'tbsp', 'tsp', 'drop', 'pinch'],
	count: ['piece']
};

/** The units an admin can define a unit with. They stay in its kind, which always converts for its product. */
export function unitsOfKind(kind: MeasureKind): BuiltInUnit[] {
	return UNITS_OF_KIND[kind];
}

/** What a merge can target: anything but the product being merged away. */
export function mergeTargets(products: readonly ProductRef[], sourceId: string): ProductRef[] {
	return products.filter((p) => p.id !== sourceId);
}

/** Trimmed forms: null when all are blank, `'partial'` when only some are filled in. */
export function cleanPieceForms(forms: PluralForms): PluralForms | null | 'partial' {
	const clean: PluralForms = {
		one: forms.one.trim(),
		few: forms.few.trim(),
		many: forms.many.trim(),
		fraction: forms.fraction.trim()
	};
	const filled = FORM_KEYS.filter((key) => clean[key].length > 0).length;
	if (filled === 0) return null;
	return filled === FORM_KEYS.length ? clean : 'partial';
}
