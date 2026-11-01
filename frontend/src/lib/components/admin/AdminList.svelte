<script lang="ts" generics="T extends { id: string }">
	import SearchX from '@lucide/svelte/icons/search-x';
	import { onMount, type Snippet } from 'svelte';
	import { Button, EmptyState, ErrorMessage, Skeleton, TextField } from '$lib/components/ui';
	import { t } from '$lib/i18n';
	import type { PagedList } from './paged-list.svelte';

	/** The frame of every admin tab: a debounced search, then rows, an empty state or an error, and paging. */
	type Props = {
		list: PagedList<T>;
		searchLabel: string;
		emptyTitle: string;
		/** A line under the rows, e.g. that the results were cut off. */
		note?: string | null;
		row: Snippet<[T]>;
	};

	let { list, searchLabel, emptyTitle, note = null, row }: Props = $props();

	const labels = t.admin.pager;
	let search = $state('');

	onMount(() => {
		void list.load();
		return () => list.dispose();
	});
</script>

<div class="flex flex-col gap-4">
	<TextField
		type="search"
		label={searchLabel}
		bind:value={search}
		oninput={() => list.search(search)}
	/>
	{#if list.error}
		<ErrorMessage error={list.error} variant="block" retry={() => list.load()} />
	{:else if !list.result}
		<div class="flex flex-col gap-3" aria-busy="true">
			<span class="sr-only">{t.common.loading}</span>
			{#each [1, 2, 3] as i (i)}
				<Skeleton shape="block" class="h-16 w-full" />
			{/each}
		</div>
	{:else if list.result.items.length === 0}
		<EmptyState title={emptyTitle} icon={SearchX} />
	{:else}
		<ul class="flex flex-col divide-y divide-line">
			{#each list.result.items as item (item.id)}
				<li class="py-3">{@render row(item)}</li>
			{/each}
		</ul>
		{#if note}
			<p class="text-sm text-muted">{note}</p>
		{/if}
		{#if list.pages > 1}
			<nav aria-label={labels.label} class="flex flex-wrap items-center justify-between gap-2">
				<Button
					variant="secondary"
					disabled={list.result.page <= 1 || list.loading}
					onclick={() => list.goTo((list.result?.page ?? 2) - 1)}
				>
					{labels.previous}
				</Button>
				<p class="tabular text-sm text-muted">{labels.position(list.result.page, list.pages)}</p>
				<Button
					variant="secondary"
					disabled={list.result.page >= list.pages || list.loading}
					onclick={() => list.goTo((list.result?.page ?? 0) + 1)}
				>
					{labels.next}
				</Button>
			</nav>
		{/if}
	{/if}
</div>
