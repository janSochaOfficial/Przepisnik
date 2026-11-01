import AxeBuilder from '@axe-core/playwright';
import { expect, test, type Page } from '@playwright/test';
import { adminMe, adminServer, manyUsers } from './mocks/admin';
import { me } from './mocks/auth';
import { mockApi } from './mocks/index';
import { profileMock } from './mocks/profile';

const WCAG = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa'];

async function expectNoViolations(page: Page) {
	const result = await new AxeBuilder({ page }).withTags(WCAG).analyze();
	const found = result.violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.target.join(' '))}`);
	expect(found).toEqual([]);
}

test.describe('Profil', () => {
	test('an admin sees the title and the button leading to the panel', async ({ page }) => {
		await mockApi(page, adminServer().handlers);

		await page.goto('/profil');
		await expect(page.getByText('Administrator', { exact: true })).toBeVisible();
		await page.getByRole('link', { name: 'Panel administratora' }).click();

		await expect(page).toHaveURL(/\/admin$/);
		await expect(
			page.getByRole('heading', { level: 1, name: 'Panel administratora' })
		).toBeVisible();
	});

	test('anyone else sees neither', async ({ page }) => {
		await mockApi(page, profileMock(me).handlers);

		await page.goto('/profil');
		await expect(page.getByRole('button', { name: 'Wyloguj się' })).toBeVisible();

		await expect(page.getByText('Administrator', { exact: true })).toHaveCount(0);
		await expect(page.getByRole('link', { name: 'Panel administratora' })).toHaveCount(0);
	});
});

test('/admin is the not-found page for a non-admin, and asks the API nothing about it', async ({
	page
}) => {
	const api = await mockApi(page, profileMock(me).handlers);

	await page.goto('/admin?tab=units');

	await expect(page.getByText('Nie znaleziono.')).toBeVisible();
	await expect(page.getByRole('tab')).toHaveCount(0);
	expect(api.calls.filter((c) => c.key.includes('/admin'))).toEqual([]);
});

test.describe('Użytkownicy', () => {
	test('promoting asks first, names the user and updates the row in place', async ({ page }) => {
		const server = adminServer();
		const api = await mockApi(page, server.handlers);
		await page.goto('/admin');

		const row = page.getByTestId('admin-user').filter({ hasText: 'zosia' });
		await row.getByRole('button', { name: 'Nadaj uprawnienia administratora: zosia' }).click();
		const dialog = page.getByRole('alertdialog');
		await expect(dialog).toContainText('zosia');
		await dialog.getByRole('button', { name: 'Anuluj' }).click();
		expect(server.state.users.find((u) => u.nickname === 'zosia')?.isAdmin).toBe(false);

		await row.getByRole('button', { name: 'Nadaj uprawnienia administratora: zosia' }).click();
		await page
			.getByRole('alertdialog')
			.getByRole('button', { name: 'Nadaj uprawnienia administratora' })
			.click();

		await expect(row.getByText('Administrator', { exact: true })).toBeVisible();
		await expect(row.getByRole('button')).toHaveCount(0);
		expect(server.state.users.find((u) => u.nickname === 'zosia')?.isAdmin).toBe(true);
		expect(api.calls.filter((c) => c.key === 'GET /admin/users')).toHaveLength(1);
	});

	test('has no revoke control and shows no email', async ({ page }) => {
		await mockApi(page, adminServer().handlers);
		await page.goto('/admin');

		const boss = page.getByTestId('admin-user').filter({ hasText: 'szef' });
		await expect(boss.getByText('Administrator', { exact: true })).toBeVisible();
		await expect(boss.getByRole('button')).toHaveCount(0);
		await expect(page.locator('main')).not.toContainText('@');
	});

	test('search is debounced and paging walks through the pages', async ({ page }) => {
		const api = await mockApi(page, adminServer(manyUsers(25)).handlers);
		await page.goto('/admin');

		await expect(page.getByText('Strona 1 z 2')).toBeVisible();
		await page.getByRole('button', { name: 'Następna' }).click();
		await expect(page.getByText('Strona 2 z 2')).toBeVisible();
		await expect(page.getByTestId('admin-user')).toHaveCount(8);

		const before = api.calls.length;
		await page.getByRole('searchbox', { name: 'Szukaj po pseudonimie' }).pressSequentially('zos');
		await expect(page.getByTestId('admin-user')).toHaveCount(1);
		expect(api.calls.slice(before).filter((c) => c.key === 'GET /admin/users')).toHaveLength(1);
	});
});

test.describe('Produkty', () => {
	const openEdit = async (page: Page, name: string) => {
		await page.goto('/admin?tab=products');
		await page.getByRole('button', { name: `Edytuj produkt: ${name}` }).click();
		return page.getByRole('dialog');
	};

	test('editing verifies the product and keeps every other field', async ({ page }) => {
		const server = adminServer();
		const api = await mockApi(page, server.handlers);
		const dialog = await openEdit(page, 'pomidorki');
		await expect(page.getByTestId('admin-product').filter({ hasText: 'pomidorki' })).toContainText(
			'dodany przez użytkownika'
		);

		await dialog.getByRole('textbox', { name: 'Nazwa produktu' }).fill('pomidorki koktajlowe');
		await dialog.getByRole('textbox', { name: 'Jedna (1)' }).fill('pomidorek');
		await dialog.getByRole('button', { name: 'Zapisz' }).click();
		await expect(dialog.getByRole('textbox', { name: 'Wiele (5)' })).toHaveAttribute(
			'aria-invalid',
			'true'
		);

		await dialog.getByRole('textbox', { name: 'Jedna (1)' }).fill('');
		await dialog.getByRole('button', { name: 'Zapisz' }).click();

		const row = page.getByTestId('admin-product').filter({ hasText: 'pomidorki koktajlowe' });
		await expect(row).toContainText('zweryfikowany');
		expect(api.calls.find((c) => c.key.startsWith('PUT /admin/products'))?.json).toEqual({
			name: 'pomidorki koktajlowe',
			category: 'other',
			measureKind: 'mass',
			displayClass: 'weight',
			hasSizes: false,
			allowHalf: false,
			gramsPerMl: null,
			gramsPerPiece: null,
			defaultPackageAmount: null,
			pieceForms: null
		});
	});

	test('a duplicate name and a measure kind in use are explained', async ({ page }) => {
		await mockApi(page, adminServer().handlers);
		const dialog = await openEdit(page, 'pomidorki');

		await dialog.getByRole('textbox', { name: 'Nazwa produktu' }).fill('mleko');
		await dialog.getByRole('button', { name: 'Zapisz' }).click();
		await expect(dialog.getByText('Taki produkt już istnieje.')).toBeVisible();

		await dialog.getByRole('textbox', { name: 'Nazwa produktu' }).fill('pomidorki');
		await dialog.getByRole('combobox', { name: 'Jak mierzymy produkt' }).click();
		await page.getByRole('option', { name: 'Sztuki' }).click();
		await dialog.getByRole('button', { name: 'Zapisz' }).click();
		await expect(dialog.getByText('Produkt jest już używany')).toBeVisible();
	});

	const pickTarget = async (page: Page, source: string, query: string) => {
		await page.goto('/admin?tab=products');
		await page.getByRole('button', { name: `Scal produkt: ${source}` }).click();
		const dialog = page.getByRole('dialog');
		await dialog.getByRole('combobox', { name: 'Scal z produktem' }).fill(query);
		return dialog;
	};

	test('merging leaves out the source and confirms naming both', async ({ page }) => {
		const server = adminServer();
		const api = await mockApi(page, server.handlers);
		const dialog = await pickTarget(page, 'pomidorki', 'pomidor');

		await expect(page.getByRole('option', { name: /pomidory/ })).toBeVisible();
		await expect(page.getByRole('option', { name: /pomidorki/ })).toHaveCount(0);
		await page.getByRole('option', { name: /pomidory/ }).click();
		await dialog.getByRole('button', { name: 'Scal', exact: true }).click();

		const confirm = page.getByRole('alertdialog');
		await expect(confirm).toContainText('pomidorki');
		await expect(confirm).toContainText('pomidory');
		await confirm.getByRole('button', { name: 'Scal produkty' }).click();

		await expect(page.getByTestId('admin-product').filter({ hasText: 'pomidorki' })).toHaveCount(0);
		expect(api.calls.find((c) => c.key.endsWith('/merge'))?.json).toEqual({
			targetId: server.state.products.find((p) => p.name === 'pomidory')?.id
		});
	});

	test('an incompatible merge is explained in the dialog', async ({ page }) => {
		await mockApi(page, adminServer().handlers);
		const dialog = await pickTarget(page, 'pomidorki', 'mleko');

		await page.getByRole('option', { name: /mleko/ }).click();
		await dialog.getByRole('button', { name: 'Scal', exact: true }).click();
		await page.getByRole('alertdialog').getByRole('button', { name: 'Scal produkty' }).click();

		await expect(
			dialog.getByText('Nie można scalić produktów mierzonych w różny sposób.')
		).toBeVisible();
	});
});

test.describe('Jednostki', () => {
	const openEdit = async (page: Page, name: string) => {
		await page.goto('/admin?tab=units');
		await page.getByRole('button', { name: `Edytuj jednostkę: ${name}` }).click();
		return page.getByRole('dialog');
	};

	test('lists both scopes; editing shows the scope read-only and keeps it', async ({ page }) => {
		const server = adminServer();
		const api = await mockApi(page, server.handlers);
		await page.goto('/admin?tab=units');
		await expect(page.getByTestId('admin-unit').filter({ hasText: 'filiżanka' })).toContainText(
			'Dla każdego produktu'
		);

		const dialog = await openEdit(page, 'puszka');
		await expect(dialog.getByTestId('unit-scope')).toHaveText('Dla produktu: pomidory');
		await dialog.getByRole('textbox', { name: 'Nazwa' }).fill('puszeczka');
		await dialog.getByRole('button', { name: 'Zapisz' }).click();

		await expect(page.getByTestId('admin-unit').filter({ hasText: 'puszeczka' })).toBeVisible();
		const body = api.calls.find((c) => c.key.startsWith('PUT /admin/units'))?.json;
		expect(body).toMatchObject({
			name: 'puszeczka',
			productId: server.state.units[0]?.productId,
			equals: { value: 400, unit: 'g' }
		});
	});

	test('unit.in_use and a duplicate name are shown clearly', async ({ page }) => {
		const server = adminServer();
		server.state.inUse.add(server.state.units[0]?.id ?? '');
		await mockApi(page, server.handlers);
		const dialog = await openEdit(page, 'puszka');

		await dialog.getByRole('textbox', { name: 'Ilość' }).fill('500');
		await dialog.getByRole('button', { name: 'Zapisz' }).click();
		await expect(dialog.getByText('Jednostka jest używana')).toBeVisible();

		await dialog.getByRole('textbox', { name: 'Ilość' }).fill('400');
		await dialog.getByRole('textbox', { name: 'Nazwa' }).fill('filiżanka');
		await dialog.getByRole('button', { name: 'Zapisz' }).click();
		await expect(dialog.getByText('W tym zakresie jest już jednostka o tej nazwie.')).toBeVisible();
	});
});

test('the tabs follow ?tab= and keep working at 360 px', async ({ page }) => {
	await page.setViewportSize({ width: 360, height: 700 });
	await mockApi(page, adminServer().handlers);

	await page.goto('/admin?tab=units');
	await expect(page.getByRole('tab', { name: 'Jednostki' })).toHaveAttribute(
		'aria-selected',
		'true'
	);
	await expect(page.getByTestId('admin-unit').first()).toBeVisible();

	for (const [tab, url, testId] of [
		['Produkty', /\/admin\?tab=products$/, 'admin-product'],
		['Użytkownicy', /\/admin$/, 'admin-user']
	] as const) {
		await page.getByRole('tab', { name: tab }).click();
		await expect(page).toHaveURL(url);
		await expect(page.getByTestId(testId).first()).toBeVisible();
		const overflow = await page.evaluate(
			() => document.documentElement.scrollWidth > document.documentElement.clientWidth
		);
		expect(overflow).toBe(false);
	}
});

for (const colorScheme of ['light', 'dark'] as const) {
	for (const [tab, testId] of [
		['users', 'admin-user'],
		['products', 'admin-product'],
		['units', 'admin-unit']
	] as const) {
		test(`the ${tab} tab has no axe violations (${colorScheme})`, async ({ page }) => {
			await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
			await mockApi(page, adminServer().handlers);

			await page.goto(`/admin?tab=${tab}`);
			await expect(page.getByTestId(testId).first()).toBeVisible();

			await expectNoViolations(page);
		});
	}

	test(`Profil of an admin has no axe violations (${colorScheme})`, async ({ page }) => {
		await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
		await mockApi(page, adminServer().handlers);

		await page.goto('/profil');
		await expect(page.getByRole('link', { name: 'Panel administratora' })).toBeVisible();
		expect(adminMe.isAdmin).toBe(true);

		await expectNoViolations(page);
	});
}
