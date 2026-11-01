import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { ShoppingListItem } from '$lib/domain/types';
import { ShoppingListState } from './list.svelte';

const remove = vi.hoisted(() => vi.fn());
const load = vi.hoisted(() => vi.fn());
vi.mock('$lib/api/client', async (importOriginal) => ({
	...(await importOriginal<typeof import('$lib/api/client')>()),
	createApi: () => ({ DELETE: remove, GET: load })
}));

const { ApiError } = await import('$lib/api/client');

function entry(id: string, over: Partial<ShoppingListItem> = {}): ShoppingListItem {
	return {
		id,
		version: 1,
		product: null,
		text: `pozycja ${id}`,
		quantity: null,
		amount: null,
		checked: false,
		addedBy: { id: 'u1', nickname: 'Ala' },
		createdAt: '2026-10-01T10:00:00Z',
		...over
	} as ShoppingListItem;
}

function stateWith(items: ShoppingListItem[]): ShoppingListState {
	const state = new ShoppingListState();
	state.items = items;
	return state;
}

const deleted = {
	data: undefined,
	error: undefined,
	response: new Response(null, { status: 204 })
};
const notFound = {
	data: undefined,
	error: { code: 'request.not_found' },
	response: new Response(null, { status: 404 })
};
const serverError = {
	data: undefined,
	error: { code: 'server.error' },
	response: new Response(null, { status: 500 })
};

describe('ShoppingListState.remove', () => {
	beforeEach(() => {
		remove.mockReset();
		load.mockReset();
		load.mockResolvedValue({ data: [], error: undefined, response: new Response('[]') });
	});

	it('sends DELETE for the item and drops it, leaving the rest', async () => {
		remove.mockResolvedValue(deleted);
		const state = stateWith([entry('a'), entry('b', { checked: true }), entry('c')]);
		await state.remove('b');
		expect(remove).toHaveBeenCalledWith('/fridges/{id}/shopping-list/items/{itemId}', {
			params: { path: { id: '', itemId: 'b' } }
		});
		expect(state.items.map((i) => i.id)).toEqual(['a', 'c']);
	});

	it('removes a checked item as well as an unchecked one', async () => {
		remove.mockResolvedValue(deleted);
		const state = stateWith([entry('a', { checked: true })]);
		await state.remove('a');
		expect(state.items).toEqual([]);
	});

	it('counts a 404 as success and still drops the item', async () => {
		remove.mockResolvedValue(notFound);
		const state = stateWith([entry('a'), entry('b')]);
		await state.remove('a');
		expect(state.items.map((i) => i.id)).toEqual(['b']);
		expect(load).not.toHaveBeenCalled();
	});

	it('keeps the item, reloads the list and throws when the server fails', async () => {
		remove.mockResolvedValue(serverError);
		load.mockResolvedValue({
			data: [entry('a')],
			error: undefined,
			response: new Response('[]')
		});
		const state = stateWith([entry('a')]);
		await expect(state.remove('a')).rejects.toBeInstanceOf(ApiError);
		expect(state.items.map((i) => i.id)).toEqual(['a']);
		expect(load).toHaveBeenCalled();
	});

	it('does nothing for an unknown item', async () => {
		const state = stateWith([entry('a')]);
		await state.remove('zzz');
		expect(remove).not.toHaveBeenCalled();
		expect(state.items.map((i) => i.id)).toEqual(['a']);
	});
});
