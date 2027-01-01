import { keepPreviousData, useQuery } from '@tanstack/react-query';

import { checkoutApi } from './api';

export const paymentMethodKeys = {
  all: ['payment-methods'] as const,
  detail: (countryCode: string | null, total: number | null, currency: string | null) =>
    ['payment-methods', countryCode, total, currency] as const,
};

/**
 * API §5d: asked again whenever the country or the quote total changes, so
 * cash on delivery shows as unavailable outside Turkey or above its limit.
 */
export function usePaymentMethods(
  countryCode: string | null,
  total: number | null,
  /** The quote's currency: transfer needs an IBAN in it, cash on delivery is lira only. */
  currency: string | null,
) {
  return useQuery({
    queryKey: paymentMethodKeys.detail(countryCode, total, currency),
    queryFn: ({ signal }) => checkoutApi.paymentMethods(countryCode, total, currency, signal),
    enabled: total !== null,
    placeholderData: keepPreviousData,
    staleTime: 60_000,
  });
}
