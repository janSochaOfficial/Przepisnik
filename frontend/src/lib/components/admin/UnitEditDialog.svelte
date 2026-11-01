<script lang="ts">
	import { MAX_AMOUNT } from '$lib/domain/limits';
	import { untrack } from 'svelte';
	import { ApiError, createApi, unwrap } from '$lib/api/client';
	import {
		Button,
		Dialog,
		ErrorMessage,
		NumberField,
		Select,
		TextField,
		toast
	} from '$lib/components/ui';
	import type { BuiltInUnit, PluralForms } from '$lib/domain/types';
	import { t } from '$lib/i18n';
	import { FORM_KEYS, unitsOfKind, type AdminUnit } from './admin-forms';

	/**
	 * Mount it only while open (`{#if}`). The name, forms and amount of a unit; the scope is shown but can't
	 * change. The server refuses a new amount while the unit is in use (`unit.in_use`, PROJECT §5.6).
	 */
	type Props = {
		open?: boolean;
		unit: AdminUnit;
		onSaved: () => void;
	};

	let { open = $bindable(false), unit, onSaved }: Props = $props();

	const labels = t.admin.units;
	const dialog = t.customUnits.dialog;
	const unitLabels = t.recipes.ingredients.unitLabels;
	const MAX = 40;

	// The form starts from the unit it was mounted for.
	const initial = untrack(() => unit);
	let name = $state(initial.name);
	let forms = $state<PluralForms>({ ...initial.forms });
	let value = $state<number | null>(initial.equals.value);
	let equalsUnit = $state<string>(initial.equals.unit);
	let saving = $state(false);
	let error = $state<unknown>(null);
	let duplicate = $state(false);

	const unitItems = unitsOfKind(initial.measureKind).map((u) => ({
		value: u,
		label: unitLabels[u]
	}));

	function lengthError(text: string): string | null {
		if (text.trim().length === 0) return dialog.required;
		return text.trim().length > MAX ? dialog.tooLong : null;
	}

	let nameError = $derived(duplicate ? labels.duplicate : lengthError(name));
	let formErrors = $derived(FORM_KEYS.map((key) => lengthError(forms[key])));
	let valueError = $derived(value !== null && value > 0 ? null : dialog.valueRequired);

	async function submit(event: SubmitEvent) {
		event.preventDefault();
		if (nameError || valueError || formErrors.some((e) => e !== null) || value === null) return;
		saving = true;
		error = null;
		try {
			const saved = await unwrap(
				createApi().PUT('/admin/units/{id}', {
					params: { path: { id: unit.id } },
					body: {
						name: name.trim(),
						forms: {
							one: forms.one.trim(),
							few: forms.few.trim(),
							many: forms.many.trim(),
							fraction: forms.fraction.trim()
						},
						productId: unit.productId,
						equals: { value, unit: equalsUnit as BuiltInUnit }
					}
				})
			);
			toast.success(labels.saved(saved.name));
			open = false;
			onSaved();
		} catch (e) {
			if (e instanceof ApiError && e.errors['name']?.includes('duplicate')) {
				duplicate = true;
			} else {
				error = e;
			}
		} finally {
			saving = false;
		}
	}
</script>

<Dialog bind:open title={labels.editTitle}>
	<form id="edit-unit-form" class="flex flex-col gap-5" onsubmit={submit}>
		<ErrorMessage {error} />
		<TextField
			label={dialog.name}
			bind:value={name}
			error={nameError}
			maxlength={MAX}
			oninput={() => (duplicate = false)}
		/>
		<fieldset class="flex flex-col gap-3">
			<legend class="font-semibold">{dialog.formsHeading}</legend>
			<div class="grid grid-cols-2 gap-3">
				{#each FORM_KEYS as key, i (key)}
					<TextField
						label={dialog.forms[key]}
						bind:value={forms[key]}
						error={formErrors[i] ?? null}
						maxlength={MAX}
					/>
				{/each}
			</div>
		</fieldset>
		<div>
			<p class="font-semibold">{labels.scope}</p>
			<p data-testid="unit-scope">
				{unit.productName ? labels.forProduct(unit.productName) : labels.everyProduct}
			</p>
			<p class="text-sm text-muted">{labels.scopeHint}</p>
		</div>
		<div class="flex flex-col gap-2">
			<p class="font-semibold">{dialog.equals(name.trim())}</p>
			<div class="grid grid-cols-[1fr_1fr] gap-3">
				<NumberField label={dialog.value} bind:value min={0} max={MAX_AMOUNT} error={valueError} />
				<Select label={dialog.unit} items={unitItems} bind:value={equalsUnit} />
			</div>
		</div>
	</form>
	{#snippet footer()}
		<Button variant="secondary" onclick={() => (open = false)}>{t.common.actions.cancel}</Button>
		<Button type="submit" form="edit-unit-form" loading={saving}>{t.common.actions.save}</Button>
	{/snippet}
</Dialog>
