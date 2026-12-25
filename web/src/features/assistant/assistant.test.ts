import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { endSessionLocally, resetSessionForTests } from '@/features/auth/session';

import {
  CONVERSATION_KEY,
  REPLY_TIMEOUT_MS,
  resetEfendiStoreForTests,
  useEfendiStore,
} from './efendiStore';
import { splitReply } from './replyText';

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' },
  });

const problem = (status: number, title: string) =>
  new Response(JSON.stringify({ status, title }), {
    status,
    headers: { 'Content-Type': 'application/problem+json' },
  });

const reply = (overrides: Record<string, unknown> = {}) => ({
  conversationId: 'c-1',
  status: 'Answered',
  reply: 'أنصحك بـ «الأربعون النووية».',
  books: [],
  remainingMessages: 39,
  ...overrides,
});

/** A Storage stand-in: the tests run in Node, without a browser. */
function memoryStorage(): Storage {
  const data = new Map<string, string>();
  return {
    get length() {
      return data.size;
    },
    clear: () => {
      data.clear();
    },
    getItem: (key) => data.get(key) ?? null,
    key: (index) => [...data.keys()][index] ?? null,
    removeItem: (key) => {
      data.delete(key);
    },
    setItem: (key, value) => {
      data.set(key, value);
    },
  };
}

let local: Storage;

function mockFetch(...responses: (Response | (() => Promise<Response>))[]) {
  const queue = [...responses];
  const fn = vi.fn<(url: string, init?: RequestInit) => Promise<Response>>(() => {
    const next = queue.shift();
    if (!next) throw new Error('unexpected fetch');
    return next instanceof Response ? Promise.resolve(next) : next();
  });
  vi.stubGlobal('fetch', fn);
  return fn;
}

function bodyOf(call: unknown[]): Record<string, unknown> {
  const body = (call[1] as RequestInit | undefined)?.body;
  return JSON.parse(typeof body === 'string' ? body : 'null') as Record<string, unknown>;
}

beforeEach(() => {
  local = memoryStorage();
  vi.stubGlobal('window', { localStorage: local, sessionStorage: memoryStorage() });
  // A known guest: no refresh call before the assistant's own requests.
  resetSessionForTests();
  endSessionLocally();
  resetEfendiStoreForTests();
});

afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

describe('splitReply', () => {
  it('marks «titles» and keeps everything else as plain text', () => {
    expect(splitReply('اقرأ «زاد المعاد» ثم «الأذكار».')).toEqual([
      { text: 'اقرأ ', title: false },
      { text: '«زاد المعاد»', title: true },
      { text: ' ثم ', title: false },
      { text: '«الأذكار»', title: true },
      { text: '.', title: false },
    ]);
  });

  it('never turns markup into anything but text', () => {
    const parts = splitReply('<img src=x onerror=alert(1)> «كتاب»');
    expect(parts[0]).toEqual({ text: '<img src=x onerror=alert(1)> ', title: false });
  });
});

describe('efendi store', () => {
  it('sends the first question without an id, then keeps the returned id', async () => {
    const fetch = mockFetch(json(200, reply()), json(200, reply({ reply: 'ثانياً' })));
    const store = useEfendiStore.getState();

    await store.send('سؤال أول', 12);
    expect(bodyOf(fetch.mock.calls[0] ?? [])).toMatchObject({
      conversationId: null,
      message: 'سؤال أول',
      contextBookId: 12,
    });
    expect(local.getItem(CONVERSATION_KEY)).toBe('c-1');

    await useEfendiStore.getState().send('سؤال ثانٍ');
    expect(bodyOf(fetch.mock.calls[1] ?? [])).toMatchObject({ conversationId: 'c-1' });
    expect(useEfendiStore.getState().items.map((item) => item.role)).toEqual([
      'user',
      'efendi',
      'user',
      'efendi',
    ]);
  });

  it('starts over once with the same question when the conversation is gone (404)', async () => {
    local.setItem(CONVERSATION_KEY, 'old');
    const fetch = mockFetch(
      json(200, {
        conversationId: 'old',
        language: 'ar',
        remainingMessages: 30,
        messages: [],
      }),
      problem(404, 'Assistant.ConversationNotFound'),
      json(200, reply({ conversationId: 'new' })),
    );

    await useEfendiStore.getState().send('سؤال');
    expect(bodyOf(fetch.mock.calls[1] ?? [])).toMatchObject({ conversationId: 'old' });
    expect(bodyOf(fetch.mock.calls[2] ?? [])).toMatchObject({
      conversationId: null,
      message: 'سؤال',
    });
    expect(local.getItem(CONVERSATION_KEY)).toBe('new');
  });

  it('does not resend by itself after 429, and keeps the question with a retry', async () => {
    const fetch = mockFetch(problem(429, 'RateLimited'));
    await useEfendiStore.getState().send('سؤال');
    expect(fetch).toHaveBeenCalledTimes(1);
    const [item] = useEfendiStore.getState().items;
    expect(item).toMatchObject({ role: 'user', failed: 'rateLimited' });
  });

  it('closes the input on the daily limit and on a full conversation', async () => {
    mockFetch(json(200, reply({ status: 'DailyLimitReached' })));
    await useEfendiStore.getState().send('سؤال');
    expect(useEfendiStore.getState().lock).toBe('daily');

    // A new browser session, no saved conversation.
    resetEfendiStoreForTests();
    local.clear();
    vi.stubGlobal('window', { localStorage: local, sessionStorage: memoryStorage() });
    mockFetch(json(200, reply({ status: 'ConversationFull', remainingMessages: 0 })));
    await useEfendiStore.getState().send('سؤال');
    expect(useEfendiStore.getState().lock).toBe('full');
  });

  it('offers a retry on «Unavailable» that sends the same question again', async () => {
    const fetch = mockFetch(
      json(200, reply({ status: 'Unavailable', reply: 'تعذّر الرد' })),
      json(200, reply()),
    );
    await useEfendiStore.getState().send('سؤال');
    const efendi = useEfendiStore.getState().items[1];
    expect(efendi).toMatchObject({ role: 'efendi', status: 'Unavailable' });
    const retryOf = efendi?.role === 'efendi' ? efendi.retryOf : undefined;
    expect(retryOf).toBeDefined();

    await useEfendiStore.getState().retry(retryOf ?? -1);
    expect(bodyOf(fetch.mock.calls[1] ?? [])).toMatchObject({ message: 'سؤال' });
    expect(useEfendiStore.getState().items.map((item) => item.role)).toEqual(['user', 'efendi']);
  });

  it('treats a 60 s wait like «Unavailable»', async () => {
    vi.useFakeTimers();
    mockFetch(
      () =>
        new Promise<Response>((_resolve, reject) => {
          // Rejects like fetch does when its signal aborts.
          const signal = fetchMock.mock.calls[0]?.[1]?.signal;
          signal?.addEventListener('abort', () => {
            reject(new DOMException('aborted', 'AbortError'));
          });
        }),
    );
    const fetchMock = vi.mocked(globalThis.fetch);

    const sending = useEfendiStore.getState().send('سؤال');
    await vi.advanceTimersByTimeAsync(REPLY_TIMEOUT_MS + 10);
    await sending;
    expect(useEfendiStore.getState().items[1]).toMatchObject({
      role: 'efendi',
      status: 'Unavailable',
    });
  });

  it('restores the conversation after a reload, and forgets one that is gone', async () => {
    local.setItem(CONVERSATION_KEY, 'c-9');
    mockFetch(
      json(200, {
        conversationId: 'c-9',
        language: 'ar',
        remainingMessages: 3,
        messages: [
          { role: 'user', text: 'سؤال', books: [], createdAtUtc: '2026-12-24T10:00:00Z' },
          { role: 'assistant', text: 'جواب', books: [], createdAtUtc: '2026-12-24T10:00:05Z' },
        ],
      }),
    );
    await useEfendiStore.getState().restore();
    expect(useEfendiStore.getState()).toMatchObject({ conversationId: 'c-9', remaining: 3 });
    expect(useEfendiStore.getState().items).toHaveLength(2);

    resetEfendiStoreForTests();
    local.setItem(CONVERSATION_KEY, 'gone');
    mockFetch(problem(404, 'Assistant.ConversationNotFound'));
    await useEfendiStore.getState().restore();
    expect(local.getItem(CONVERSATION_KEY)).toBeNull();
    expect(useEfendiStore.getState().items).toHaveLength(0);
  });

  it('«محادثة جديدة» forgets the id and the messages', async () => {
    mockFetch(json(200, reply()));
    await useEfendiStore.getState().send('سؤال');
    useEfendiStore.getState().newChat();
    expect(local.getItem(CONVERSATION_KEY)).toBeNull();
    expect(useEfendiStore.getState()).toMatchObject({ conversationId: null, items: [] });
  });
});
