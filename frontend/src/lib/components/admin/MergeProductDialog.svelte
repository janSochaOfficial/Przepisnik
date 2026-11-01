<script lang="ts">
	import { createApi, unwrap } from '$lib/api/client';
	import {
		Button,
		Combobox,
		ConfirmDialog,
		Dialog,
		ErrorMessage,
		toast,
		type Option
	} from '$lib/components/ui';
	import type { ProductRef } from '$lib/domain/types';
	import { t } from '$lib/i18n';
	import { mergeTargets } from './admin-forms';

	/**
	 * Mount it only while open (`{#if}`). Picks the product to merge into, never the source itself, then
	 * asks for a confirmation naming both (PROJECT §7.3). It searches with `Combobox` rather than
	 * `ProductPicker`, whose "Dodaj produkt" footer makes no sense for a merge target.
	 */
	type Props = {
		open?: boolean;
		source: ProductRef;
		onMerged: () => void;
	};

	let { open = $bindable(false), source, onMerged }: Props = $props();

	const labels = t.admin.products;
	let target = $state<Option | null>(null);
	let confirming = $state(false);
	let error = $state<unknown>(null);

	async function search(q: string, signal: AbortSignal): Promise<Option[]> {
		const products = await unwrap(
			createApi().GET('/products', { params: { query: { q, limit: 20 } }, signal })
		);
		return mergeTargets(products, source.id).map((p) => ({
			value: p.id,
			label: p.name,
			hint: t.recipes.newProduct.measureKinds[p.measureKind]
		}));
	}

	/** A refused merge is explained in this dialog, behind the closing confirmation. */
	async function merge() {
		if (!target) return;
		error = null;
		try {
			await unwrap(
				createApi().POST('/admin/products/{id}/merge', {
					params: { path: { id: source.id } },
					body: { targetId: target.value }
				})
			);
			toast.success(labels.merged(source.name, target.label));
			open = false;
			onMerged();
		} catch (e) {
			error = e;
		}
	}
</script>

<Dialog bind:open title={labels.mergeTitle(source.name)} description={labels.mergeHint}>
	<div class="flex flex-col gap-5">
		<ErrorMessage {error} />
		<Combobox label={labels.mergeTarget} {search} bind:value={target} />
	</div>
	{#snippet footer()}
		<Button variant="secondary" onclick={() => (open = false)}>{t.common.actions.cancel}</Button>
		<Button variant="danger" disabled={!target} onclick={() => (confirming = true)}>
			{labels.mergeAction}
		</Button>
	{/snippet}
</Dialog>

{#if target}
	<ConfirmDialog
		bind:open={confirming}
		title={labels.mergeConfirmTitle(source.name, target.label)}
		description={labels.mergeConfirmDescription(source.name, target.label)}
		confirmLabel={labels.mergeConfirm}
		onConfirm={merge}
	/>
{/if}
