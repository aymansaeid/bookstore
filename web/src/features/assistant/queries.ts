import { useQuery } from '@tanstack/react-query';

import { assistantApi } from './api';
import { useEfendiStore } from './efendiStore';

export const assistantKeys = {
  status: ['assistant', 'status'] as const,
  usage: (year: number, month: number) => ['admin', 'assistant', 'usage', year, month] as const,
};

/** Asked once when the site loads, then kept for 5 minutes (spec). */
export function useAssistantStatus() {
  return useQuery({
    queryKey: assistantKeys.status,
    queryFn: ({ signal }) => assistantApi.status(signal),
    staleTime: 5 * 60_000,
    gcTime: 30 * 60_000,
    retry: 1,
  });
}

/**
 * Whether to show Efendi anywhere on the site. False while unknown, when the
 * API says it's off, and after a reply said the budget is spent, until the
 * status is fetched again.
 */
export function useEfendiAvailable(): boolean {
  const status = useAssistantStatus();
  const budgetExhaustedAt = useEfendiStore((state) => state.budgetExhaustedAt);
  if (status.data?.available !== true) return false;
  return status.dataUpdatedAt > budgetExhaustedAt;
}

/** Admin dashboard: Claude's spend this month, in USD. */
export function useAssistantUsage(year: number, month: number) {
  return useQuery({
    queryKey: assistantKeys.usage(year, month),
    queryFn: () => assistantApi.usage(year, month),
    staleTime: 60_000,
  });
}
