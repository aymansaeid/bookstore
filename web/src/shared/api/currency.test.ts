import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { customerLira, liraHint } from '@/features/admin/currency/api';
import {
  chooseCurrency,
  CURRENCY_STORAGE_KEY,
  getCurrency,
  resetCurrencyForTests,
  setDefaultCurrency,
  subscribeCurrency,
} from '@/shared/api/currency';
import { apiRequest } from '@/shared/api/http';

function mockFetch() {
  const fn = vi.fn(() => Promise.resolve(new Response('{}', { status: 200 })));
  vi.stubGlobal('fetch', fn);
  return fn;
}

const sentCurrency = (fn: ReturnType<typeof mockFetch>, call = 0) =>
  new Headers((fn.mock.calls[call] as unknown as [string, RequestInit])[1].headers).get(
    'X-Currency',
  );

// Tests run in node: a small in-memory localStorage stands in for the browser's.
const saved = new Map<string, string>();
beforeEach(() => {
  vi.stubGlobal('window', {
    localStorage: {
      getItem: (key: string) => saved.get(key) ?? null,
      setItem: (key: string, value: string) => saved.set(key, value),
    },
  });
});

afterEach(() => {
  vi.unstubAllGlobals();
  resetCurrencyForTests();
  saved.clear();
});

describe('currency choice', () => {
  it('asks for nothing until the API or the visitor says', async () => {
    const fetchMock = mockFetch();
    await apiRequest('/api/books');
    expect(getCurrency()).toBeNull();
    expect(sentCurrency(fetchMock)).toBeNull();
  });

  it('uses the API default, then the choice, and remembers the choice', async () => {
    const fetchMock = mockFetch();
    setDefaultCurrency('TRY');
    await apiRequest('/api/books');
    chooseCurrency('USD');
    await apiRequest('/api/books');
    expect(sentCurrency(fetchMock, 0)).toBe('TRY');
    expect(sentCurrency(fetchMock, 1)).toBe('USD');
    expect(saved.get(CURRENCY_STORAGE_KEY)).toBe('USD');
  });

  it('never lets the default override a choice', () => {
    const listener = vi.fn();
    const stop = subscribeCurrency(listener);
    chooseCurrency('USD');
    setDefaultCurrency('TRY');
    setDefaultCurrency('EUR');
    stop();
    expect(getCurrency()).toBe('USD');
    expect(listener).toHaveBeenCalledTimes(1);
  });
});

describe('admin lira preview', () => {
  it('rounds up to a whole lira', () => {
    expect(customerLira(12.5, 52.73)).toBe(660);
    expect(customerLira(10, 52.7)).toBe(527);
  });

  it('needs an amount and a rate', () => {
    expect(liraHint('12.50', 52.73)).toBe('≈ ٦٦٠ ₺ للزبون');
    expect(liraHint('12,5', 52.73)).toBe('≈ ٦٦٠ ₺ للزبون');
    expect(liraHint('', 52.73)).toBeUndefined();
    expect(liraHint('abc', 52.73)).toBeUndefined();
    expect(liraHint('12', null)).toBeUndefined();
  });
});
