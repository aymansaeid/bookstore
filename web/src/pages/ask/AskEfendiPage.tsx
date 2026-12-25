import { useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useSearchParams } from 'react-router';

import { paths } from '@/app/paths';
import { useEfendiStore } from '@/features/assistant/efendiStore';
import { useAssistantStatus } from '@/features/assistant/queries';
import { useSession } from '@/features/auth/session';
import { useBook } from '@/features/book/queries';
import { CartPeek, LibraryPeek } from '@/features/efendi/components/ContextPanels';
import { ContactButton, EfendiConversation } from '@/features/efendi/components/EfendiConversation';
import { ReaderProfileCard } from '@/features/efendi/components/ReaderProfileCard';
import { cx } from '@/shared/lib/cx';
import { Button, ButtonLink } from '@/shared/ui/Button/Button';
import { DocumentTitle } from '@/shared/ui/DocumentTitle';
import { EffendiAvatar } from '@/shared/ui/EffendiAvatar/EffendiAvatar';
import { Icon } from '@/shared/ui/Icon/Icon';
import { Spark } from '@/shared/ui/Spark/Spark';

import chat from './AskEfendiChat.module.css';
import styles from './AskEfendiPage.module.css';

/** «أفندي في استراحة الآن»: shown instead of the chat when the API says he's off. */
function OnBreak() {
  const { t } = useTranslation('efendi', { keyPrefix: 'chat' });
  return (
    <section className={cx(chat.frame, chat.break)} aria-labelledby="efendi-break">
      <EffendiAvatar size={72} />
      <h1 id="efendi-break" className={chat.breakTitle}>
        {t('breakTitle')}
      </h1>
      <p className={chat.breakText}>{t('breakText')}</p>
      <div className={chat.breakActions}>
        <ButtonLink to={paths.search} variant="ink">
          {t('browse')}
        </ButtonLink>
        <ContactButton />
      </div>
    </section>
  );
}

/**
 * «اسأل أفندي» (spec 5.2), on the Claude backend: three columns on wide
 * screens, the chat alone on phones with the context behind a toggle.
 * ?q= sends a first question once; ?book= asks about that book.
 */
export default function AskEfendiPage() {
  const { t } = useTranslation('efendi', { keyPrefix: 'page' });
  const { t: tChat } = useTranslation('efendi', { keyPrefix: 'chat' });
  const [params, setParams] = useSearchParams();
  const { status } = useSession();
  const assistant = useAssistantStatus();
  const [contextOpen, setContextOpen] = useState(false);
  const bookSlug = params.get('book') ?? '';
  const book = useBook(bookSlug);
  const contextBook = book.data ? { id: book.data.id, title: book.data.title } : null;
  const question = params.get('q')?.trim() ?? '';
  const asked = useRef(false);
  const available = assistant.data?.available === true;
  const newChat = useEfendiStore((state) => state.newChat);

  // ?q= from older links: send it once, then drop it so a refresh doesn't ask again.
  useEffect(() => {
    if (!available || question === '' || asked.current) return;
    if (bookSlug !== '' && !book.data) return; // wait for the book, so it goes as context
    asked.current = true;
    void useEfendiStore.getState().send(question, book.data?.id ?? null);
    const next = new URLSearchParams(params);
    next.delete('q');
    setParams(next, { replace: true });
  }, [available, question, bookSlug, book.data, params, setParams]);

  return (
    <div className={cx('wrap', styles.page)}>
      <DocumentTitle title={t('title')} />

      <aside className={styles.history} aria-labelledby="history-title">
        <Button variant="ink" className={styles.newChat} onClick={newChat} disabled={!available}>
          <Icon name="plus" size={18} /> {tChat('newChat')}
        </Button>
        <h2 id="history-title" className={styles.historyTitle}>
          {t('history')}
        </h2>
        <p className={styles.historyEmpty}>{t('historyText')}</p>
        <div className={styles.soon}>
          <Spark size={16} />
          <p>{t('historySoon')}</p>
        </div>
        {status === 'authenticated' && (
          <ButtonLink to={paths.account.chats} variant="ghost" size="sm">
            {t('myChats')}
          </ButtonLink>
        )}
      </aside>

      {assistant.isPending ? (
        <div className={styles.loading} aria-busy="true" aria-label={t('loading')} />
      ) : !available ? (
        <OnBreak />
      ) : (
        <section className={chat.frame} aria-labelledby="efendi-title">
          <header className={chat.head}>
            <EffendiAvatar size={44} online />
            <div>
              <h1 id="efendi-title" className={chat.name}>
                {tChat('name')}
              </h1>
              <p className={chat.status}>{tChat('online')}</p>
            </div>
            <Button
              variant="ghost"
              size="sm"
              className={chat.newChat}
              aria-label={tChat('newChat')}
              onClick={newChat}
            >
              <Icon name="plus" size={16} />
              <span className={chat.newChatText}>{tChat('newChat')}</span>
            </Button>
          </header>
          <EfendiConversation variant="page" contextBook={contextBook} />
        </section>
      )}

      <aside className={cx(styles.context, contextOpen && styles.open)} aria-label={t('context')}>
        <button
          type="button"
          className={styles.contextToggle}
          aria-expanded={contextOpen}
          aria-controls="efendi-context"
          onClick={() => {
            setContextOpen((open) => !open);
          }}
        >
          <span>{t('contextToggle')}</span>
          <Icon name="arrow" size={16} className={styles.chevron} />
        </button>
        <div id="efendi-context" className={styles.contextBody}>
          <ReaderProfileCard />
          <LibraryPeek />
          <CartPeek />
        </div>
      </aside>
    </div>
  );
}
