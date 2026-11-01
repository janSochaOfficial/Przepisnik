// See https://svelte.dev/docs/kit/types#app.d.ts
declare global {
	namespace App {
		interface Error {
			code?: string;
		}
		// interface Locals {}
		// interface PageData {}
		interface PageState {
			/** Variant editor seed passed by "create a variant from the current selection" (F5). */
			variantDraft?: import('$lib/components/recipe-editor/draft').RecipeDraft;
			/** A recipe read from a web page (PROJECT §4.8), opened in the editor by the import dialog. */
			importDraft?: import('$lib/api/schema').components['schemas']['RecipeImportDraft'];
		}
		// interface Platform {}
	}
}

export {};
