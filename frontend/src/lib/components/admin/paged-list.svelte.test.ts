import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import {
	PAGE_SIZE,
	PagedList,
	SEARCH_DEBOUNCE_MS,
	type PageQuery,
	type PagedResult
} from './paged-list.svelte';

type Row = { id: string; name: string };

const page = (items: Row[], totalCount = items.length, number = 1): PagedResult<Row> => ({
	items,
	page: number,
	pageSize: PAGE_SIZE,
	totalCount
});

describe('PagedList', () => {
	beforeEach(() => {
		vi.useFakeTimers();
	});

	afterEach(() => {
		vi.useRealTimers();
	});

	it('searches once after the typing stops, from the first page and trimmed', async () => {
		const fetcher = vi.fn(async (_query: PageQuery) => page([]));
		const list = new PagedList<Row>(fetcher);
		await list.goTo(3);
		fetcher.mockClear();

		list.search('a');
		vi.advanceTimersByTime(SEARCH_DEBOUNCE_MS - 1);
		list.search(' an ');
		vi.advanceTimersByTime(SEARCH_DEBOUNCE_MS);
		await vi.runAllTimersAsync();

		expect(fetcher).toHaveBeenCalledTimes(1);
		expect(fetcher.mock.calls[0]?.[0]).toEqual({ q: 'an', page: 1, pageSize: PAGE_SIZE });
	});

	it('drops the answer of an older request', async () => {
		const answers: ((r: PagedResult<Row>) => void)[] = [];
		const list = new PagedList<Row>(
			() => new Promise<PagedResult<Row>>((resolve) => answers.push(resolve))
		);

		const first = list.load();
		const second = list.load();
		answers[1]?.(page([{ id: '2', name: 'nowy' }]));
		answers[0]?.(page([{ id: '1', name: 'stary' }]));
		await Promise.all([first, second]);

		expect(list.result?.items.map((r) => r.name)).toEqual(['nowy']);
		expect(list.loading).toBe(false);
	});

	it('keeps the error of a failed request and clears it on the next load', async () => {
		const fetcher = vi.fn<(q: PageQuery) => Promise<PagedResult<Row>>>();
		fetcher.mockRejectedValueOnce(new Error('offline'));
		fetcher.mockResolvedValueOnce(page([]));
		const list = new PagedList<Row>(fetcher);

		await list.load();
		expect(list.error).toBeInstanceOf(Error);
		await list.load();
		expect(list.error).toBeNull();
	});

	it('falls back to the previous page when the current one became empty', async () => {
		const fetcher = vi.fn(async (query: PageQuery) =>
			query.page === 2 ? page([], PAGE_SIZE, 2) : page([{ id: '1', name: 'a' }], PAGE_SIZE)
		);
		const list = new PagedList<Row>(fetcher);

		await list.goTo(2);

		expect(list.result?.page).toBe(1);
		expect(list.result?.items).toHaveLength(1);
	});

	it('replaces a row in place and counts the pages', async () => {
		const list = new PagedList<Row>(async () =>
			page(
				[
					{ id: '1', name: 'a' },
					{ id: '2', name: 'b' }
				],
				PAGE_SIZE + 1
			)
		);
		await list.load();

		list.replace({ id: '2', name: 'B' });

		expect(list.result?.items.map((r) => r.name)).toEqual(['a', 'B']);
		expect(list.pages).toBe(2);
	});
});
