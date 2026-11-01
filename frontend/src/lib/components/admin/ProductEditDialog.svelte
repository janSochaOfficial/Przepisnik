<script lang="ts">
	import { MAX_AMOUNT } from '$lib/domain/limits';
	import { untrack } from 'svelte';
	import { ApiError, createApi, unwrap } from '$lib/api/client';
	import type { components } from '$lib/api/schema';
	import {
		Button,
		Dialog,
		ErrorMessage,
		NumberField,
		Select,
		Switch,
		TextField,
		toast
	} from '$lib/components/ui';
	import type {
		DisplayClass,
		MeasureKind,
		PluralForms,
		ProductCategory,
		ProductRef
	} from '$lib/domain/types';
	import { t } from '$lib/i18n';
	import { cleanPieceForms, FORM_KEYS } from './admin-forms';

	/**
	 * Mount it only while open (`{#if}`). Every `ProductWrite` field of an existing product, including those
	 * the add-product form leaves out, so saving never drops data (PROJECT §7.2). Saving verifies it (§7.1).
	 */
	type Props = {
		open?: boolean;
		product: ProductRef;
		onSaved: (product: ProductRef) => void;
	};

	let { open = $bindable(false), product, onSaved }: Props = $props();

	const np = t.recipes.newProduct;
	const labels = t.admin.products;
	const formLabels = t.customUnits.dialog.forms;
	const categoryItems = Object.entries(np.categories).map(([value, label]) => ({ value, label }));
	const kindItems = Object.entries(np.measureKinds).map(([value, label]) => ({ value, label }));
	const classesFor: Record<MeasureKind, DisplayClass[]> = {
		mass: ['weight'],
		volume: ['liquid', 'spice'],
		count: ['piece']
	};

	// The form starts from the product it was mounted for.
	const initial = untrack(() => product);
	let name = $state(initial.name);
	let category = $state<string>(initial.category);
	let measureKind = $state<string>(initial.measureKind);
	let displayClass = $state<string>(initial.displayClass);
	let hasSizes = $state(initial.hasSizes);
	let allowHalf = $state(initial.allowHalf);
	let gramsPerMl = $state<number | null>(initial.gramsPerMl);
	let gramsPerPiece = $state<number | null>(initial.gramsPerPiece);
	let defaultPackageAmount = $state<number | null>(initial.defaultPackageAmount);
	let forms = $state<PluralForms>(
		initial.pieceForms ? { ...initial.pieceForms } : { one: '', few: '', many: '', fraction: '' }
	);
	let saving = $state(false);
	let submitted = $state(false);
	let error = $state<unknown>(null);
	let kindError = $state<string | null>(null);

	let kind = $derived(measureKind as MeasureKind);
	let classItems = $derived(
		classesFor[kind].map((value) => ({ value, label: np.displayClasses[value] }))
	);
	let nameInvalid = $derived(name.trim().length < 2 || name.trim().length > 80);
	let cleanForms = $derived(cleanPieceForms(forms));
	let formsError = $derived(
		submitted && cleanForms === 'partial' ? t.customUnits.dialog.required : null
	);

	function changeKind(next: string) {
		kindError = null;
		const allowed = classesFor[next as MeasureKind];
		if (!allowed.includes(displayClass as DisplayClass)) displayClass = allowed[0] ?? 'weight';
		if (next !== 'count') {
			hasSizes = false;
			allowHalf = false;
		}
	}

	async function submit(event: SubmitEvent) {
		event.preventDefault();
		submitted = true;
		if (nameInvalid || cleanForms === 'partial') return;
		saving = true;
		error = null;
		kindError = null;
		const body: components['schemas']['ProductWrite'] = {
			name: name.trim(),
			category: category as ProductCategory,
			measureKind: kind,
			displayClass: displayClass as DisplayClass,
			hasSizes,
			allowHalf,
			gramsPerMl: gramsPerMl || null,
			gramsPerPiece: gramsPerPiece || null,
			defaultPackageAmount: defaultPackageAmount || null,
			pieceForms: cleanForms
		};
		try {
			const saved = await unwrap(
				createApi().PUT('/admin/products/{id}', { params: { path: { id: product.id } }, body })
			);
			toast.success(labels.saved(saved.name));
			open = false;
			onSaved(saved);
		} catch (e) {
			if (e instanceof ApiError && e.errors['measureKind']?.includes('in_use')) {
				kindError = labels.kindInUse;
			} else {
				error = e;
			}
		} finally {
			saving = false;
		}
	}
</script>

<Dialog bind:open title={labels.editTitle} description={labels.editHint}>
	<form id="edit-product-form" class="flex flex-col gap-5" onsubmit={submit}>
		<ErrorMessage {error} />
		<TextField
			label={np.name}
			bind:value={name}
			error={nameInvalid ? t.recipes.fieldErrors.out_of_range : null}
			maxlength={80}
		/>
		<Select label={np.category} items={categoryItems} bind:value={category} />
		<Select
			label={np.measureKind}
			items={kindItems}
			bind:value={measureKind}
			error={kindError}
			onValueChange={changeKind}
		/>
		<Select label={np.displayClass} items={classItems} bind:value={displayClass} />
		<NumberField
			label={np.gramsPerMl}
			hint={np.gramsPerMlHint}
			bind:value={gramsPerMl}
			min={0}
			max={MAX_AMOUNT}
			optional
			suffix="g/ml"
		/>
		<NumberField
			label={np.gramsPerPiece}
			hint={np.gramsPerPieceHint}
			bind:value={gramsPerPiece}
			min={0}
			max={MAX_AMOUNT}
			optional
			suffix="g"
		/>
		{#if kind === 'count'}
			<Switch label={np.hasSizes} bind:checked={hasSizes} />
			<Switch label={np.allowHalf} bind:checked={allowHalf} />
		{/if}
		<NumberField
			label={np.defaultPackageAmount}
			bind:value={defaultPackageAmount}
			min={0}
			max={MAX_AMOUNT}
			optional
			suffix={kind === 'mass' ? 'g' : kind === 'volume' ? 'ml' : undefined}
		/>
		<fieldset class="flex flex-col gap-3">
			<legend class="font-semibold">{labels.pieceForms}</legend>
			<p class="text-sm text-muted">{labels.pieceFormsHint}</p>
			<div class="grid grid-cols-2 gap-3">
				{#each FORM_KEYS as key (key)}
					<TextField
						label={formLabels[key]}
						bind:value={forms[key]}
						error={forms[key].trim().length === 0 ? formsError : null}
						maxlength={40}
						optional
					/>
				{/each}
			</div>
		</fieldset>
	</form>
	{#snippet footer()}
		<Button variant="secondary" onclick={() => (open = false)}>{t.common.actions.cancel}</Button>
		<Button type="submit" form="edit-product-form" loading={saving}>{t.common.actions.save}</Button>
	{/snippet}
</Dialog>
