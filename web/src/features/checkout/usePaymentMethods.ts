import { keepPreviousData, useQuery } from '@tanstack/react-query';

import { checkoutApi } from './api';

export const paymentMethodKeys = {
  all: ['payment-methods'] as const,
  detail: (countryCode: string | null, total: number | null) =>
    ['payment-methods', countryCode, total] as const,
};

/**
 * API §5d: asked again whenever the country or the quote total changes, so
 * cash on delivery shows as unavailable outside Turkey or above its limit.
 */
export function usePaymentMethods(countryCode: string | null, total: number | null) {
  return useQuery({
    queryKey: paymentMethodKeys.detail(countryCode, total),
    queryFn: ({ signal }) => checkoutApi.paymentMethods(countryCode, total, signal),
    enabled: total !== null,
    placeholderData: keepPreviousData,
    staleTime: 60_000,
  });
}
