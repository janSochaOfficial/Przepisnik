import AxeBuilder from '@axe-core/playwright';
import { expect, test, type Download, type Page } from '@playwright/test';
import { signedIn } from './mocks/auth';
import { catalogHandlers } from './mocks/catalog';
import { mockApi, type MockHandlers } from './mocks/index';
import { recipeId, recipesHandlers } from './mocks/recipes';
import type { Schemas } from './mocks/types';
import { baseRecipe, resolved, variantA, variantsHandlers } from './mocks/variants';

// Recipe PDF download (P2, PROJECT §4.9, D-45).
const PANGRAM = 'Zażółć gęślą jaźń ĄĆĘŁŃÓŚŹŻ';
const COVER_ID = '00000000-0000-7000-8000-0000000c0001';
const STEP_IMAGE_ID = '00000000-0000-7000-8000-0000000c0002';
// A 1x1 WebP: the server serves covers as WebP, which PDF libraries can't embed directly.
const WEBP = Buffer.from('UklGRhoAAABXRUJQVlA4TA0AAAAvAAAAEAcQERGIiP4HAA==', 'base64');

const cover = (): Schemas['ImageInfo'] => ({
	id: COVER_ID,
	url: `/api/v1/images/${COVER_ID}`,
	thumbnailUrl: `/api/v1/images/${COVER_ID}?size=thumb`,
	width: 1,
	height: 1
});
const photoStep = (text: string): Schemas['Step'] => ({
	id: '00000000-0000-7000-8000-0000000a0099',
	blocks: [
		{ type: 'text', text },
		{ type: 'image', imageId: STEP_IMAGE_ID, caption: 'Podpis zdjęcia kroku' }
	]
});

function handlers(withCover: boolean): MockHandlers {
	const recipe = baseRecipe({
		servings: 4,
		description: 'Opis dla Żółwia',
		coverImage: withCover ? cover() : null,
		instructionSteps: [photoStep(`Krok bazowy. ${PANGRAM}`)]
	});
	const variant = resolved[variantA];
	return {
		...signedIn,
		...catalogHandlers,
		...recipesHandlers,
		...variantsHandlers,
		'GET /recipes/:id': { body: recipe },
		'GET /variants/:id/resolved': {
			body: {
				...(variant as Schemas['ResolvedRecipe']),
				coverImage: withCover ? cover() : null,
				servings: 4,
				instructionSteps: [photoStep(`Krok wariantu. ${PANGRAM}`)]
			}
		}
	};
}

type Images = 'webp' | 'fail';
async function serveImages(page: Page, mode: Images) {
	// Registered after mockApi, so it wins over the catch-all `/api/v1/**` route.
	await page.route('**/api/v1/images/**', (route) =>
		mode === 'webp'
			? route.fulfill({ status: 200, contentType: 'image/webp', body: WEBP })
			: route.fulfill({ status: 500, body: 'no' })
	);
}

async function open(page: Page, withCover: boolean, images: Images = 'webp', query = '') {
	await mockApi(page, handlers(withCover));
	await serveImages(page, images);
	await page.goto(`/przepisy/${recipeId}${query}`);
	await expect(page.getByRole('heading', { level: 1, name: 'Gulasz z kurczaka' })).toBeVisible();
}

async function pdfOf(download: Download) {
	const stream = await download.createReadStream();
	const chunks: Buffer[] = [];
	for await (const chunk of stream) chunks.push(chunk as Buffer);
	const bytes = Buffer.concat(chunks);
	const pdfjs = await import('pdfjs-dist/legacy/build/pdf.mjs');
	const doc = await pdfjs.getDocument({ data: new Uint8Array(bytes), verbosity: 0 }).promise;
	let text = '';
	let images = 0;
	for (let n = 1; n <= doc.numPages; n++) {
		const page = await doc.getPage(n);
		const content = await page.getTextContent();
		text += content.items.map((i) => ('str' in i ? i.str : '')).join(' ') + '\n';
		const ops = await page.getOperatorList();
		const imageOps = [pdfjs.OPS.paintImageXObject, pdfjs.OPS.paintInlineImageXObject];
		images += ops.fnArray.filter((fn) => imageOps.includes(fn)).length;
	}
	return { bytes, text: text.replace(/\s+/g, ' '), images };
}

async function download(page: Page) {
	await page.getByRole('button', { name: 'Więcej działań' }).click();
	const pending = page.waitForEvent('download');
	await page.getByRole('button', { name: 'Pobierz PDF' }).click();
	return pending;
}

test('downloads the shown variant, scaled, as a real PDF with Polish text', async ({ page }) => {
	await open(page, true, 'webp', `?wariant=${variantA}`);
	await page.getByRole('button', { name: 'Więcej porcji' }).click();
	await page.getByRole('button', { name: 'Więcej porcji' }).click();
	await expect(page.getByRole('status').filter({ hasText: 'Przeliczono' })).toBeVisible();
	// tofu: 400 g x 1,5 on the screen
	await expect(
		page
			.getByRole('list', { name: 'Lista składników' })
			.getByRole('button', { name: /^600 g tofu/ })
	).toBeVisible();

	const file = await download(page);
	expect(file.suggestedFilename()).toBe('gulasz-z-kurczaka-wersja-wege.pdf');
	const pdf = await pdfOf(file);
	expect(pdf.bytes.subarray(0, 5).toString('latin1')).toBe('%PDF-');
	expect(pdf.text).toContain('Wariant: Wersja wege');
	expect(pdf.text).toContain('Przeliczono ×1,5 według: 6 porcji');
	expect(pdf.text).toContain('600 g');
	expect(pdf.text).toContain('tofu');
	expect(pdf.text).toContain('Porcje: 6');
	expect(pdf.text).toContain(PANGRAM);
	expect(pdf.text).toContain('Opis dla Żółwia');
	expect(pdf.text).toContain('1 ½ szklanki');
	expect(pdf.text).not.toContain('Podpis zdjęcia kroku');
	// Only the cover is embedded, although the step has a photo too.
	expect(pdf.images).toBe(1);
	// The menu closed and a second download works.
	await expect(page.getByRole('button', { name: 'Pobierz PDF' })).toHaveCount(0);
});

test('the base recipe is named "Przepis podstawowy" and has no variant in the file name', async ({
	page
}) => {
	await open(page, true);
	const file = await download(page);
	expect(file.suggestedFilename()).toBe('gulasz-z-kurczaka.pdf');
	const pdf = await pdfOf(file);
	expect(pdf.text).toContain('Wariant: Przepis podstawowy');
	expect(pdf.text).not.toContain('Przeliczono');
	expect(pdf.images).toBe(1);
});

test('a cover that fails to load still yields a PDF without it', async ({ page }) => {
	await open(page, true, 'fail');
	const pdf = await pdfOf(await download(page));
	expect(pdf.text).toContain('Gulasz z kurczaka');
	expect(pdf.images).toBe(0);
});

test('a recipe without a cover has no image, even with step photos', async ({ page }) => {
	await open(page, false);
	const pdf = await pdfOf(await download(page));
	expect(pdf.text).toContain(PANGRAM);
	expect(pdf.images).toBe(0);
});

for (const colorScheme of ['light', 'dark'] as const) {
	test(`the open menu with "Pobierz PDF" passes axe (${colorScheme})`, async ({ page }) => {
		await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
		await open(page, true);
		await page.getByRole('button', { name: 'Więcej działań' }).click();
		await expect(page.getByRole('button', { name: 'Pobierz PDF' })).toBeVisible();
		expect((await new AxeBuilder({ page }).analyze()).violations).toEqual([]);
	});
}

test('the PDF library loads only on first use', async ({ page }) => {
	const scripts: { url: string; size: number }[] = [];
	page.on('response', async (response) => {
		if (!/\.js(\?|$)/.test(response.url())) return;
		scripts.push({
			url: response.url(),
			size: (await response.body().catch(() => Buffer.alloc(0))).length
		});
	});
	await open(page, true);
	await page.waitForLoadState('networkidle');
	const BIG = 400_000;
	expect(scripts.filter((s) => s.size > BIG)).toEqual([]);
	await pdfOf(await download(page));
	expect(scripts.filter((s) => s.size > BIG).length).toBeGreaterThan(0);
});
