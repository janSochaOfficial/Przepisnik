// A searched, paged list of the admin panel: debounced search, stale answers dropped, rows replaced in place.
export type PagedResult<T> = { items: T[]; page: number; pageSize: number; totalCount: number };
export type PageQuery = { q?: string; page: number; pageSize: number };
export type PageFetcher<T> = (query: PageQuery, signal: AbortSignal) => Promise<PagedResult<T>>;

export const SEARCH_DEBOUNCE_MS = 300;
export const PAGE_SIZE = 20;

export class PagedList<T extends { id: string }> {
	result = $state.raw<PagedResult<T> | null>(null);
	error = $state<unknown>(null);
	loading = $state(false);
	pages = $derived(this.result ? Math.ceil(this.result.totalCount / this.result.pageSize) : 0);

	#fetcher: PageFetcher<T>;
	#q = '';
	#page = 1;
	#timer: ReturnType<typeof setTimeout> | undefined;
	#controller: AbortController | undefined;

	constructor(fetcher: PageFetcher<T>) {
		this.#fetcher = fetcher;
	}

	/** Searches from the first page, once the typing has stopped. */
	search(text: string): void {
		clearTimeout(this.#timer);
		this.#timer = setTimeout(() => {
			this.#q = text.trim();
			this.#page = 1;
			void this.load();
		}, SEARCH_DEBOUNCE_MS);
	}

	goTo(page: number): Promise<void> {
		this.#page = page;
		return this.load();
	}

	/** Loads the current page; a page emptied by a change (e.g. a merge) falls back to the one before it. */
	async load(): Promise<void> {
		this.#controller?.abort();
		const controller = new AbortController();
		this.#controller = controller;
		this.loading = true;
		this.error = null;
		const query: PageQuery = { page: this.#page, pageSize: PAGE_SIZE };
		if (this.#q) query.q = this.#q;
		try {
			const result = await this.#fetcher(query, controller.signal);
			if (controller.signal.aborted) return;
			if (result.items.length === 0 && this.#page > 1) {
				await this.goTo(this.#page - 1);
				return;
			}
			this.result = result;
		} catch (error) {
			if (!controller.signal.aborted) this.error = error;
		} finally {
			if (!controller.signal.aborted) this.loading = false;
		}
	}

	/** Swaps one row for its new version, keeping the list where it is. */
	replace(item: T): void {
		if (!this.result) return;
		this.result = {
			...this.result,
			items: this.result.items.map((row) => (row.id === item.id ? item : row))
		};
	}

	/** Stops a pending search and drops the answer of a running request. */
	dispose(): void {
		clearTimeout(this.#timer);
		this.#controller?.abort();
	}
}
