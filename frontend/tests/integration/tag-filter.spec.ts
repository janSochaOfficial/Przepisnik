import AxeBuilder from '@axe-core/playwright';
import { expect, test, type Page, type TestInfo } from '@playwright/test';
import { signedIn } from './mocks/auth';
import { catalogHandlers } from './mocks/catalog';
import { mockApi, type MockHandlers } from './mocks/index';
import { recipesHandlers } from './mocks/recipes';
import type { Schemas } from './mocks/types';

// Many tags, so the filter wraps to more rows than either limit on both projects (PROJECT §3.1, D-44).
const tagCount = 60;
const tagAt = (index: number): Schemas['TagRef'] => ({
	id: `00000000-0000-7000-8000-${String(index + 1).padStart(12, '0')}`,
	name: `tag ${String(index + 1).padStart(2, '0')}`,
	isSystem: false
});
const manyTags = Array.from({ length: tagCount }, (_, index) => tagAt(index));

const base: MockHandlers = {
	...signedIn,
	...catalogHandlers,
	...recipesHandlers,
	'GET /tags': { body: manyTags }
};

const filter = '#tag-filter';
const toggle = (page: Page) => page.getByRole('button', { name: /^Pokaż (więcej|mniej)$/ });

/** Rows that hold at least one chip the filter still shows (not inert). */
const shownRows = (page: Page) =>
	page.locator(`${filter} > span:not([inert])`).evaluateAll((spans) => {
		return new Set(spans.map((span) => Math.round(span.getBoundingClientRect().top))).size;
	});

/** Rows in the whole filter, shown or not. */
const allRows = (page: Page) =>
	page.locator(`${filter} > span`).evaluateAll((spans) => {
		return new Set(spans.map((span) => Math.round(span.getBoundingClientRect().top))).size;
	});

/** Collapsed rows: 2 on mobile, 1 on desktop. Each press adds 4 / 2. */
function rowsFor(info: TestInfo) {
	const mobile = info.project.name === 'mobile';
	return { base: mobile ? 2 : 1, step: mobile ? 4 : 2 };
}

test.describe('the tag filter on Przepisy', () => {
	test('is collapsed to 2 rows on mobile and 1 on desktop', async ({ page }, info) => {
		await mockApi(page, base);
		await page.goto('/przepisy');
		await expect(page.getByRole('group', { name: 'Filtruj po tagach' })).toBeVisible();
		await expect.poll(() => shownRows(page)).toBe(rowsFor(info).base);
		await expect(toggle(page)).toHaveText('Pokaż więcej');
		await expect(toggle(page)).toHaveAttribute('aria-expanded', 'false');
	});

	test('Pokaż więcej adds 4 rows on mobile and 2 on desktop', async ({ page }, info) => {
		const { base: start, step } = rowsFor(info);
		await mockApi(page, base);
		await page.goto('/przepisy');
		await expect.poll(() => shownRows(page)).toBe(start);

		await toggle(page).click();
		await expect.poll(() => shownRows(page)).toBe(start + step);
		await expect(toggle(page)).toHaveAttribute('aria-expanded', 'true');
	});

	test('Pokaż mniej appears when everything is shown and restores the start', async ({
		page
	}, info) => {
		const { base: start } = rowsFor(info);
		await mockApi(page, base);
		await page.goto('/przepisy');
		await expect.poll(() => shownRows(page)).toBe(start);

		for (let press = 0; press < 20; press += 1) {
			if ((await toggle(page).innerText()).trim() === 'Pokaż mniej') break;
			await toggle(page).click();
		}
		await expect(toggle(page)).toHaveText('Pokaż mniej');
		await expect.poll(() => shownRows(page)).toBe(await allRows(page));

		await toggle(page).click();
		await expect.poll(() => shownRows(page)).toBe(start);
		await expect(toggle(page)).toHaveText('Pokaż więcej');
	});

	test('shows no button when every tag fits in the collapsed rows', async ({ page }) => {
		await mockApi(page, { ...base, 'GET /tags': { body: manyTags.slice(0, 3) } });
		await page.goto('/przepisy');
		await expect(page.getByRole('button', { name: 'tag 01' })).toBeVisible();
		await expect(toggle(page)).toHaveCount(0);
	});

	test('a selected tag from ?tags= that would be hidden moves to the front', async ({ page }) => {
		const hiddenTag = tagAt(40);
		await mockApi(page, base);
		await page.goto(`/przepisy?tags=${hiddenTag.id}`);

		const first = page.locator(`${filter} > span`).first();
		await expect(first).toHaveText(hiddenTag.name);
		await expect(first.getByRole('button', { name: hiddenTag.name })).toHaveAttribute(
			'aria-pressed',
			'true'
		);
		await expect(page.locator(`${filter} > span:not([inert])`).first()).toHaveText(hiddenTag.name);
	});

	test('chips past the limit cannot take focus', async ({ page }) => {
		await mockApi(page, base);
		await page.goto('/przepisy');
		await expect.poll(() => shownRows(page)).toBeGreaterThan(0);

		const hidden = page.locator(`${filter} > span[inert] button`).first();
		await expect(hidden).toBeAttached();
		const focused = await hidden.evaluate((el) => {
			(el as HTMLElement).focus();
			return document.activeElement === el;
		});
		expect(focused).toBe(false);
	});

	test('toggling a chip does not reorder the chips', async ({ page }, info) => {
		await mockApi(page, base);
		await page.goto('/przepisy');
		await expect.poll(() => shownRows(page)).toBe(rowsFor(info).base);
		const before = await page.locator(`${filter} > span button`).allTextContents();

		await page.getByRole('button', { name: 'tag 02' }).click();
		await expect(page.getByRole('button', { name: 'tag 02' })).toHaveAttribute(
			'aria-pressed',
			'true'
		);
		expect(await page.locator(`${filter} > span button`).allTextContents()).toEqual(before);
	});

	test('recomputes the rows when the width changes', async ({ page }, info) => {
		const { base: start } = rowsFor(info);
		await mockApi(page, base);
		await page.goto('/przepisy');
		await expect.poll(() => shownRows(page)).toBe(start);

		await page.setViewportSize({ width: 1280, height: 800 });
		await expect.poll(() => shownRows(page)).toBe(1);
		await page.setViewportSize({ width: 400, height: 900 });
		await expect.poll(() => shownRows(page)).toBe(2);
	});
});

test.describe('accessibility', () => {
	for (const colorScheme of ['light', 'dark'] as const) {
		test(`the tag filter has no axe violations (${colorScheme})`, async ({ page }) => {
			await page.emulateMedia({ colorScheme, reducedMotion: 'reduce' });
			await mockApi(page, base);
			await page.goto('/przepisy');
			await expect(page.getByRole('group', { name: 'Filtruj po tagach' })).toBeVisible();
			await expect(toggle(page)).toBeVisible();
			await page.evaluate(() => document.fonts.ready);
			const result = await new AxeBuilder({ page })
				.withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa'])
				.analyze();
			expect(
				result.violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.target.join(' '))}`)
			).toEqual([]);
		});
	}
});
