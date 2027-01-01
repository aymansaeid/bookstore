import { type QueryClient, useQuery, useQueryClient } from '@tanstack/react-query';
import { useSyncExternalStore } from 'react';

import {
  chooseCurrency,
  type CurrencyCode,
  getCurrency,
  setDefaultCurrency,
  subscribeCurrency,
} from '@/shared/api/currency';
import { apiRequest } from '@/shared/api/http';

/** GET /api/store/currency: the switcher's choices and today's rate. */
export interface CurrencyInfo {
  /** What this request showed prices in (the header, else the language's default). */
  current: string;
  baseCurrency: string;
  available: { code: string; symbol: string; decimals: number }[];
  tryPerUsd: number | null;
  rateDate: string | null;
}

export const currencyKeys = { info: ['store', 'currency'] as const };

/**
 * Asked once per visit. With no saved choice, its `current` becomes the
 * default every request then sends (ar/tr → TRY, en → USD).
 */
export function useCurrencyInfo() {
  return useQuery({
    queryKey: currencyKeys.info,
    queryFn: async ({ signal }) => {
      const info = await apiRequest<CurrencyInfo>('/api/store/currency', { signal });
      setDefaultCurrency(info.current);
      return info;
    },
    staleTime: 30 * 60_000,
  });
}

/** The currency requests ask for now; null until the API has said (it then decides). */
export function useCurrency(): CurrencyCode | null {
  return useSyncExternalStore(subscribeCurrency, getCurrency, () => null);
}

/**
 * Switch ₺ / $: remember it, drop what's on screen in the old currency and
 * fetch it again in the new one. Nothing is converted here. Admin data is
 * in dollars either way, so it stays.
 */
export async function switchCurrency(queryClient: QueryClient, code: CurrencyCode): Promise<void> {
  if (getCurrency() === code) return;
  const storefront = {
    predicate: (query: { queryKey: readonly unknown[] }) => query.queryKey[0] !== 'admin',
  };
  // Answers still on their way were asked in the old currency: drop them first.
  await queryClient.cancelQueries(storefront);
  chooseCurrency(code);
  await queryClient.resetQueries(storefront);
}

export function useSwitchCurrency() {
  const queryClient = useQueryClient();
  return (code: CurrencyCode) => switchCurrency(queryClient, code);
}
