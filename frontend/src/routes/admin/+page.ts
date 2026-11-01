import { error } from '@sveltejs/kit';
import type { PageLoad } from './$types';

/** The panel exists only for admins (PROJECT §2.1): anyone else gets the ordinary not-found page, before any `/admin/*` request. */
export const load: PageLoad = async ({ parent }) => {
	const { me } = await parent();
	if (!me?.isAdmin) error(404, 'Not found');
};
