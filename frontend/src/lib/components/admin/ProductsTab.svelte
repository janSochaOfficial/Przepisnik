<script lang="ts">
	import { createApi, unwrap } from '$lib/api/client';
	import { Button } from '$lib/components/ui';
	import type { ProductRef } from '$lib/domain/types';
	import { t } from '$lib/i18n';
	import AdminList from './AdminList.svelte';
	import MergeProductDialog from './MergeProductDialog.svelte';
	import { PagedList } from './paged-list.svelte';
	import ProductEditDialog from './ProductEditDialog.svelte';

	/** Produkty: search the catalog (`GET /products`, which has a limit and no pages), edit and merge. */
	const labels = t.admin.products;
	const categories = t.recipes.newProduct.categories;
	const LIMIT = 50;

	const list = new PagedList<ProductRef>(async ({ q }, signal) => {
		const query = q ? { q, limit: LIMIT } : { limit: LIMIT };
		const items = await unwrap(createApi().GET('/products', { params: { query }, signal }));
		return { items, page: 1, pageSize: LIMIT, totalCount: items.length };
	});

	let editing = $state<ProductRef | null>(null);
	let editOpen = $state(false);
	let merging = $state<ProductRef | null>(null);
	let mergeOpen = $state(false);

	function edit(product: ProductRef) {
		editing = product;
		editOpen = true;
	}

	function merge(product: ProductRef) {
		merging = product;
		mergeOpen = true;
	}

	let note = $derived(list.result?.items.length === LIMIT ? labels.limited(LIMIT) : null);
</script>

<AdminList {list} searchLabel={labels.search} emptyTitle={labels.empty} {note}>
	{#snippet row(product)}
		<div class="flex flex-wrap items-center gap-3" data-testid="admin-product">
			<div class="min-w-0 flex-1 basis-40">
				<p class="truncate font-semibold">{product.name}</p>
				<p class="text-sm text-muted">
					{categories[product.category]} ·
					{product.isVerified ? labels.verified : t.recipes.newProduct.userAdded}
				</p>
			</div>
			<div class="flex gap-2">
				<Button
					variant="secondary"
					aria-label={labels.editFor(product.name)}
					onclick={() => edit(product)}
				>
					{t.common.actions.edit}
				</Button>
				<Button
					variant="secondary"
					aria-label={labels.mergeFor(product.name)}
					onclick={() => merge(product)}
				>
					{labels.mergeAction}
				</Button>
			</div>
		</div>
	{/snippet}
</AdminList>

{#if editing && editOpen}
	<ProductEditDialog bind:open={editOpen} product={editing} onSaved={(p) => list.replace(p)} />
{/if}
{#if merging && mergeOpen}
	<MergeProductDialog bind:open={mergeOpen} source={merging} onMerged={() => list.load()} />
{/if}
