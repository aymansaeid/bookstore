import { ApiError } from '@/shared/api/ApiError';
import { errorMessage } from '@/shared/api/errorMessages';
import type { BookFormat, ReaderLevel } from '@/shared/api/enums';

import { adminRequest } from '../session';

/** One row of the Excel file, as the server read it. Sent back unchanged to import it. */
export interface BookImportRow {
  rowNumber: number;
  isbn: string | null;
  title: string | null;
  subtitle: string | null;
  author: string | null;
  muhaqqiqs: string[];
  category: string | null;
  price: number | null;
  compareAtPrice: number | null;
  stock: number | null;
  format: BookFormat | null;
  pageCount: number | null;
  volumes: number | null;
  level: ReaderLevel | null;
  publisher: string | null;
  publicationYear: number | null;
  language: string | null;
  description: string | null;
  installmentsAllowed: boolean | null;
  visible: boolean | null;
  weightGrams: number | null;
  heightMm: number | null;
  widthMm: number | null;
  depthMm: number | null;
}

export type ImportStatus = 'New' | 'Update' | 'Unchanged' | 'Error';

export interface ImportPreviewRow {
  rowNumber: number;
  status: ImportStatus;
  bookId: number | null;
  title: string;
  /** Field names that would change, for an update. */
  changes: string[];
  errors: string[];
  warnings: string[];
  row: BookImportRow;
}

export interface ImportPreview {
  total: number;
  new: number;
  update: number;
  unchanged: number;
  errors: number;
  fileProblems: string[];
  newMuhaqqiqs: string[];
  rows: ImportPreviewRow[];
}

export interface ImportRowResult {
  rowNumber: number;
  outcome: 'Created' | 'Updated' | 'Unchanged' | 'Failed';
  bookId: number | null;
  title: string;
  error: string | null;
}

export interface CoverResult {
  isbn: string;
  bookId: number;
  title: string;
  isCover: boolean;
  /** The photo type, for a step-4 photo; null for a cover. */
  label: string | null;
  /** An earlier photo of the same type was swapped for this one. */
  replaced: boolean;
}

/** The server takes at most 50 rows per request; 25 keeps each one short. */
export const IMPORT_CHUNK = 25;

export const downloadImportTemplate = (signal?: AbortSignal) =>
  adminRequest<Blob>('/api/admin/books/import/template', {
    responseType: 'blob',
    ...(signal ? { signal } : {}),
  });

export function previewImport(file: File): Promise<ImportPreview> {
  const formData = new FormData();
  formData.append('file', file);
  return adminRequest<ImportPreview>('/api/admin/books/import/preview', {
    method: 'POST',
    formData,
  });
}

export const applyImport = (rows: BookImportRow[]) =>
  adminRequest<ImportRowResult[]>('/api/admin/books/import/apply', {
    method: 'POST',
    body: { rows },
  });

/** Without `label`: a cover. With one ("كعب الكتاب"): a gallery photo of that type. */
export function uploadCover(file: Blob, fileName: string, label?: string): Promise<CoverResult> {
  const formData = new FormData();
  formData.append('file', file, fileName);
  return adminRequest<CoverResult>('/api/admin/books/covers', {
    method: 'POST',
    formData,
    ...(label ? { query: { label } } : {}),
  });
}

/**
 * The import endpoints explain the problem in the message itself (which file,
 * which ISBN), in Arabic, for the admin only: show that. Anything else goes
 * through the usual table.
 */
export function importErrorMessage(error: unknown): string {
  if (error instanceof ApiError && error.code.startsWith('Import.') && error.detail)
    return error.detail;
  return errorMessage(error);
}

// ---------------------------------------------------------------------------
// Cover photos: phones take 4000px, 6–12 MB pictures. The server takes up to
// 5 MB and keeps 1600px at most, so shrink anything big here: faster uploads
// on a phone connection, and no "too large" errors.

const MAX_EDGE = 2400;
const MIN_SHORT_EDGE = 400;
const MAX_BYTES = 4.5 * 1024 * 1024;
const ACCEPTED = new Set(['image/jpeg', 'image/png', 'image/webp']);

/** An ISBN in a file name: 10 or 13 digits (X allowed last), hyphens ignored. */
export function isbnFromFileName(name: string): string | null {
  const base = name
    .replace(/\.[^.]+$/, '')
    .replace(/[٠-٩]/g, (d) => String(d.charCodeAt(0) - 0x0660));
  const head = base.split(/[_ (.]/)[0] ?? '';
  const digits = (text: string) => text.replace(/[^0-9Xx]/g, '').toUpperCase();
  const isIsbn = (value: string) => value.length === 10 || value.length === 13;

  // "…-2": a photo number, but only if what is left is still a whole ISBN
  // ("978-9953-52084-8" ends in its check digit, not a photo number).
  const suffix = /^(.*)-\d{1,2}$/.exec(head);
  const withoutSuffix = digits(suffix?.[1] ?? '');
  if (isIsbn(withoutSuffix)) return withoutSuffix;
  const whole = digits(head);
  return isIsbn(whole) ? whole : null;
}

/** "…-2.jpg", "… (2).jpg", "…_back.jpg": another photo of the book, not its cover. */
export function isExtraPhoto(name: string): boolean {
  const base = name.replace(/\.[^.]+$/, '').trim();
  if (/[_ (]/.test(base)) return true;
  const suffix = /^(.*)-\d{1,2}$/.exec(base);
  const isbn = suffix?.[1]?.replace(/[^0-9Xx]/g, '') ?? '';
  return isbn.length === 10 || isbn.length === 13;
}

export class UnreadablePhotoError extends Error {}

/** The photo, ready to upload: the original when small enough, else a smaller JPEG. */
export async function prepareCover(file: File): Promise<Blob> {
  if (ACCEPTED.has(file.type) && file.size <= MAX_BYTES) {
    // Small, but maybe huge in pixels (a PNG scan): only decode to check when needed.
    if (file.type === 'image/jpeg' || file.size < 1024 * 1024) return file;
  }

  let bitmap: ImageBitmap;
  try {
    bitmap = await createImageBitmap(file, { imageOrientation: 'from-image' });
  } catch {
    // HEIC from an iPhone on a browser that can't read it, or a broken file.
    throw new UnreadablePhotoError(file.name);
  }

  // A spine photo is long and narrow: shrinking its long edge to 2400px could
  // leave it under the server's 200px minimum width, so keep the short edge ≥ 400px.
  const longEdge = Math.max(bitmap.width, bitmap.height);
  const shortEdge = Math.min(bitmap.width, bitmap.height);
  const scale = Math.min(1, Math.max(MAX_EDGE / longEdge, MIN_SHORT_EDGE / shortEdge));
  if (scale === 1 && ACCEPTED.has(file.type) && file.size <= MAX_BYTES) {
    bitmap.close();
    return file;
  }

  const canvas = document.createElement('canvas');
  canvas.width = Math.round(bitmap.width * scale);
  canvas.height = Math.round(bitmap.height * scale);
  const context = canvas.getContext('2d');
  if (!context) throw new UnreadablePhotoError(file.name);
  context.fillStyle = '#fff'; // a transparent PNG becomes white, not black
  context.fillRect(0, 0, canvas.width, canvas.height);
  context.drawImage(bitmap, 0, 0, canvas.width, canvas.height);
  bitmap.close();

  for (const quality of [0.9, 0.8, 0.7]) {
    const blob = await new Promise<Blob | null>((resolve) => {
      canvas.toBlob(resolve, 'image/jpeg', quality);
    });
    if (blob && blob.size <= MAX_BYTES) return blob;
  }
  throw new UnreadablePhotoError(file.name);
}

/** "9789953520848 (2).HEIC" → "9789953520848 (2).jpg" when the photo was converted. */
export const uploadName = (file: File, prepared: Blob) =>
  prepared === file ? file.name : `${file.name.replace(/\.[^.]+$/, '')}.jpg`;
