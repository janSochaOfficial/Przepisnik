<script lang="ts">
	import { createApi, unwrap } from '$lib/api/client';
	import { Button, formatDecimal } from '$lib/components/ui';
	import { t } from '$lib/i18n';
	import type { AdminUnit } from './admin-forms';
	import AdminList from './AdminList.svelte';
	import { PagedList } from './paged-list.svelte';
	import UnitEditDialog from './UnitEditDialog.svelte';

	/** Jednostki: every custom unit, whatever its scope, with its definition; editing under PROJECT §5.6. */
	const labels = t.admin.units;
	const unitLabels = t.recipes.ingredients.unitLabels;

	const list = new PagedList<AdminUnit>((query, signal) =>
		unwrap(createApi().GET('/admin/units', { params: { query }, signal }))
	);

	let editing = $state<AdminUnit | null>(null);
	let editOpen = $state(false);

	function edit(unit: AdminUnit) {
		editing = unit;
		editOpen = true;
	}
</script>

<AdminList {list} searchLabel={labels.search} emptyTitle={labels.empty}>
	{#snippet row(unit)}
		<div class="flex flex-wrap items-center gap-3" data-testid="admin-unit">
			<div class="min-w-0 flex-1 basis-40">
				<p class="font-semibold wrap-break-word">{unit.name}</p>
				<p class="text-sm text-muted">
					{labels.definition(
						unit.forms.one,
						formatDecimal(unit.equals.value),
						unitLabels[unit.equals.unit]
					)}
				</p>
				<p class="text-sm text-muted wrap-break-word">
					{unit.productName ? labels.forProduct(unit.productName) : labels.everyProduct}
				</p>
			</div>
			<Button variant="secondary" aria-label={labels.editFor(unit.name)} onclick={() => edit(unit)}>
				{t.common.actions.edit}
			</Button>
		</div>
	{/snippet}
</AdminList>

{#if editing && editOpen}
	<UnitEditDialog bind:open={editOpen} unit={editing} onSaved={() => list.load()} />
{/if}
