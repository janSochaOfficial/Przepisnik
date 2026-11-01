// The admin panel (PROJECT §2.1; owned by A1).
export const admin = {
	title: 'Panel administratora',
	tabsLabel: 'Sekcje panelu administratora',
	tabs: { users: 'Użytkownicy', products: 'Produkty', units: 'Jednostki' },
	pager: {
		label: 'Strony wyników',
		previous: 'Poprzednia',
		next: 'Następna',
		position: (page: number, pages: number) => `Strona ${page} z ${pages}`
	},
	users: {
		search: 'Szukaj po pseudonimie',
		empty: 'Nie znaleziono użytkowników',
		mark: 'Administrator',
		promote: 'Nadaj uprawnienia administratora',
		promoteFor: (nickname: string) => `Nadaj uprawnienia administratora: ${nickname}`,
		confirmTitle: (nickname: string) =>
			`Nadać uprawnienia administratora użytkownikowi ${nickname}?`,
		confirmDescription:
			'Będzie mógł edytować i scalać produkty, edytować jednostki i nadawać te uprawnienia innym. Nie można tego cofnąć w aplikacji.',
		promoted: (nickname: string) => `${nickname} ma teraz uprawnienia administratora.`
	},
	products: {
		search: 'Szukaj produktu',
		empty: 'Nie znaleziono produktów',
		limited: (limit: number) =>
			`Widać pierwsze ${limit} wyników. Zawęź wyszukiwanie, aby zobaczyć resztę.`,
		verified: 'zweryfikowany',
		editFor: (name: string) => `Edytuj produkt: ${name}`,
		mergeAction: 'Scal',
		mergeFor: (name: string) => `Scal produkt: ${name}`,
		editTitle: 'Edytuj produkt',
		editHint: 'Zapisanie oznacza produkt jako zweryfikowany.',
		pieceForms: 'Odmiana sztuk',
		pieceFormsHint: 'Opcjonalna. Uzupełnij wszystkie cztery formy albo żadnej.',
		kindInUse: 'Produkt jest już używany, więc nie można zmienić sposobu mierzenia.',
		saved: (name: string) => `Zapisano produkt „${name}”.`,
		mergeTitle: (name: string) => `Scal produkt „${name}”`,
		mergeHint: 'Przepisy, warianty, lodówki i listy zakupów zaczną używać wybranego produktu.',
		mergeTarget: 'Scal z produktem',
		mergeConfirmTitle: (source: string, target: string) => `Scalić „${source}” z „${target}”?`,
		mergeConfirmDescription: (source: string, target: string) =>
			`Wszystko, co używa produktu „${source}”, przejdzie na „${target}”, a „${source}” zostanie usunięty. Nie można tego cofnąć.`,
		mergeConfirm: 'Scal produkty',
		merged: (source: string, target: string) => `Scalono „${source}” z „${target}”.`
	},
	units: {
		search: 'Szukaj jednostki lub produktu',
		empty: 'Nie znaleziono jednostek',
		everyProduct: 'Dla każdego produktu',
		forProduct: (name: string) => `Dla produktu: ${name}`,
		definition: (name: string, amount: string, unit: string) => `1 ${name} = ${amount} ${unit}`,
		editFor: (name: string) => `Edytuj jednostkę: ${name}`,
		editTitle: 'Edytuj jednostkę',
		scope: 'Zakres',
		scopeHint: 'Zakresu nie można zmienić.',
		duplicate: 'W tym zakresie jest już jednostka o tej nazwie.',
		saved: (name: string) => `Zapisano jednostkę „${name}”.`
	}
} as const;
