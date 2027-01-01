import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';

import type { PagedResult } from '@/shared/api/types';

import { adminBookKeys } from '../books/queries';
import {
  type BookTranslation,
  type BookTranslationInput,
  type TranslationLanguage,
  translationKeys,
} from '../books/translations';
import { adminRequest, useAdminSession } from '../session';

export type DraftStatus = 'Pending' | 'Ready' | 'Failed' | 'Applied' | 'Discarded';

/** POST …/suggest: text for the form. Nothing is saved on the book. */
export interface TranslationSuggestion {
  bookId: number;
  language: TranslationLanguage;
  title: string;
  subtitle: string | null;
  author: string | null;
  description: string | null;
  editionLabel: string | null;
  highlights: string[];
  costUsd: number;
}

export interface TranslationSummary {
  enabled: boolean;
  workerEnabled: boolean;
  monthlyBudgetUsd: number;
  spentThisMonthUsd: number;
  budgetExhausted: boolean;
  pending: number;
  ready: number;
  failed: number;
  appliedThisMonth: number;
  books: number;
  missingEn: number;
  missingTr: number;
}

export interface TranslationDraft {
  id: number;
  bookId: number;
  bookTitle: string;
  language: TranslationLanguage;
  status: DraftStatus;
  overwrite: boolean;
  title: string | null;
  subtitle: string | null;
  author: string | null;
  description: string | null;
  editionLabel: string | null;
  highlights: string[];
  /** The Arabic changed after this was translated. */
  sourceChanged: boolean;
  /** The book already has a saved translation in this language. */
  bookHasTranslation: boolean;
  attempts: number;
  lastError: string | null;
  costUsd: number;
  createdAtUtc: string;
  translatedAtUtc: string | null;
  closedAtUtc: string | null;
}

export interface QueueResult {
  queued: number;
  requeued: number;
  alreadyQueued: number;
  alreadyTranslated: number;
  unknownBooks: number;
}

export interface ApplyReadyResult {
  applied: number;
  skippedSourceChanged: number;
  skippedInvalid: number;
  booksMissing: number;
  readyLeft: number;
}

export interface DraftFilter {
  status: DraftStatus;
  lang: TranslationLanguage | null;
  page: number;
}

const root = '/api/admin/translations';

export const machineTranslationApi = {
  summary: (signal?: AbortSignal) =>
    adminRequest<TranslationSummary>(`${root}/summary`, { signal }),
  /** 10–40 s: Claude translates the whole book text. */
  suggest: (bookId: number, language: TranslationLanguage) =>
    adminRequest<TranslationSuggestion>(`${root}/books/${String(bookId)}/${language}/suggest`, {
      method: 'POST',
    }),
  /** No body: every active book, en and tr, missing only. */
  queue: () => adminRequest<QueueResult>(`${root}/books/queue`, { method: 'POST' }),
  drafts: (filter: DraftFilter, signal?: AbortSignal) =>
    adminRequest<PagedResult<TranslationDraft>>(`${root}/drafts`, {
      query: {
        status: filter.status,
        lang: filter.lang ?? undefined,
        page: filter.page,
        pageSize: 20,
      },
      signal,
    }),
  /** No body: the machine text as is. With a body: the admin's corrected text. */
  apply: (id: number, edit?: BookTranslationInput) =>
    adminRequest<BookTranslation>(`${root}/drafts/${String(id)}/apply`, {
      method: 'POST',
      ...(edit ? { body: edit } : {}),
    }),
  applyReady: (max = 200) =>
    adminRequest<ApplyReadyResult>(`${root}/drafts/apply-ready`, {
      method: 'POST',
      body: { max },
    }),
  retry: (id: number) =>
    adminRequest<undefined>(`${root}/drafts/${String(id)}/retry`, { method: 'POST' }),
  discard: (id: number) =>
    adminRequest<undefined>(`${root}/drafts/${String(id)}/discard`, { method: 'POST' }),
};

export const machineTranslationKeys = {
  all: ['admin', 'machineTranslation'] as const,
  summary: ['admin', 'machineTranslation', 'summary'] as const,
  drafts: (filter: DraftFilter) => ['admin', 'machineTranslation', 'drafts', filter] as const,
};

/** Every 15 s while drafts are still being translated (spec). */
export function useTranslationSummary() {
  const { status } = useAdminSession();
  return useQuery({
    queryKey: machineTranslationKeys.summary,
    queryFn: ({ signal }) => machineTranslationApi.summary(signal),
    enabled: status === 'signedIn',
    staleTime: 10_000,
    refetchInterval: (query) => ((query.state.data?.pending ?? 0) > 0 ? 15_000 : false),
  });
}

export function useTranslationDrafts(filter: DraftFilter, refresh: boolean) {
  const { status } = useAdminSession();
  return useQuery({
    queryKey: machineTranslationKeys.drafts(filter),
    queryFn: ({ signal }) => machineTranslationApi.drafts(filter, signal),
    enabled: status === 'signedIn',
    placeholderData: keepPreviousData,
    // Pending drafts turn Ready in the background: follow them while any are left.
    refetchInterval: refresh ? 15_000 : false,
  });
}

/** Drafts, the summary, and wherever a book's translations show, after any change. */
export function useRefreshTranslations() {
  const queryClient = useQueryClient();
  return (bookId?: number) => {
    void queryClient.invalidateQueries({ queryKey: machineTranslationKeys.all });
    void queryClient.invalidateQueries({ queryKey: adminBookKeys.list });
    if (bookId !== undefined) {
      void queryClient.invalidateQueries({ queryKey: translationKeys.book(bookId) });
      void queryClient.invalidateQueries({ queryKey: adminBookKeys.detail(bookId) });
    }
    void queryClient.invalidateQueries({ queryKey: ['book'] });
    void queryClient.invalidateQueries({ queryKey: ['catalog'] });
  };
}

export function useSuggestTranslation(bookId: number, language: TranslationLanguage) {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: () => machineTranslationApi.suggest(bookId, language),
    // The spend moved: the summary's budget bar follows.
    onSettled: () => {
      void queryClient.invalidateQueries({ queryKey: machineTranslationKeys.summary });
    },
  });
}

/** Arabic for the two languages, in the admin's words. */
export const LANGUAGE_LABEL: Record<TranslationLanguage, string> = {
  en: 'الإنجليزية',
  tr: 'التركية',
};

export const STATUS_LABEL: Record<DraftStatus, string> = {
  Pending: 'قيد الترجمة',
  Ready: 'جاهزة',
  Failed: 'فشلت',
  Applied: 'طُبّقت',
  Discarded: 'متجاهلة',
};

/** $0.0031 → «‎$0.0031»: Claude's bill is in dollars. */
export function formatUsd(value: number, precise = false): string {
  return new Intl.NumberFormat('en-US', {
    style: 'currency',
    currency: 'USD',
    minimumFractionDigits: 2,
    maximumFractionDigits: precise ? 4 : 2,
  }).format(value);
}
