// Renders and downloads the recipe PDF (PROJECT §4.9). Imported dynamically from the recipe view,
// and it loads pdfmake and its font the same way, so none of it is in the initial bundle.
import { buildRecipeDocument, pdfFileName, type PdfModel } from './document';

/** The longest side of the embedded cover; a bigger photo only makes the file heavy. */
const MAX_COVER_SIDE = 1400;
const JPEG_QUALITY = 0.85;
const COVER_TIMEOUT_MS = 15_000;

export type PdfInput = Omit<PdfModel, 'cover'> & {
	/** URL of the cover image (served as WebP), if the recipe has one. */
	coverUrl: string | null;
};

/**
 * Loads `url` and re-encodes it as a JPEG data URL (PDF libraries can't embed WebP). Null when it
 * can't be loaded or decoded: the PDF is then made without the cover.
 */
export async function loadCoverAsJpeg(url: string): Promise<string | null> {
	try {
		const image = new Image();
		image.decoding = 'async';
		const loaded = new Promise<void>((resolve, reject) => {
			image.onload = () => resolve();
			image.onerror = () => reject(new Error('cover'));
		});
		image.src = url;
		await Promise.race([
			loaded,
			new Promise<never>((_, reject) =>
				setTimeout(() => reject(new Error('timeout')), COVER_TIMEOUT_MS)
			)
		]);
		const scale = Math.min(1, MAX_COVER_SIDE / Math.max(image.naturalWidth, image.naturalHeight));
		const canvas = document.createElement('canvas');
		canvas.width = Math.max(1, Math.round(image.naturalWidth * scale));
		canvas.height = Math.max(1, Math.round(image.naturalHeight * scale));
		const context = canvas.getContext('2d');
		if (!context) return null;
		// JPEG has no alpha: a transparent cover would turn black.
		context.fillStyle = '#ffffff';
		context.fillRect(0, 0, canvas.width, canvas.height);
		context.drawImage(image, 0, 0, canvas.width, canvas.height);
		return canvas.toDataURL('image/jpeg', JPEG_QUALITY);
	} catch {
		return null;
	}
}

function save(blob: Blob, name: string): void {
	const url = URL.createObjectURL(blob);
	const link = document.createElement('a');
	link.href = url;
	link.download = name;
	document.body.append(link);
	link.click();
	link.remove();
	setTimeout(() => URL.revokeObjectURL(url), 1000);
}

/** Builds the PDF for `input` and saves it as a download. Throws when the PDF can't be made. */
export async function downloadRecipePdf(input: PdfInput): Promise<void> {
	const { coverUrl, ...rest } = input;
	const [pdfMake, vfs, cover] = await Promise.all([
		import('pdfmake/build/pdfmake'),
		import('pdfmake/build/vfs_fonts'),
		coverUrl ? loadCoverAsJpeg(coverUrl) : Promise.resolve(null)
	]);
	const maker = pdfMake.default ?? pdfMake;
	maker.addVirtualFileSystem((vfs.default ?? vfs) as Record<string, string>);
	const model: PdfModel = { ...rest, cover };
	const blob = await maker.createPdf(buildRecipeDocument(model)).getBlob();
	save(blob, pdfFileName(model));
}
