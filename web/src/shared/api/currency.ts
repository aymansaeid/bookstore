/**
 * The currency the visitor sees prices in. Prices are kept in dollars on the
 * server, which converts them; the site never converts or computes a price
 * itself. It only says which currency it wants (X-Currency on every request)
 * and shows each response's own `currency`.
 */
export type CurrencyCode = 'TRY' | 'USD';

/** The visitor's explicit choice; without one the API's default for the language applies. */
export const CURRENCY_STORAGE_KEY = 'ke.currency';
export const CURRENCY_HEADER = 'X-Currency';

export const isCurrencyCode = (value: unknown): value is CurrencyCode =>
  value === 'TRY' || value === 'USD';

function readChoice(): CurrencyCode | null {
  try {
    const saved = window.localStorage.getItem(CURRENCY_STORAGE_KEY);
    return isCurrencyCode(saved) ? saved : null;
  } catch {
    return null;
  }
}

let chosen: CurrencyCode | null = typeof window === 'undefined' ? null : readChoice();
/** GET /api/store/currency's `current`: the default for this language. */
let fallback: CurrencyCode | null = null;
const listeners = new Set<() => void>();

function emit() {
  for (const listener of listeners) listener();
}

/** What requests ask for: the choice, else the API's default, else nothing (the API decides). */
export const getCurrency = (): CurrencyCode | null => chosen ?? fallback;

export function subscribeCurrency(listener: () => void): () => void {
  listeners.add(listener);
  return () => {
    listeners.delete(listener);
  };
}

/** The first visit's default, from the API. Never overrides a choice. */
export function setDefaultCurrency(code: string): void {
  if (!isCurrencyCode(code) || fallback === code) return;
  fallback = code;
  if (chosen === null) emit();
}

/** The visitor picked ₺ or $: remembered for later visits. */
export function chooseCurrency(code: CurrencyCode): void {
  chosen = code;
  try {
    window.localStorage.setItem(CURRENCY_STORAGE_KEY, code);
  } catch {
    // Not remembered: still used for this visit.
  }
  emit();
}

/** Test helper. */
export function resetCurrencyForTests(code: CurrencyCode | null = null): void {
  chosen = code;
  fallback = null;
}
