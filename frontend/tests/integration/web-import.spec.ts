import AxeBuilder from '@axe-core/playwright';
import { expect, test, type Page } from '@playwright/test';
import { signedIn } from './mocks/auth';
import { catalogHandlers, milk } from './mocks/catalog';
import { mockApi, problem, type MockHandlers } from './mocks/index';
import { detail, newRecipeId, recipesHandlers, sampleExport } from './mocks/recipes';
import { importMatches, transferHandlers } from './mocks/transfer';
import { variantsHandlers } from './mocks/variants';
import { importDraft, pageUrl } from './mocks/web-import';

// Importing from another website (PROJECT §4.8, D-50). The transfer handlers come first, so
// `GET /recipes/:id` does not answer the matches route; `POST /recipes/import-url` has no parameter.
const base: MockHandlers = {
	...transferHandlers(),
	...signedIn,
	...catalogHandlers,
	...recipesHandlers,
	...variantsHandlers
};

const RULE = 'Przepis zaimportowany ze strony pozostaje prywatny, dopóki go nie edytujesz.';

function importDialog(page: Page) {
	return page.getByRole('dialog', { name: 'Importuj przepis' });
}

async function openPageTab(page: Page) {
	await page.goto('/przepisy?import=1');
	const dialog = importDialog(page);
	await dialog.getByRole('tab', { name: 'Ze strony' }).click();
	return dialog;
}

async function submitAddress(page: Page, url = pageUrl) {
	const dialog = await openPageTab(page);
	await dialog.getByLabel('Adres strony z przepisem').fill(url);
	await dialog.getByRole('button', { name: 'Pobierz przepis' }).click();
}

const locked = detail({
	id: newRecipeId,
	title: importDraft.title,
	sourceUrl: pageUrl,
	importLocked: true
});
const unlocked = { ...locked, importLocked: false, version: locked.version + 1 };

async function openVisibility(page: Page) {
	await page.getByRole('button', { name: 'Więcej działań' }).click();
	await page
		.getByRole('dialog', { name: 'Działania' })
		.getByRole('button', { name: 'Zmień widoczność' })
		.click();
	return page.getByRole('dialog', { name: 'Zmień widoczność' });
}

test('address → prefilled editor → resolve a product → save → source and lock → edit unlocks', async ({
	page
}) => {
	let current = locked;
	const api = await mockApi(page, {
		...base,
		'POST /recipes/import-url': { body: importDraft },
		'POST /recipes': { status: 201, body: locked },
		'GET /recipes/:id': () => ({ body: current }),
		'PUT /recipes/:id': () => {
			current = unlocked;
			return { body: current };
		},
		'PUT /recipes/:id/visibility': { body: { ...unlocked, visibility: 'fridges' } }
	});

	await submitAddress(page);

	// The draft is in the editor; nothing has been saved.
	await expect(page).toHaveURL(/\/przepisy\/nowy$/);
	await expect(page.getByLabel('Tytuł')).toHaveValue('Placki ze strony');
	await expect(page.getByLabel('Czas przygotowania')).toHaveValue('10');
	await expect(page.getByText('Przepis ze strony przyklad.test.')).toBeVisible();
	expect(api.calls.some((c) => c.key === 'POST /recipes')).toBe(false);

	// Visibility is locked to Prywatny, with the reason.
	const visibility = page.getByRole('group', { name: 'Widoczność' });
	await expect(visibility.getByRole('radio', { name: /Prywatny/ })).toBeChecked();
	await expect(visibility.getByRole('radio', { name: /Publiczny/ })).toBeDisabled();
	await expect(visibility.getByText(RULE)).toBeVisible();

	// A recognised row is complete; an unknown one shows its line and has its name in the product field.
	const first = page.getByRole('listitem', { name: 'Składnik 1' });
	await expect(first.getByLabel('Produkt')).toHaveValue('mąka pszenna');
	await expect(first.getByText('Na stronie:')).toBeHidden();
	const second = page.getByRole('listitem', { name: 'Składnik 2' });
	await expect(second.getByText('Na stronie: „1 szklanka mleka”')).toBeVisible();
	await expect(second.getByLabel('Produkt')).toHaveValue('mleka');
	await expect(second.getByLabel('Ilość')).toHaveValue('1');

	// Normal validation: the unresolved row blocks saving.
	await page.getByRole('button', { name: 'Zapisz' }).click();
	await expect(second.getByText('Wybierz produkt.')).toBeVisible();
	expect(api.calls.some((c) => c.key === 'POST /recipes')).toBe(false);

	await second.getByLabel('Produkt').fill('mleko');
	await page.getByRole('option', { name: /mleko/ }).click();
	await page.getByRole('button', { name: 'Zapisz' }).click();

	await expect(page).toHaveURL(new RegExp(`/przepisy/${newRecipeId}$`));
	const posted = api.calls.find((c) => c.key === 'POST /recipes')?.json as {
		sourceUrl: string;
		visibility: string;
		ingredients: { productId: string; quantity: unknown; note: string }[];
	};
	expect(posted.sourceUrl).toBe(pageUrl);
	expect(posted.visibility).toBe('private');
	expect(posted.ingredients[1]).toMatchObject({
		productId: milk.id,
		quantity: { value: 1, unit: 'glass' },
		note: 'ciepłego'
	});

	// The recipe view links the source and explains the lock instead of offering options.
	const link = page.getByRole('link', { name: 'Źródło: przyklad.test' });
	await expect(link).toHaveAttribute('href', pageUrl);
	await expect(link).toHaveAttribute('target', '_blank');
	await expect(link).toHaveAttribute('rel', 'noopener noreferrer nofollow');

	const dialog = await openVisibility(page);
	await expect(dialog.getByText(RULE)).toBeVisible();
	await expect(dialog.getByRole('radio')).toHaveCount(0);
	await dialog.getByRole('button', { name: 'Anuluj' }).click();

	// A real edit: back on the view, visibility works, and the source stays.
	await page.goto(`/przepisy/${newRecipeId}/edytuj`);
	await page.getByLabel('Tytuł').fill('Placki poprawione');
	await page.getByRole('button', { name: 'Zapisz' }).click();
	await expect(page).toHaveURL(new RegExp(`/przepisy/${newRecipeId}$`));
	await expect(page.getByRole('link', { name: 'Źródło: przyklad.test' })).toBeVisible();

	const reopened = await openVisibility(page);
	await expect(reopened.getByText(RULE)).toBeHidden();
	await reopened.getByRole('radio', { name: /Moje lodówki/ }).check();
	await reopened.getByRole('button', { name: 'Zmień widoczność' }).click();
	await expect(reopened).toBeHidden();
	expect(api.calls.some((c) => c.key.endsWith('/visibility'))).toBe(true);
});

test('reloading the editor loses the draft and shows an empty form', async ({ page }) => {
	await mockApi(page, { ...base, 'POST /recipes/import-url': { body: importDraft } });
	await submitAddress(page);
	await expect(page.getByLabel('Tytuł')).toHaveValue('Placki ze strony');

	await page.reload();

	await expect(page.getByLabel('Tytuł')).toHaveValue('');
	await expect(page.getByText('Przepis ze strony')).toBeHidden();
	await expect(
		page.getByRole('group', { name: 'Widoczność' }).getByRole('radio', { name: /Publiczny/ })
	).toBeEnabled();
});

test('leaving the prefilled product field asks whether to add it (PROJECT §4.2)', async ({
	page
}) => {
	await mockApi(page, { ...base, 'POST /recipes/import-url': { body: importDraft } });
	await submitAddress(page);

	const field = page.getByRole('listitem', { name: 'Składnik 2' }).getByLabel('Produkt');
	await field.focus();
	await field.press('Tab');

	await expect(page.getByRole('alertdialog')).toContainText('„mleka” nie ma w bazie produktów');
});

test.describe('errors', () => {
	const cases: [string, number, string][] = [
		['import_url.invalid', 400, 'Tego adresu nie można użyć.'],
		['import_url.fetch_failed', 422, 'Nie udało się pobrać tej strony.'],
		['import_url.no_recipe', 422, 'Na tej stronie nie ma danych przepisu'],
		['import_url.too_large', 413, 'Ta strona jest za duża']
	];
	for (const [code, status, message] of cases) {
		test(`${code} shows its message and keeps the dialog open`, async ({ page }) => {
			await mockApi(page, { ...base, 'POST /recipes/import-url': problem(status, code) });

			await submitAddress(page);

			const dialog = importDialog(page);
			await expect(dialog.getByRole('alert')).toContainText(message);
			await expect(dialog.getByLabel('Adres strony z przepisem')).toHaveValue(pageUrl);
			await expect(page).toHaveURL(/\/przepisy/);
		});
	}

	test('the button stays off until there is an address', async ({ page }) => {
		await mockApi(page, base);
		const dialog = await openPageTab(page);
		await expect(dialog.getByRole('button', { name: 'Pobierz przepis' })).toBeDisabled();
	});
});

test('a source that is not http(s) never becomes a link', async ({ page }) => {
	await mockApi(page, {
		...base,
		'GET /recipes/:id': { body: { ...locked, sourceUrl: 'javascript:alert(1)' } }
	});
	await page.goto(`/przepisy/${newRecipeId}`);
	await expect(page.getByRole('heading', { level: 1, name: importDraft.title })).toBeVisible();
	await expect(page.getByRole('link', { name: /Źródło/ })).toHaveCount(0);
});

test('an ordinary recipe shows no source', async ({ page }) => {
	await mockApi(page, base);
	await page.goto(`/przepisy/${newRecipeId}`);
	await expect(page.getByRole('heading', { level: 1, name: 'Gulasz z kurczaka' })).toBeVisible();
	await expect(page.getByRole('link', { name: /Źródło/ })).toHaveCount(0);
});

test.describe('a locked file', () => {
	const lockedFile = {
		...sampleExport,
		recipe: { ...sampleExport.recipe, sourceUrl: pageUrl, importLocked: true }
	};

	async function pick(page: Page, content: unknown) {
		await page.goto('/przepisy?import=1');
		const dialog = importDialog(page);
		await dialog.getByLabel('Plik z przepisem').setInputFiles({
			name: 'export.json',
			mimeType: 'application/json',
			buffer: Buffer.from(JSON.stringify(content))
		});
		await dialog.getByRole('button', { name: 'Importuj' }).click();
		return page.getByRole('dialog', { name: 'Ten przepis już istnieje' });
	}

	test('offers only a new recipe when the title already exists', async ({ page }) => {
		const api = await mockApi(page, {
			...base,
			'POST /recipes/import': { status: 201, body: locked }
		});

		const choice = await pick(page, lockedFile);

		await expect(choice.getByText('Można go zaimportować tylko jako nowy przepis.')).toBeVisible();
		await expect(choice.getByRole('button', { name: 'Dodaj jako wariant' })).toHaveCount(0);
		await choice.getByRole('button', { name: 'Importuj jako nowy przepis' }).click();

		await expect(page).toHaveURL(new RegExp(`/przepisy/${newRecipeId}$`));
		expect(api.calls.some((c) => c.key.includes('/variants/import'))).toBe(false);
	});

	test('an unlocked file with a source still offers variants', async ({ page }) => {
		await mockApi(page, base);
		const choice = await pick(page, {
			...sampleExport,
			recipe: { ...sampleExport.recipe, sourceUrl: pageUrl }
		});
		await expect(choice.getByRole('button', { name: 'Dodaj jako wariant' })).toHaveCount(
			importMatches.length
		);
	});
});

test.describe('accessibility', () => {
	for (const colorScheme of ['light', 'dark'] as const) {
		const scan = async (page: Page) => {
			await page.evaluate(() => document.fonts.ready);
			const result = await new AxeBuilder({ page })
				.withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa'])
				.analyze();
			expect(
				result.violations.map((v) => ({ id: v.id, nodes: v.nodes.map((n) => n.html) }))
			).toEqual([]);
		};

		test(`the page tab, the import editor and the lock explanation pass axe (${colorScheme})`, async ({
			page
		}) => {
			await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
			await mockApi(page, {
				...base,
				'POST /recipes/import-url': { body: importDraft },
				'GET /recipes/:id': { body: locked }
			});

			const dialog = await openPageTab(page);
			await expect(dialog.getByLabel('Adres strony z przepisem')).toBeVisible();
			await scan(page);

			await dialog.getByLabel('Adres strony z przepisem').fill(pageUrl);
			await dialog.getByRole('button', { name: 'Pobierz przepis' }).click();
			await expect(page.getByLabel('Tytuł')).toHaveValue('Placki ze strony');
			await scan(page);

			await page.goto(`/przepisy/${newRecipeId}`);
			const visibility = await openVisibility(page);
			await expect(visibility.getByText(RULE)).toBeVisible();
			await scan(page);
		});
	}
});
