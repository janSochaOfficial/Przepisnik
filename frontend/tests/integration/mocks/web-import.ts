// Feature fixtures (W1): a recipe read from a web page (PROJECT §4.8, D-50). No site's content is copied.
import { flour } from './catalog';
import type { Schemas } from './types';

export const pageUrl = 'https://www.przyklad.test/przepisy/placki';

/** One recognised row and one with an unknown product and an amount. */
export const importDraft: Schemas['RecipeImportDraft'] = {
	sourceUrl: pageUrl,
	title: 'Placki ze strony',
	description: 'Opis ze strony.',
	coverImage: null,
	prepMinutes: 10,
	cookMinutes: 20,
	servings: 4,
	tags: ['obiad'],
	ingredients: [
		{
			rawText: '200 g mąki pszennej',
			productName: 'mąki pszennej',
			product: flour,
			quantity: { value: 200, unit: 'g' },
			note: null
		},
		{
			rawText: '1 szklanka mleka',
			productName: 'mleka',
			product: null,
			quantity: { value: 1, unit: 'glass' },
			note: 'ciepłego'
		}
	],
	prepSteps: [],
	instructionSteps: [{ text: 'Wymieszaj.' }, { text: 'Usmaż.' }]
};
