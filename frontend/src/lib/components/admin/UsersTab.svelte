<script lang="ts">
	import { ApiError, createApi, unwrap } from '$lib/api/client';
	import { Avatar, Button, ConfirmDialog, toast } from '$lib/components/ui';
	import { errorMessage, t } from '$lib/i18n';
	import type { AdminUser } from './admin-forms';
	import AdminList from './AdminList.svelte';
	import { PagedList } from './paged-list.svelte';

	/** The users tab: search, the Administrator mark and promoting after a confirmation. There is no way to revoke. */
	const labels = t.admin.users;

	const list = new PagedList<AdminUser>((query, signal) =>
		unwrap(createApi().GET('/admin/users', { params: { query }, signal }))
	);

	let target = $state<AdminUser | null>(null);
	let confirming = $state(false);

	function ask(user: AdminUser) {
		target = user;
		confirming = true;
	}

	async function promote() {
		if (!target) return;
		try {
			const updated = await unwrap(
				createApi().PUT('/admin/users/{id}/admin', { params: { path: { id: target.id } } })
			);
			list.replace(updated);
			toast.success(labels.promoted(updated.nickname));
		} catch (e) {
			toast.error(errorMessage(e instanceof ApiError ? e.code : 'server.error'));
			throw e;
		}
	}
</script>

<AdminList {list} searchLabel={labels.search} emptyTitle={labels.empty}>
	{#snippet row(user)}
		<div class="flex flex-wrap items-center gap-3" data-testid="admin-user">
			<Avatar name={user.nickname} src={user.avatarUrl} decorative />
			<div class="min-w-0 flex-1 basis-32">
				<p class="truncate font-semibold">{user.nickname}</p>
				{#if user.isAdmin}
					<p class="text-sm font-semibold text-cobalt">{labels.mark}</p>
				{/if}
			</div>
			{#if !user.isAdmin}
				<Button
					variant="secondary"
					aria-label={labels.promoteFor(user.nickname)}
					onclick={() => ask(user)}
				>
					{labels.promote}
				</Button>
			{/if}
		</div>
	{/snippet}
</AdminList>

{#if target}
	<ConfirmDialog
		bind:open={confirming}
		tone="primary"
		title={labels.confirmTitle(target.nickname)}
		description={labels.confirmDescription}
		confirmLabel={labels.promote}
		onConfirm={promote}
	/>
{/if}
