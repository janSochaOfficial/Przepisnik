<script lang="ts">
	import { tick } from 'svelte';
	import { Button, Chip } from '$lib/components/ui';
	import { t } from '$lib/i18n';
	import type { Named } from './names';
	import {
		baseRows,
		clipHeight,
		DESKTOP_QUERY,
		frontLoadSelected,
		mergeOrder,
		rowCount,
		rowIndices,
		rowLimit,
		sameSequence
	} from './tag-rows';

	/**
	 * The tag filter on Przepisy (PROJECT §3.1, D-44). Shows 1 row on desktop and 2 on mobile; the show-more button adds
	 * 2 or 4 rows, and the show-less button collapses it again. Rows come from the rendered chips, not from a chip count.
	 *
	 * `tags` must be loaded before the component mounts (the page mounts it once the tags are in).
	 */
	type Props = {
		tags: Named[];
		/** Ids of the selected tags. */
		selected: string[];
		ontoggle: (id: string) => void;
	};

	let { tags, selected, ontoggle }: Props = $props();

	const labels = t.recipes.catalog;
	const desktopQuery = typeof window === 'undefined' ? undefined : window.matchMedia(DESKTOP_QUERY);

	let desktop = $state(desktopQuery?.matches ?? false);
	/** Presses of the show-more button since the filter was last collapsed. */
	let presses = $state(0);
	/** The tag order as the user last saw it on a collapse or load (ids). */
	let order = $state.raw<string[]>([]);
	/** Each chip's top, relative to the filter's box, in display order. */
	let tops = $state.raw<number[]>([]);
	let wrap: HTMLElement | undefined;

	// Set when the next measurement should move hidden selected tags to the front: on load, on collapse, and when the
	// breakpoint or the width changes. Never on a toggle, so a chip does not move under the finger.
	let frontLoad = true;
	let lastWidth: number | undefined;

	const shown = $derived(mergeOrder(tags, order));
	const rows = $derived(rowIndices(tops));
	const total = $derived(rowCount(rows));
	const limit = $derived(rowLimit(desktop, presses));
	const clip = $derived(clipHeight(tops, rows, limit));
	const hasToggle = $derived(total > baseRows(desktop));

	/**
	 * Reads the chips' tops, and when asked moves hidden selected tags to the front. Runs on a resize, a breakpoint
	 * change and a collapse; the chips' inert state and the clip follow from the new tops by themselves.
	 */
	function measure() {
		if (!wrap) return;
		const origin = wrap.offsetTop;
		const measured = Array.from(wrap.children, (chip) => (chip as HTMLElement).offsetTop - origin);
		if (!sameSequence(measured, tops)) tops = measured;

		if (!frontLoad) return;
		frontLoad = false;
		const current = shown;
		const folded = frontLoadSelected(current, selected, rowIndices(measured), baseRows(desktop));
		if (!sameSequence(folded, current)) {
			order = folded.map((tag) => tag.id);
			// The chips move in the next DOM update; measure their new places then.
			void tick().then(measure);
		}
	}

	/** Watches the breakpoint and the width of the filter box, and keeps the measurement in step. */
	function attachWrap(node: HTMLElement) {
		wrap = node;
		const onBreakpoint = () => {
			desktop = desktopQuery?.matches ?? false;
			frontLoad = true;
			measure();
		};
		desktopQuery?.addEventListener('change', onBreakpoint);

		const observer = new ResizeObserver((entries) => {
			const width = entries[0]?.contentRect.width;
			if (width !== lastWidth) {
				lastWidth = width;
				frontLoad = true;
			}
			measure();
		});
		observer.observe(node);

		return () => {
			desktopQuery?.removeEventListener('change', onBreakpoint);
			observer.disconnect();
			wrap = undefined;
		};
	}

	function toggleRows() {
		if (limit >= total) {
			presses = 0;
			frontLoad = true;
			measure();
		} else {
			presses += 1;
		}
	}
</script>

<div class="flex flex-col gap-2">
	<div
		{@attach attachWrap}
		id="tag-filter"
		role="group"
		aria-label={labels.tagFilter}
		class="-mx-1.5 -mt-1.5 -mb-1.5 flex flex-wrap gap-2 overflow-hidden px-1.5 pt-1.5 pb-1.5"
		style:max-height={clip === undefined ? undefined : `${clip}px`}
	>
		{#each shown as tag, index (tag.id)}
			<!-- Chips past the visible rows are clipped and inert: no focus, no screen reader. -->
			<span class="flex" inert={(rows[index] ?? 0) >= limit}>
				<Chip selected={selected.includes(tag.id)} onclick={() => ontoggle(tag.id)}>
					{tag.name}
				</Chip>
			</span>
		{/each}
	</div>

	{#if hasToggle}
		<Button
			variant="secondary"
			class="self-start"
			aria-controls="tag-filter"
			aria-expanded={presses > 0}
			onclick={toggleRows}
		>
			{limit >= total ? labels.showLess : labels.showMore}
		</Button>
	{/if}
</div>
