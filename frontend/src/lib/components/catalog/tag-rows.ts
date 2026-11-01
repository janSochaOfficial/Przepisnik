// Row arithmetic for the collapsed tag filter (PROJECT §3.1, D-44). Pure functions: the component measures the
// rendered chips (offsetTop, relative to the filter's box) and hands the tops in here.

/** The `md` breakpoint (768 px): below it the filter is "mobile". */
export const DESKTOP_QUERY = '(min-width: 768px)';

/** Rows shown before the user presses "Pokaż więcej": 1 on desktop, 2 on mobile. */
export function baseRows(desktop: boolean): number {
	return desktop ? 1 : 2;
}

/** Rows added by each press of "Pokaż więcej": 2 on desktop, 4 on mobile. */
export function rowStep(desktop: boolean): number {
	return desktop ? 2 : 4;
}

/** Rows visible after `presses` presses of "Pokaż więcej" (0 = collapsed). */
export function rowLimit(desktop: boolean, presses: number): number {
	return baseRows(desktop) + presses * rowStep(desktop);
}

/**
 * The row of each chip, given the chips' tops in DOM order. A chip starts a new row when its top differs from the
 * previous chip's top, so the result is 0, 0, 0, 1, 1, … for a wrapped list.
 */
export function rowIndices(tops: readonly number[]): number[] {
	const rows: number[] = [];
	let row = -1;
	let previous: number | undefined;
	for (const top of tops) {
		if (top !== previous) {
			row += 1;
			previous = top;
		}
		rows.push(row);
	}
	return rows;
}

/** The number of rows in a list of row indices (0 for no chips). */
export function rowCount(rows: readonly number[]): number {
	return rows.length === 0 ? 0 : rows[rows.length - 1] + 1;
}

/**
 * The height that clips the filter just above the first chip of row `limit`, so no part of a hidden row shows.
 * Undefined when every row is visible.
 */
export function clipHeight(
	tops: readonly number[],
	rows: readonly number[],
	limit: number
): number | undefined {
	const index = rows.findIndex((row) => row >= limit);
	return index < 0 ? undefined : tops[index];
}

/**
 * Moves the selected items that would be hidden (outside the first `limit` rows) to the front. The rest keep their
 * order. Called only when the collapsed layout is applied, never on a toggle, so chips do not jump under the user.
 */
export function frontLoadSelected<T extends { id: string }>(
	items: readonly T[],
	selectedIds: readonly string[],
	rows: readonly number[],
	limit: number
): T[] {
	const selected = new Set(selectedIds);
	const hidden = items.filter(
		(item, index) => selected.has(item.id) && (rows[index] ?? 0) >= limit
	);
	const hiddenSet = new Set(hidden);
	return [...hidden, ...items.filter((item) => !hiddenSet.has(item))];
}

/**
 * Applies a remembered order to the current items. Remembered items keep their place, and items not in the order
 * yet (for example tags that arrived later) go to the end in their given order.
 */
export function mergeOrder<T extends { id: string }>(
	items: readonly T[],
	order: readonly string[]
): T[] {
	const byId = new Map(items.map((item) => [item.id, item]));
	const known = new Set<string>();
	const ordered: T[] = [];
	for (const id of order) {
		const item = byId.get(id);
		if (item && !known.has(id)) {
			known.add(id);
			ordered.push(item);
		}
	}
	return [...ordered, ...items.filter((item) => !known.has(item.id))];
}

/** True when both arrays hold the same values in the same order (by identity). */
export function sameSequence<T>(a: readonly T[], b: readonly T[]): boolean {
	return a.length === b.length && a.every((value, index) => value === b[index]);
}
