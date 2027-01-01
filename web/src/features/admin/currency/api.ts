import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';

import { formatCount } from '@/shared/lib/format';

import { adminRequest, useAdminSession } from '../session';

/** One TCMB rate as it was fetched. */
export interface RateHistoryEntry {
  tryPerUsd: number;
  /** The bank's publication day (YYYY-MM-DD). */
  publishedOn: string;
  retrievedAtUtc: string;
}

/** GET /api/admin/currency. */
export interface CurrencyStatus {
  baseCurrency: string;
  /** TCMB's rate, before the margin; null before the first fetch. */
  marketRate: number | null;
  publishedOn: string | null;
  retrievedAtUtc: string | null;
  marginPercent: number;
  /** Pinned by the admin: used as is, without the margin. */
  manualRate: number | null;
  manualRateSetAtUtc: string | null;
  /** What customers pay at: market × (1 + margin), or the pinned rate. */
  effectiveRate: number | null;
  /** The bank's rate is older than it should be. */
  isStale: boolean;
  exampleUsd: number;
  exampleTry: number | null;
  history: RateHistoryEntry[];
}

export interface RefreshResult {
  outcome: 'Updated' | 'Unchanged';
  tryPerUsd: number;
  publishedOn: string;
}

const root = '/api/admin/currency';

export const adminCurrencyApi = {
  status: (signal?: AbortSignal) => adminRequest<CurrencyStatus>(root, { signal }),
  refresh: () => adminRequest<RefreshResult>(`${root}/refresh`, { method: 'POST' }),
  setMargin: (marginPercent: number) =>
    adminRequest<undefined>(`${root}/margin`, { method: 'PUT', body: { marginPercent } }),
  pin: (tryPerUsd: number) =>
    adminRequest<undefined>(`${root}/pin`, { method: 'PUT', body: { tryPerUsd } }),
  unpin: () => adminRequest<undefined>(`${root}/pin`, { method: 'DELETE' }),
};

export const adminCurrencyKeys = {
  status: ['admin', 'currency'] as const,
};

/** The rate page, and the «≈ X ₺ للزبون» previews under dollar prices. */
export function useAdminCurrency() {
  const { status } = useAdminSession();
  return useQuery({
    queryKey: adminCurrencyKeys.status,
    queryFn: ({ signal }) => adminCurrencyApi.status(signal),
    enabled: status === 'signedIn',
    staleTime: 60_000,
  });
}

/**
 * After a rate change: this page, and every storefront price (lira prices
 * follow the rate). Admin data is in dollars and stays as it is.
 */
export function useRateChanged() {
  const queryClient = useQueryClient();
  return () => {
    void queryClient.invalidateQueries({ queryKey: adminCurrencyKeys.status });
    void queryClient.invalidateQueries({ predicate: (query) => query.queryKey[0] !== 'admin' });
  };
}

export function useRefreshRate() {
  const changed = useRateChanged();
  return useMutation({ mutationFn: adminCurrencyApi.refresh, onSuccess: changed });
}

export function useSetMargin() {
  const changed = useRateChanged();
  return useMutation({ mutationFn: adminCurrencyApi.setMargin, onSuccess: changed });
}

export function usePinRate() {
  const changed = useRateChanged();
  return useMutation({ mutationFn: adminCurrencyApi.pin, onSuccess: changed });
}

export function useUnpinRate() {
  const changed = useRateChanged();
  return useMutation({ mutationFn: adminCurrencyApi.unpin, onSuccess: changed });
}

/** 52.7312 → «52.73»: rates read in Western digits, like the bank shows them. */
export const formatRate = (rate: number): string =>
  new Intl.NumberFormat('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 4 }).format(
    rate,
  );

/** $12.5 → «$12.50». */
export const formatUsd = (amount: number): string =>
  new Intl.NumberFormat('en-US', { style: 'currency', currency: 'USD' }).format(amount);

/**
 * What a customer paying in lira sees for a dollar amount: rounded up to a
 * whole lira, the way the store prices it. Only a preview; the server decides.
 */
export const customerLira = (usd: number, rate: number): number => Math.ceil(usd * rate);

/** «≈ ١٬٥٤١ ₺ للزبون», or nothing while the amount or the rate is missing. */
export function liraHint(
  value: string | number | null | undefined,
  rate: number | null | undefined,
) {
  if (rate === null || rate === undefined) return undefined;
  const usd = typeof value === 'number' ? value : Number((value ?? '').replace(',', '.'));
  if (!Number.isFinite(usd) || usd <= 0) return undefined;
  return `≈ ${formatCount(customerLira(usd, rate))} ₺ للزبون`;
}
