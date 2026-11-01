// Admin panel fixtures (owned by A1): a stateful server for users, products and units.
import { me } from './auth';
import { problem, type MockHandlers, type MockReply } from './index';
import { profileMock } from './profile';
import type { Schemas } from './types';

export const adminMe: Schemas['Me'] = { ...me, nickname: 'szef', isAdmin: true };

const user = (id: string, nickname: string, isAdmin = false): Schemas['AdminUser'] => ({
	id: `00000000-0000-7000-8000-0000000d00${id}`,
	nickname,
	avatarUrl: null,
	isAdmin,
	createdAt: '2026-10-01T10:00:00Z'
});

const product = (
	id: string,
	name: string,
	over: Partial<Schemas['ProductRef']> = {}
): Schemas['ProductRef'] => ({
	id: `00000000-0000-7000-8000-0000000e00${id}`,
	name,
	category: 'other',
	measureKind: 'mass',
	displayClass: 'weight',
	hasSizes: false,
	allowHalf: false,
	gramsPerMl: null,
	gramsPerPiece: null,
	defaultPackageAmount: null,
	pieceForms: null,
	isVerified: true,
	...over
});

const forms = (one: string, few: string, many: string, fraction: string) => ({
	one,
	few,
	many,
	fraction
});

const can: Schemas['AdminUnit'] = {
	id: '00000000-0000-7000-8000-0000000f0001',
	name: 'puszka',
	forms: forms('puszka', 'puszki', 'puszek', 'puszki'),
	productId: '00000000-0000-7000-8000-0000000e0001',
	productName: 'pomidory',
	measureKind: 'mass',
	amount: 400,
	equals: { value: 400, unit: 'g' }
};

const cup: Schemas['AdminUnit'] = {
	id: '00000000-0000-7000-8000-0000000f0002',
	name: 'filiżanka',
	forms: forms('filiżanka', 'filiżanki', 'filiżanek', 'filiżanki'),
	productId: null,
	productName: null,
	measureKind: 'volume',
	amount: 150,
	equals: { value: 150, unit: 'ml' }
};

export type AdminServer = {
	handlers: MockHandlers;
	state: {
		users: Schemas['AdminUser'][];
		products: Schemas['ProductRef'][];
		units: Schemas['AdminUnit'][];
		/** Units whose amount can't change. */
		inUse: Set<string>;
	};
};

function paged<T>(all: T[], url: URL): MockReply {
	const page = Number(url.searchParams.get('page') ?? 1);
	const pageSize = Number(url.searchParams.get('pageSize') ?? 20);
	const items = all.slice((page - 1) * pageSize, page * pageSize);
	return { body: { items, page, pageSize, totalCount: all.length } };
}

/** An admin signed in, with a server the tests can read back. */
export function adminServer(extraUsers: Schemas['AdminUser'][] = []): AdminServer {
	const state: AdminServer['state'] = {
		users: [user('01', 'ania'), user('02', 'szef', true), user('03', 'zosia'), ...extraUsers],
		products: [
			product('01', 'pomidory'),
			product('02', 'pomidorki', { isVerified: false }),
			product('03', 'mleko', { measureKind: 'volume', displayClass: 'liquid' })
		],
		units: [structuredClone(can), structuredClone(cup)],
		inUse: new Set()
	};
	const contains = (text: string, url: URL) =>
		text.toLowerCase().includes((url.searchParams.get('q') ?? '').toLowerCase());

	const handlers: MockHandlers = {
		...profileMock(adminMe).handlers,
		'GET /admin/users': ({ url }) =>
			paged(
				state.users.filter((u) => contains(u.nickname, url)),
				url
			),
		'PUT /admin/users/:id/admin': ({ params }) => {
			const target = state.users.find((u) => u.id === params['id']);
			if (!target) return problem(404, 'user.not_found');
			target.isAdmin = true;
			return { body: target };
		},
		'GET /products': ({ url }) => ({ body: state.products.filter((p) => contains(p.name, url)) }),
		'PUT /admin/products/:id': ({ params, json }) => {
			const body = json as Schemas['ProductWrite'];
			const target = state.products.find((p) => p.id === params['id']);
			if (!target) return problem(404, 'product.not_found');
			if (state.products.some((p) => p.id !== target.id && p.name === body.name)) {
				return problem(409, 'product.duplicate');
			}
			if (body.measureKind !== target.measureKind) {
				return problem(400, 'product.invalid_combination', { errors: { measureKind: ['in_use'] } });
			}
			Object.assign(target, body, { isVerified: true });
			return { body: target };
		},
		'POST /admin/products/:id/merge': ({ params, json }) => {
			const { targetId } = json as { targetId: string };
			const source = state.products.find((p) => p.id === params['id']);
			const target = state.products.find((p) => p.id === targetId);
			if (!source || !target) return problem(404, 'product.not_found');
			if (source.measureKind !== target.measureKind)
				return problem(400, 'product.merge_incompatible');
			state.products = state.products.filter((p) => p.id !== source.id);
			return { status: 204 };
		},
		'GET /admin/units': ({ url }) =>
			paged(
				state.units.filter((u) => contains(u.name, url)),
				url
			),
		'PUT /admin/units/:id': ({ params, json }) => {
			const body = json as Schemas['CustomUnitWrite'];
			const target = state.units.find((u) => u.id === params['id']);
			if (!target) return problem(404, 'unit.not_found');
			if (state.units.some((u) => u.id !== target.id && u.name === body.name)) {
				return problem(400, 'validation.failed', { errors: { name: ['duplicate'] } });
			}
			if (body.equals.value !== target.amount && state.inUse.has(target.id)) {
				return problem(400, 'unit.in_use', { errors: { equals: ['unit.in_use'] } });
			}
			target.name = body.name;
			target.forms = body.forms;
			target.amount = body.equals.value;
			target.equals = { value: body.equals.value, unit: body.equals.unit };
			return { body: target };
		}
	};
	return { handlers, state };
}

/** Many users, for paging. */
export function manyUsers(count: number): Schemas['AdminUser'][] {
	return Array.from({ length: count }, (_, i) => {
		const n = String(i + 10);
		return user(n, `osoba${n}`);
	});
}
