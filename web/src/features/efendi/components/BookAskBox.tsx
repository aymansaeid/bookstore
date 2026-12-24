import { useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';

import { paths } from '@/app/paths';
import { MAX_MESSAGE_LENGTH, useEfendiStore } from '@/features/assistant/efendiStore';
import { useEfendiAvailable } from '@/features/assistant/queries';
import { EffendiAvatar } from '@/shared/ui/EffendiAvatar/EffendiAvatar';
import { Icon } from '@/shared/ui/Icon/Icon';
import { Spark } from '@/shared/ui/Spark/Spark';

import styles from './BookAskBox.module.css';
import { EfendiConversation } from './EfendiConversation';

const PRESETS = ['ask1', 'ask2', 'ask3'] as const;

interface BookAskBoxProps {
  book: { id: number; title: string };
}

/**
 * «اسأل أفندي عن هذا الكتاب…» (spec 5.3). The question goes with the book as
 * context, and the reply opens in a bottom sheet on phones, a side panel on
 * wider screens, without leaving the page. Hidden while Efendi is off.
 */
export function BookAskBox({ book }: BookAskBoxProps) {
  const { t } = useTranslation('book', { keyPrefix: 'purchase' });
  const { t: tChat } = useTranslation('efendi', { keyPrefix: 'chat' });
  const available = useEfendiAvailable();
  const sending = useEfendiStore((state) => state.sending);
  const dialogRef = useRef<HTMLDialogElement>(null);
  const [draft, setDraft] = useState('');

  if (!available) return null;

  const open = () => {
    if (!dialogRef.current?.open) dialogRef.current?.showModal();
  };
  const ask = (question: string) => {
    if (question.trim() === '') return;
    open();
    void useEfendiStore.getState().send(question, book.id);
  };
  const close = () => {
    dialogRef.current?.close();
  };

  return (
    <div className={styles.box}>
      <p className={styles.title}>
        <Spark size={15} /> {t('askTitle')}
      </p>
      <ul className={styles.chips}>
        {PRESETS.map((key) => {
          const question = t(key);
          return (
            <li key={key}>
              <button
                type="button"
                className={styles.chip}
                disabled={sending}
                onClick={() => {
                  ask(question);
                }}
              >
                {question}
              </button>
            </li>
          );
        })}
      </ul>
      <form
        className={styles.form}
        onSubmit={(event) => {
          event.preventDefault();
          ask(draft);
          setDraft('');
        }}
      >
        <label htmlFor="book-ask" className="sr-only">
          {t('askTitle')}
        </label>
        <input
          id="book-ask"
          className={styles.input}
          type="text"
          maxLength={MAX_MESSAGE_LENGTH}
          placeholder={t('askPlaceholder')}
          value={draft}
          enterKeyHint="send"
          onChange={(event) => {
            setDraft(event.target.value);
          }}
        />
        <button
          type="submit"
          className={styles.send}
          disabled={sending || draft.trim() === ''}
          aria-label={tChat('send')}
        >
          <Icon name="send" size={18} />
        </button>
      </form>

      <dialog ref={dialogRef} className={styles.panel} aria-labelledby="book-efendi-title">
        <header className={styles.head}>
          <span className={styles.handle} aria-hidden="true" />
          <EffendiAvatar size={40} online />
          <div className={styles.headText}>
            <h2 id="book-efendi-title" className={styles.name}>
              {tChat('name')}
            </h2>
            <Link to={paths.askEfendi} className={styles.full}>
              {tChat('openFull')}
            </Link>
          </div>
          <button
            type="button"
            className={styles.close}
            aria-label={tChat('close')}
            onClick={close}
          >
            <Icon name="x" size={22} />
          </button>
        </header>
        <EfendiConversation variant="panel" contextBook={book} showSuggestions={false} />
      </dialog>
    </div>
  );
}
