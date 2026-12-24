import { create } from 'zustand';

import { UI_LANGUAGE } from '@/app/locale';
import { subscribeSession, getSession } from '@/features/auth/session';
import type { BookSummary } from '@/features/catalog/types';
import { i18n } from '@/i18n';
import { isApiError } from '@/shared/api/ApiError';

import { assistantApi } from './api';
import type { AssistantReplyStatus } from './types';

/** Only the id is kept: the messages always come back from the API (spec). */
export const CONVERSATION_KEY = 'efendi.conversation';
/** «DailyLimitReached» closes the input for the rest of this browser session. */
const DAILY_LIMIT_KEY = 'efendi.dailyLimit';
export const MAX_MESSAGE_LENGTH = 1000;
/** Efendi searches the library before answering: 5–20 s is normal. */
export const REPLY_TIMEOUT_MS = 60_000;

export type FailReason = 'rateLimited' | 'network';

export interface UserItem {
  id: number;
  role: 'user';
  text: string;
  contextBookId: number | null;
  /** Set when the request failed: the message stays with «أعد المحاولة». */
  failed?: FailReason;
}

export interface EfendiItem {
  id: number;
  role: 'efendi';
  text: string;
  books: BookSummary[];
  status: AssistantReplyStatus;
  /** For «Unavailable» (or a timeout): the question «أعد المحاولة» sends again. */
  retryOf?: number;
}

export type ChatItem = UserItem | EfendiItem;

/** Why the input is closed: spent budget, the day's limit, or a full conversation. */
export type ChatLock = 'budget' | 'daily' | 'full' | null;

export type ChatPhase = 'idle' | 'restoring' | 'ready' | 'restoreFailed';

interface EfendiState {
  conversationId: string | null;
  items: ChatItem[];
  phase: ChatPhase;
  sending: boolean;
  /** Messages left in this conversation; null until the server says. */
  remaining: number | null;
  lock: ChatLock;
  /** When a reply said the budget is spent: hide Efendi until status is checked again. */
  budgetExhaustedAt: number;
  restore: () => Promise<void>;
  send: (text: string, contextBookId?: number | null) => Promise<void>;
  retry: (userItemId: number) => Promise<void>;
  newChat: () => void;
}

// ---------- storage (private mode and full storage must not break the chat) ----------

function read(storage: () => Storage, key: string): string | null {
  try {
    return storage().getItem(key);
  } catch {
    return null;
  }
}

function write(storage: () => Storage, key: string, value: string | null): void {
  try {
    if (value === null) storage().removeItem(key);
    else storage().setItem(key, value);
  } catch {
    // Not saved: the chat still works for this page.
  }
}

const local = () => window.localStorage;
const sessionStore = () => window.sessionStorage;
const today = () => new Date().toDateString();

export const savedConversationId = (): string | null => read(local, CONVERSATION_KEY);
const saveConversationId = (id: string | null) => {
  write(local, CONVERSATION_KEY, id);
};
const dailyLocked = () => read(sessionStore, DAILY_LIMIT_KEY) === today();

// ---------- request bookkeeping ----------

let nextId = 1;
let inflight: AbortController | null = null;
let restoring: Promise<void> | null = null;
/** Bumped by «محادثة جديدة» and sign-out: late answers to the old chat are dropped. */
let generation = 0;

function lockFor(status: AssistantReplyStatus): ChatLock {
  switch (status) {
    case 'BudgetExhausted':
      return 'budget';
    case 'DailyLimitReached':
      return 'daily';
    case 'ConversationFull':
      return 'full';
    default:
      return null;
  }
}

export const useEfendiStore = create<EfendiState>()((set, get) => {
  /** Sends one user message; on a vanished conversation starts a new one, once. */
  async function request(user: UserItem, retryOnNotFound = true): Promise<void> {
    const gen = generation;
    const controller = new AbortController();
    inflight = controller;
    // An object, so TypeScript sees the timer can change it.
    const timeout = { hit: false };
    const timer = globalThis.setTimeout(() => {
      timeout.hit = true;
      controller.abort();
    }, REPLY_TIMEOUT_MS);

    try {
      const reply = await assistantApi.send(
        {
          conversationId: get().conversationId,
          message: user.text,
          language: UI_LANGUAGE,
          contextBookId: user.contextBookId,
        },
        controller.signal,
      );
      if (gen !== generation) return;
      if (reply.conversationId) saveConversationId(reply.conversationId);

      const lock = lockFor(reply.status);
      if (lock === 'daily') write(sessionStore, DAILY_LIMIT_KEY, today());
      set((state) => ({
        conversationId: reply.conversationId ?? state.conversationId,
        remaining: reply.remainingMessages,
        lock: lock ?? state.lock,
        budgetExhaustedAt: lock === 'budget' ? Date.now() : state.budgetExhaustedAt,
        items: [
          ...state.items,
          {
            id: nextId++,
            role: 'efendi',
            text: reply.reply,
            books: reply.books,
            status: reply.status,
            ...(reply.status === 'Unavailable' ? { retryOf: user.id } : {}),
          },
        ],
      }));
    } catch (error) {
      if (gen !== generation) return;

      if (timeout.hit) {
        // Spec: a 60 s timeout is treated like «Unavailable»: Efendi's bubble + retry.
        set((state) => ({
          items: [
            ...state.items,
            {
              id: nextId++,
              role: 'efendi',
              text: i18n.t('chat.timeout', { ns: 'efendi' }),
              books: [],
              status: 'Unavailable',
              retryOf: user.id,
            },
          ],
        }));
        return;
      }
      if (error instanceof DOMException && error.name === 'AbortError') return;

      // 404 here is always Assistant.ConversationNotFound (the only 404 this endpoint has).
      if (retryOnNotFound && isApiError(error) && error.status === 404) {
        // Expired or belongs to another account: start over with the same question, once.
        saveConversationId(null);
        set({ conversationId: null, remaining: null });
        globalThis.clearTimeout(timer);
        await request(user, false);
        return;
      }

      const reason: FailReason =
        isApiError(error) && error.status === 429 ? 'rateLimited' : 'network';
      set((state) => ({
        items: state.items.map((item) =>
          item.id === user.id ? { ...item, failed: reason } : item,
        ),
      }));
    } finally {
      globalThis.clearTimeout(timer);
      if (inflight === controller) inflight = null;
    }
  }

  function reset(): void {
    generation += 1;
    inflight?.abort();
    inflight = null;
    restoring = null;
    saveConversationId(null);
    set((state) => ({
      conversationId: null,
      items: [],
      phase: 'ready',
      sending: false,
      remaining: null,
      // A new conversation doesn't bring back the day's limit or the budget.
      lock: dailyLocked() ? 'daily' : state.lock === 'budget' ? 'budget' : null,
    }));
  }

  // Signing out makes the conversation the account's: as a guest it would answer 404.
  let wasSignedIn = getSession().status === 'authenticated';
  subscribeSession(() => {
    const signedIn = getSession().status === 'authenticated';
    if (wasSignedIn && !signedIn) reset();
    wasSignedIn = signedIn;
  });

  return {
    conversationId: null,
    items: [],
    phase: 'idle',
    sending: false,
    remaining: null,
    lock: dailyLocked() ? 'daily' : null,
    budgetExhaustedAt: 0,

    restore() {
      if (restoring) return restoring;
      if (get().phase === 'ready') return Promise.resolve();

      const id = savedConversationId();
      if (!id) {
        set({ phase: 'ready' });
        return Promise.resolve();
      }

      const gen = generation;
      set({ phase: 'restoring', conversationId: id });
      restoring = assistantApi
        .conversation(id)
        .then((conversation) => {
          if (gen !== generation) return;
          set((state) => ({
            phase: 'ready',
            conversationId: conversation.conversationId,
            remaining: conversation.remainingMessages,
            lock: conversation.remainingMessages === 0 ? 'full' : state.lock,
            items: conversation.messages.map((message): ChatItem =>
              message.role === 'user'
                ? { id: nextId++, role: 'user', text: message.text, contextBookId: null }
                : {
                    id: nextId++,
                    role: 'efendi',
                    text: message.text,
                    books: message.books,
                    status: 'Answered',
                  },
            ),
          }));
        })
        .catch((error: unknown) => {
          if (gen !== generation) return;
          if (isApiError(error) && error.status === 404) {
            // Gone, or another account's: start with an empty page.
            saveConversationId(null);
            set({ phase: 'ready', conversationId: null });
          } else {
            set({ phase: 'restoreFailed' });
          }
        })
        .finally(() => {
          if (gen === generation) restoring = null;
        });
      return restoring;
    },

    async send(text, contextBookId = null) {
      const message = text.trim().slice(0, MAX_MESSAGE_LENGTH);
      if (message === '' || get().sending || get().lock) return;

      set({ sending: true });
      const gen = generation;
      // Restore first, so an earlier conversation's messages come before this one.
      if (get().phase !== 'restoreFailed') await get().restore();
      if (gen !== generation) return;

      const user: UserItem = { id: nextId++, role: 'user', text: message, contextBookId };
      set((state) => ({ items: [...state.items, user] }));
      try {
        await request(user);
      } finally {
        if (gen === generation) set({ sending: false });
      }
    },

    async retry(userItemId) {
      const state = get();
      const user = state.items.find(
        (item): item is UserItem => item.role === 'user' && item.id === userItemId,
      );
      if (!user || state.sending || state.lock) return;

      const gen = generation;
      set({
        sending: true,
        // The failed answer goes; the question stays, now waiting again.
        items: state.items
          .filter((item) => !(item.role === 'efendi' && item.retryOf === userItemId))
          .map((item) =>
            item.id === userItemId && item.role === 'user' ? { ...user, failed: undefined } : item,
          ),
      });
      try {
        await request({ ...user, failed: undefined });
      } finally {
        if (gen === generation) set({ sending: false });
      }
    },

    newChat: reset,
  };
});

/** Test helper: a fresh page load. */
export function resetEfendiStoreForTests(): void {
  generation += 1;
  inflight = null;
  restoring = null;
  nextId = 1;
  useEfendiStore.setState({
    conversationId: null,
    items: [],
    phase: 'idle',
    sending: false,
    remaining: null,
    lock: null,
    budgetExhaustedAt: 0,
  });
}
