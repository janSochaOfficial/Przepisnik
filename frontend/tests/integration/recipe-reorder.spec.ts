import { expect, test } from '@playwright/test';
import { signedIn } from './mocks/auth';
import { catalogHandlers } from './mocks/catalog';
import { mockApi, type MockHandlers } from './mocks/index';
import { detail, recipeId, recipesHandlers } from './mocks/recipes';
import type { Schemas } from './mocks/types';

const base: MockHandlers = {
	...signedIn,
	...catalogHandlers,
	...recipesHandlers,
	'PUT /recipes/:id': { body: detail() }
};

const flourRowId = '00000000-0000-7000-8000-0000000f0001';
const milkRowId = '00000000-0000-7000-8000-0000000f0002';
const onionRowId = '00000000-0000-7000-8000-0000000f0003';

/** Presses "move down" on row 1 and reports how many animations the moved row is running. */
async function pressMoveDown(page: import('@playwright/test').Page) {
	const button = page
		.getByRole('listitem', { name: 'Składnik 1' })
		.getByRole('button', { name: 'Przesuń w dół' });
	return button.evaluate(async (el) => {
		(el as HTMLElement).click();
		// One frame lets Svelte apply the reorder and start the FLIP animation.
		await new Promise((resolve) => requestAnimationFrame(() => resolve(null)));
		return el.closest('li')?.getAnimations().length ?? 0;
	});
}

test.describe('reordering ingredient rows', () => {
	test('moving a row down animates it, keeps focus on the button and saves the new order', async ({
		page
	}) => {
		const api = await mockApi(page, base);
		await page.goto(`/przepisy/${recipeId}/edytuj`);
		await expect(page.getByRole('listitem', { name: 'Składnik 1' })).toBeVisible();

		const running = await pressMoveDown(page);
		expect(running).toBeGreaterThan(0);

		const pressed = page
			.getByRole('listitem', { name: 'Składnik 2' })
			.getByRole('button', { name: 'Przesuń w dół' });
		await expect(pressed).toBeFocused();

		await page.getByRole('button', { name: 'Zapisz przepis' }).click();
		await expect(page).toHaveURL(new RegExp(`/przepisy/${recipeId}$`));
		const put = api.calls.find((c) => c.key === `PUT /recipes/${recipeId}`);
		const body = put?.json as Schemas['RecipeUpdate'];
		expect(body.ingredients.map((i) => i.id)).toEqual([milkRowId, flourRowId, onionRowId]);
	});

	test('with reduced motion no animation is left running, and focus still stays', async ({
		page
	}) => {
		await page.emulateMedia({ reducedMotion: 'reduce' });
		await mockApi(page, base);
		await page.goto(`/przepisy/${recipeId}/edytuj`);
		await expect(page.getByRole('listitem', { name: 'Składnik 1' })).toBeVisible();

		await pressMoveDown(page);
		const pressed = page
			.getByRole('listitem', { name: 'Składnik 2' })
			.getByRole('button', { name: 'Przesuń w dół' });
		await expect(pressed).toBeFocused();

		const stillRunning = await page.evaluate(
			() => Array.from(document.querySelectorAll('li')).flatMap((li) => li.getAnimations()).length
		);
		expect(stillRunning).toBe(0);
	});
});
