<script lang="ts">
	import { goto } from '$app/navigation';
	import { resolve } from '$app/paths';
	import { page } from '$app/state';
	import ProductsTab from '$lib/components/admin/ProductsTab.svelte';
	import UnitsTab from '$lib/components/admin/UnitsTab.svelte';
	import UsersTab from '$lib/components/admin/UsersTab.svelte';
	import { Page } from '$lib/components/shell';
	import { Tabs } from '$lib/components/ui';
	import { t } from '$lib/i18n';

	const labels = t.admin;
	const tabItems = [
		{ value: 'users', label: labels.tabs.users },
		{ value: 'products', label: labels.tabs.products },
		{ value: 'units', label: labels.tabs.units }
	];

	let tab = $derived(
		tabItems.find((item) => item.value === page.url.searchParams.get('tab'))?.value ?? 'users'
	);

	function changeTab(next: string) {
		const target = resolve('/admin') + (next === 'users' ? '' : `?tab=${next}`);
		// eslint-disable-next-line svelte/no-navigation-without-resolve -- built from resolve() above
		void goto(target, { replaceState: true, keepFocus: true, noScroll: true });
	}
</script>

<Page title={labels.title} back={resolve('/profil')}>
	<Tabs items={tabItems} value={tab} label={labels.tabsLabel} onValueChange={changeTab}>
		{#snippet panel(value)}
			{#if value === 'users'}
				<UsersTab />
			{:else if value === 'products'}
				<ProductsTab />
			{:else}
				<UnitsTab />
			{/if}
		{/snippet}
	</Tabs>
</Page>
