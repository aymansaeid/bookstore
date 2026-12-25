import { type KeyboardEvent, useEffect, useRef, useState } from 'react';
import { Trans, useTranslation } from 'react-i18next';

import { paths } from '@/app/paths';
import { storeInfo } from '@/app/storeInfo';
import {
  type ChatItem,
  type ChatLock,
  MAX_MESSAGE_LENGTH,
  useEfendiStore,
} from '@/features/assistant/efendiStore';
import { splitReply } from '@/features/assistant/replyText';
import { useSession } from '@/features/auth/session';
import { cx } from '@/shared/lib/cx';
import { formatCount } from '@/shared/lib/format';
import { Button, ButtonLink } from '@/shared/ui/Button/Button';
import { EffendiAvatar } from '@/shared/ui/EffendiAvatar/EffendiAvatar';
import { Icon } from '@/shared/ui/Icon/Icon';

import { EfendiBookCards } from './EfendiBookCards';
import styles from './EfendiConversation.module.css';

/** The character counter appears past this (spec: after 800 of 1000). */
const COUNTER_FROM = 800;
/** «تبقّى لك X رسائل» below this many. */
const REMAINING_WARNING = 5;
const THINKING_STEPS = ['thinking1', 'thinking2', 'thinking3', 'thinking4'] as const;
const THINKING_STEP_MS = 3500;
const SUGGESTIONS = ['s1', 's2', 's3'] as const;

/** Reply text as React text: «titles» in bold, new lines kept by CSS. Never HTML. */
function ReplyText({ text }: { text: string }) {
  return (
    <p className={styles.text}>
      {splitReply(text).map((part, index) =>
        part.title ? <b key={index}>{part.text}</b> : part.text,
      )}
    </p>
  );
}

/** «يبحث في المكتبة…» → «يقارن الطبعات…»: Efendi looks before answering (5–20 s). */
function Thinking() {
  const { t } = useTranslation('efendi', { keyPrefix: 'chat' });
  const [step, setStep] = useState(0);
  useEffect(() => {
    const timer = window.setInterval(() => {
      setStep((current) => Math.min(current + 1, THINKING_STEPS.length - 1));
    }, THINKING_STEP_MS);
    return () => {
      window.clearInterval(timer);
    };
  }, []);

  return (
    <div className={styles.efendiRow} role="status" aria-label={t('thinkingLabel')}>
      <EffendiAvatar size={32} className={styles.avatar} />
      <div className={cx(styles.efendi, styles.thinking)}>
        <span className={styles.dots} aria-hidden="true">
          <i />
          <i />
          <i />
        </span>
        <span>{t(THINKING_STEPS[step] ?? 'thinking4')}</span>
      </div>
    </div>
  );
}

/** WhatsApp when the store set its number, the phone otherwise. */
export function ContactButton({ variant = 'ghost' }: { variant?: 'ghost' | 'ink' }) {
  const { t } = useTranslation('efendi', { keyPrefix: 'chat' });
  return storeInfo.whatsAppUrl ? (
    <a
      href={storeInfo.whatsAppUrl}
      target="_blank"
      rel="noopener noreferrer"
      className={cx(styles.contact, variant === 'ink' && styles.contactInk)}
    >
      <Icon name="whatsapp" size={18} /> {t('whatsApp')}
    </a>
  ) : (
    <a href={storeInfo.phone.href} className={styles.contact}>
      <Icon name="phone" size={18} /> {t('call')}
    </a>
  );
}

/** Instead of the composer when Efendi can't take another question here. */
function LockNotice({ lock, onNewChat }: { lock: Exclude<ChatLock, null>; onNewChat: () => void }) {
  const { t } = useTranslation('efendi', { keyPrefix: 'chat' });
  if (lock === 'full') {
    return (
      <div className={styles.lock}>
        <p>
          <b>{t('fullTitle')}</b> {t('fullText')}
        </p>
        <Button variant="red" onClick={onNewChat}>
          <Icon name="plus" size={18} /> {t('newChat')}
        </Button>
      </div>
    );
  }
  return (
    <div className={styles.lock}>
      <p>
        <b>{lock === 'daily' ? t('dailyTitle') : t('breakTitle')}</b>{' '}
        {lock === 'daily' ? t('dailyText') : t('breakText')}
      </p>
      <div className={styles.lockActions}>
        <ContactButton variant="ink" />
        <ButtonLink to={paths.search} variant="ghost">
          {t('browse')}
        </ButtonLink>
      </div>
    </div>
  );
}

function Message({
  item,
  onRetry,
  busy,
}: {
  item: ChatItem;
  onRetry: (id: number) => void;
  busy: boolean;
}) {
  const { t } = useTranslation('efendi', { keyPrefix: 'chat' });

  if (item.role === 'user') {
    return (
      <div className={styles.userRow} data-item={item.id}>
        <p className={cx(styles.user, item.failed && styles.userFailed)}>
          <span className="sr-only">{t('you')} </span>
          {item.text}
        </p>
        {item.failed && (
          <div className={styles.failed} role="alert">
            <span>
              {item.failed === 'rateLimited' ? t('failedRateLimited') : t('failedNetwork')}
            </span>
            <button
              type="button"
              className={styles.retry}
              disabled={busy}
              onClick={() => {
                onRetry(item.id);
              }}
            >
              <Icon name="refresh" size={16} /> {t('retry')}
            </button>
          </div>
        )}
      </div>
    );
  }

  return (
    <div className={styles.efendiRow} data-item={item.id}>
      <EffendiAvatar size={32} className={styles.avatar} />
      <div className={cx(styles.efendi, item.books.length > 0 && styles.wide)}>
        <span className="sr-only">{t('efendiSays')} </span>
        <ReplyText text={item.text} />
        <EfendiBookCards books={item.books} />
        {item.retryOf !== undefined && (
          <button
            type="button"
            className={styles.retry}
            disabled={busy}
            onClick={() => {
              if (item.retryOf !== undefined) onRetry(item.retryOf);
            }}
          >
            <Icon name="refresh" size={16} /> {t('retry')}
          </button>
        )}
      </div>
    </div>
  );
}

interface EfendiConversationProps {
  /** Questions asked here are about this book (contextBookId). */
  contextBook?: { id: number; title: string } | null;
  /** Suggested questions on an empty chat (the page; the book panel has its own chips). */
  showSuggestions?: boolean;
  /** «page»: pinned above the bottom nav; «panel»: inside the book page's sheet. */
  variant: 'page' | 'panel';
}

/**
 * Messages and composer of «اسأل أفندي», on the real API (spec). Shared by
 * the /ask page and the book page's panel: both show the same conversation.
 */
export function EfendiConversation({
  contextBook = null,
  showSuggestions = true,
  variant,
}: EfendiConversationProps) {
  const { t } = useTranslation('efendi', { keyPrefix: 'chat' });
  const { customer } = useSession();
  const items = useEfendiStore((state) => state.items);
  const phase = useEfendiStore((state) => state.phase);
  const sending = useEfendiStore((state) => state.sending);
  const remaining = useEfendiStore((state) => state.remaining);
  const lock = useEfendiStore((state) => state.lock);
  const { restore, send, retry, newChat } = useEfendiStore.getState();
  const [draft, setDraft] = useState('');
  const logRef = useRef<HTMLDivElement>(null);
  const endRef = useRef<HTMLDivElement>(null);
  const last = items.at(-1);

  useEffect(() => {
    void useEfendiStore.getState().restore();
  }, []);

  // A new reply: show it from its first line. A new question: show the bottom.
  useEffect(() => {
    if (!last) return;
    const element = logRef.current?.querySelector(`[data-item="${String(last.id)}"]`);
    if (last.role === 'efendi' && element) element.scrollIntoView({ block: 'start' });
    else endRef.current?.scrollIntoView({ block: 'end' });
  }, [last]);

  const submit = (text: string) => {
    if (text.trim() === '' || sending || lock) return;
    void send(text, contextBook?.id ?? null);
    setDraft('');
  };

  const onKeyDown = (event: KeyboardEvent<HTMLTextAreaElement>) => {
    // Enter sends; Shift+Enter is a new line. Never while composing (IME).
    if (event.key === 'Enter' && !event.shiftKey && !event.nativeEvent.isComposing) {
      event.preventDefault();
      submit(draft);
    }
  };

  const empty = items.length === 0 && phase !== 'restoring';

  return (
    <div className={cx(styles.conversation, styles[variant])}>
      <div ref={logRef} className={styles.log} role="log" aria-live="polite" aria-label={t('log')}>
        {phase === 'restoring' && items.length === 0 && (
          <p className={styles.state} aria-busy="true">
            {t('restoring')}
          </p>
        )}
        {phase === 'restoreFailed' && (
          <div className={styles.state} role="alert">
            <p>{t('restoreFailed')}</p>
            <div className={styles.lockActions}>
              <Button variant="ghost" size="sm" onClick={() => void restore()}>
                {t('reload')}
              </Button>
              <Button variant="ghost" size="sm" onClick={newChat}>
                {t('newChat')}
              </Button>
            </div>
          </div>
        )}

        {empty && (
          <div className={styles.efendiRow}>
            <EffendiAvatar size={32} className={styles.avatar} />
            <div className={styles.efendi}>
              <p className={styles.text}>
                {customer?.firstName
                  ? t('welcomeName', { name: customer.firstName })
                  : t('welcome')}
              </p>
            </div>
          </div>
        )}

        {items.map((item) => (
          <Message key={item.id} item={item} onRetry={(id) => void retry(id)} busy={sending} />
        ))}
        {sending && !(last?.role === 'user' && last.failed) && <Thinking />}
        <div ref={endRef} className={styles.end} />
      </div>

      <div className={styles.dock}>
        {contextBook && (
          <p className={styles.about}>
            <Trans
              t={t}
              i18nKey="about"
              values={{ title: contextBook.title }}
              components={{ b: <b /> }}
            />
          </p>
        )}

        {lock ? (
          <LockNotice lock={lock} onNewChat={newChat} />
        ) : (
          <>
            {empty && showSuggestions && (
              <ul className={styles.suggestions} aria-label={t('suggestions')}>
                {SUGGESTIONS.map((key) => {
                  const question = t(key);
                  return (
                    <li key={key}>
                      <button
                        type="button"
                        className={styles.suggestion}
                        disabled={sending}
                        onClick={() => {
                          submit(question);
                        }}
                      >
                        {question}
                      </button>
                    </li>
                  );
                })}
              </ul>
            )}

            {remaining !== null && remaining < REMAINING_WARNING && (
              <p className={styles.remaining}>
                {t('remaining', { count: remaining, n: formatCount(remaining) })}
              </p>
            )}

            <form
              className={styles.composer}
              onSubmit={(event) => {
                event.preventDefault();
                submit(draft);
              }}
            >
              <label htmlFor={`efendi-input-${variant}`} className="sr-only">
                {t('inputLabel')}
              </label>
              <textarea
                id={`efendi-input-${variant}`}
                className={styles.input}
                rows={1}
                maxLength={MAX_MESSAGE_LENGTH}
                placeholder={sending ? t('sending') : t('placeholder')}
                value={draft}
                enterKeyHint="send"
                onChange={(event) => {
                  setDraft(event.target.value);
                }}
                onKeyDown={onKeyDown}
              />
              {draft.length > COUNTER_FROM && (
                <span
                  className={cx(
                    styles.counter,
                    draft.length >= MAX_MESSAGE_LENGTH && styles.counterFull,
                  )}
                  aria-live="polite"
                >
                  {t('counter', {
                    n: formatCount(draft.length),
                    max: formatCount(MAX_MESSAGE_LENGTH),
                  })}
                </span>
              )}
              <button
                type="submit"
                className={styles.send}
                disabled={sending || draft.trim() === ''}
                aria-label={t('send')}
              >
                <Icon name="send" size={20} />
              </button>
            </form>
          </>
        )}
        <p className={styles.note}>{t('note')}</p>
      </div>
    </div>
  );
}
