// A recipe as a PDF document definition (PROJECT §4.9, D-45). Pure: no DOM, no pdfmake import
// (types only), so it is unit-tested and the PDF library stays out of the initial bundle.
import type { Content, TDocumentDefinitions } from 'pdfmake/interfaces';
import { formatIngredientAmount, formatNumberPl } from '$lib/domain/format';
import { formatServingsNumber, type ScaledServings } from '$lib/domain/scaling';
import type { Ingredient, LiquidUnits, Step } from '$lib/domain/types';
import { t } from '$lib/i18n';

/** One line of the ingredient list; `ingredient` is null for a base slot left out of the selection. */
export type PdfRow = { ingredient: Ingredient | null; label: string };

/** Everything the screen shows, as plain data. The page builds it from the selection state. */
export type PdfModel = {
	title: string;
	description: string | null;
	/** The shown variant: its name, the base-recipe name or the custom-mix name. */
	variant: { name: string; isBase: boolean };
	/** The cover as a JPEG data URL; null when there is none or it could not be loaded. */
	cover: string | null;
	prepMinutes: number | null;
	cookMinutes: number | null;
	servings: ScaledServings | null;
	/** The scaling banner text, when the recipe is scaled. */
	scalingNote: string | null;
	utensils: string[];
	factor: number;
	liquidUnits: LiquidUnits;
	rows: PdfRow[];
	prepSteps: Step[];
	instructionSteps: Step[];
};

const labels = t.variants;
const COVER_FIT: [number, number] = [515, 230];
const FONT_SIZE = 11;
const MAX_SLUG = 60;

/** Lowercase ASCII with dashes; the letter l-stroke has no canonical decomposition, so it is mapped by hand. */
function slug(text: string): string {
	return text
		.toLowerCase()
		.replaceAll('\u0142', 'l')
		.normalize('NFD')
		.replace(/[̀-ͯ]/g, '')
		.replace(/[^a-z0-9]+/g, '-')
		.replace(/^-+|-+$/g, '')
		.slice(0, MAX_SLUG)
		.replace(/-+$/, '');
}

/** The title, plus the variant name unless the base recipe is shown; always ends in `.pdf`. */
export function pdfFileName(model: Pick<PdfModel, 'title' | 'variant'>): string {
	const parts = [slug(model.title) || labels.pdf.fileFallback];
	const variant = model.variant.isBase ? '' : slug(model.variant.name);
	if (variant) parts.push(variant);
	return `${parts.join('-')}.pdf`;
}

function heading(text: string): Content {
	return { text, style: 'h2', headlineLevel: 1 };
}

function ingredientRow(row: PdfRow, o: { factor: number; liquidUnits: LiquidUnits }): Content[] {
	const { ingredient } = row;
	if (!ingredient) {
		return [
			{ text: '' },
			{
				text: [
					{ text: row.label, decoration: 'lineThrough', color: '#555555' },
					{ text: ` (${labels.view.removed})`, color: '#555555' }
				]
			}
		];
	}
	const amount = formatIngredientAmount(ingredient, o.factor, { liquidUnits: o.liquidUnits });
	const amountText = amount
		? `${amount.approximate ? '~' : ''}${amount.text}`
		: labels.view.toTaste;
	const name: Content[] = [{ text: ingredient.product.name }];
	if (ingredient.note) name.push({ text: `, ${ingredient.note}`, color: '#444444' });
	if (ingredient.optional) {
		name.push({ text: ` (${labels.view.optional})`, italics: true, color: '#444444' });
	}
	return [{ text: amountText, bold: true }, { text: name }];
}

/** Numbered steps; text blocks only: no photos and no captions (PROJECT §4.9). */
function steps(list: Step[]): Content[] {
	return list.map((step, n) => {
		const texts = step.blocks.flatMap((b) => (b.type === 'text' ? [b.text] : []));
		const [first = '', ...rest] = texts;
		const stack: Content[] = [
			{ text: [{ text: `${n + 1}. `, bold: true }, first], lineHeight: 1.2 },
			...rest.map<Content>((text) => ({ text, margin: [16, 4, 0, 0], lineHeight: 1.2 }))
		];
		return { stack, margin: [0, 0, 0, 8] };
	});
}

/** The `TDocumentDefinitions` for the recipe exactly as shown. */
export function buildRecipeDocument(model: PdfModel): TDocumentDefinitions {
	const content: Content[] = [{ text: model.title, style: 'title' }];
	content.push({ text: labels.pdf.variant(model.variant.name), style: 'variant' });

	if (model.cover) {
		content.push({
			image: model.cover,
			fit: COVER_FIT,
			alignment: 'center',
			margin: [0, 0, 0, 10]
		});
	}

	const meta: string[] = [];
	if (model.prepMinutes !== null) meta.push(labels.view.prepTime(model.prepMinutes));
	if (model.cookMinutes !== null) meta.push(labels.view.cookTime(model.cookMinutes));
	if (model.servings) {
		const { value, approximate } = model.servings;
		meta.push(`${labels.servings.label} ${approximate ? '~' : ''}${formatServingsNumber(value)}`);
	}
	if (meta.length > 0) content.push({ text: meta.join('   •   '), margin: [0, 0, 0, 4] });
	if (model.utensils.length > 0) {
		content.push({
			text: [{ text: `${labels.view.utensils}: `, bold: true }, model.utensils.join(', ')],
			margin: [0, 0, 0, 4]
		});
	}
	if (model.description) content.push({ text: model.description, margin: [0, 6, 0, 0] });

	content.push(heading(labels.view.ingredients));
	if (model.scalingNote) {
		content.push({ text: model.scalingNote, italics: true, margin: [0, 0, 0, 6] });
	}
	if (model.rows.length > 0) {
		content.push({
			table: {
				widths: [110, '*'],
				body: model.rows.map((r) => ingredientRow(r, model))
			},
			layout: {
				hLineWidth: (i, node) => (i === 0 || i === node.table.body.length ? 0 : 0.5),
				vLineWidth: () => 0,
				hLineColor: () => '#999999',
				paddingTop: () => 3,
				paddingBottom: () => 3,
				paddingLeft: () => 0,
				paddingRight: () => 4
			}
		});
	}

	if (model.prepSteps.length > 0) {
		content.push(heading(labels.view.prep), ...steps(model.prepSteps));
	}
	content.push(heading(labels.view.instructions), ...steps(model.instructionSteps));

	return {
		info: { title: model.title },
		pageSize: 'A4',
		pageMargins: [40, 40, 40, 48],
		defaultStyle: { fontSize: FONT_SIZE, color: '#000000' },
		styles: {
			title: { fontSize: 22, bold: true, margin: [0, 0, 0, 2] },
			variant: { fontSize: 12, italics: true, margin: [0, 0, 0, 10] },
			h2: { fontSize: 15, bold: true, margin: [0, 16, 0, 6] }
		},
		// A heading never ends a page.
		pageBreakBefore: (node, queries) =>
			node.headlineLevel === 1 && queries.getFollowingNodesOnPage().length === 0,
		footer: (page, pages) => ({
			text: `${formatNumberPl(page, 0)} / ${formatNumberPl(pages, 0)}`,
			alignment: 'center',
			fontSize: 9,
			margin: [0, 16, 0, 0]
		}),
		content
	};
}
