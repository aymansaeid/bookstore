import { type ReactNode, useState } from 'react';
import { Link } from 'react-router';

import { paths } from '@/app/paths';
import {
  type BookTranslationInput,
  TRANSLATION_LIMITS as LIMITS,
  useBookTranslations,
} from '@/features/admin/books/translations';
import { isApiError } from '@/shared/api/ApiError';
import { errorMessage } from '@/shared/api/errorMessages';
import { cx } from '@/shared/lib/cx';
import { formatCount, formatDateTime } from '@/shared/lib/format';
import { Button } from '@/shared/ui/Button/Button';
import { FormAlert, TextAreaField, TextField } from '@/shared/ui/form/Field';
import { toast } from '@/shared/ui/toast/toastStore';

import {
  formatUsd,
  LANGUAGE_LABEL,
  machineTranslationApi,
  STATUS_LABEL,
  type TranslationDraft,
  useRefreshTranslations,
} from './api';
import styles from './MachineTranslation.module.css';

interface EditValues {
  title: string;
  subtitle: string;
  author: string;
  description: string;
  editionLabel: string;
  highlights: string;
}

const valuesOf = (draft: TranslationDraft): EditValues => ({
  title: draft.title ?? '',
  subtitle: draft.subtitle ?? '',
  author: draft.author ?? '',
  description: draft.description ?? '',
  editionLabel: draft.editionLabel ?? '',
  highlights: draft.highlights.join('\n'),
});

const orNull = (text: string) => (text.trim() === '' ? null : text.trim());

const inputOf = (values: EditValues): BookTranslationInput => ({
  title: values.title.trim(),
  subtitle: orNull(values.subtitle),
  author: orNull(values.author),
  description: orNull(values.description),
  editionLabel: orNull(values.editionLabel),
  highlights: values.highlights
    .split('\n')
    .map((line) => line.trim())
    .filter((line) => line !== ''),
});

/** One field: the Arabic and the translation side by side (stacked on phones). */
function Pair({ label, source, target }: { label: string; source: ReactNode; target: ReactNode }) {
  return (
    <div className={styles.pair}>
      <p className={styles.pairLabel}>{label}</p>
      <div className={styles.pairSource} lang="ar" dir="rtl">
        {source ?? <span className={styles.none}>—</span>}
      </div>
      <div className={styles.pairTarget} dir="ltr">
        {target ?? <span className={styles.none}>—</span>}
      </div>
    </div>
  );
}

function List({ items }: { items: readonly string[] }) {
  if (items.length === 0) return null;
  return (
    <ol className={styles.items}>
      {items.map((item, index) => (
        <li key={`${item}-${String(index)}`}>{item}</li>
      ))}
    </ol>
  );
}

/** «عدّل وطبّق»: the machine text, corrected by the admin, then applied. */
function EditForm({
  draft,
  busy,
  onCancel,
  onApply,
}: {
  draft: TranslationDraft;
  busy: boolean;
  onCancel: () => void;
  onApply: (input: BookTranslationInput) => void;
}) {
  const [values, setValues] = useState(() => valuesOf(draft));
  const [titleError, setTitleError] = useState<string>();
  const field = (name: keyof EditValues) => ({
    value: values[name],
    lang: draft.language,
    dir: 'ltr' as const,
    onChange: (event: { target: { value: string } }) => {
      setValues({ ...values, [name]: event.target.value });
      if (name === 'title') setTitleError(undefined);
    },
  });

  return (
    <form
      noValidate
      className={styles.edit}
      onSubmit={(event) => {
        event.preventDefault();
        if (values.title.trim() === '') {
          setTitleError('العنوان مطلوب.');
          return;
        }
        onApply(inputOf(values));
      }}
    >
      <TextField
        label="العنوان"
        required
        maxLength={LIMITS.title}
        error={titleError}
        {...field('title')}
      />
      <TextField label="العنوان الفرعي" maxLength={LIMITS.subtitle} {...field('subtitle')} />
      <TextField label="المؤلف" maxLength={LIMITS.author} {...field('author')} />
      <TextAreaField
        label="الوصف"
        rows={6}
        maxLength={LIMITS.description}
        {...field('description')}
      />
      <TextField label="اسم الطبعة" maxLength={LIMITS.editionLabel} {...field('editionLabel')} />
      <TextAreaField
        label="أبرز الموضوعات، سطر لكل موضوع"
        rows={Math.min(Math.max(draft.highlights.length, 3), 10)}
        {...field('highlights')}
      />
      <div className={styles.actions}>
        <Button type="submit" variant="ink" size="sm" disabled={busy}>
          {busy ? 'جارٍ التطبيق…' : 'طبّق الترجمة المعدّلة'}
        </Button>
        <Button variant="ghost" size="sm" onClick={onCancel} disabled={busy}>
          إلغاء
        </Button>
      </div>
    </form>
  );
}

/**
 * One machine translation waiting for the admin: the Arabic beside Claude's
 * text (stacked on phones), warnings, and what can be done with it.
 */
export function DraftCard({ draft }: { draft: TranslationDraft }) {
  const source = useBookTranslations(draft.bookId).data?.source;
  const refresh = useRefreshTranslations();
  const [editing, setEditing] = useState(false);
  const [busy, setBusy] = useState<'apply' | 'retry' | 'discard' | null>(null);
  const [sourceChanged, setSourceChanged] = useState(draft.sourceChanged);
  const [problem, setProblem] = useState<string | null>(null);
  const language = LANGUAGE_LABEL[draft.language];
  const ready = draft.status === 'Ready';
  const failed = draft.status === 'Failed';

  const run = async (kind: 'apply' | 'retry' | 'discard', input?: BookTranslationInput) => {
    setBusy(kind);
    setProblem(null);
    try {
      if (kind === 'apply') {
        await machineTranslationApi.apply(draft.id, input);
        toast.success(`طُبّقت الترجمة ${language} على «${draft.bookTitle}».`);
      } else if (kind === 'retry') {
        await machineTranslationApi.retry(draft.id);
        toast.success('أُعيدت إلى قائمة الترجمة.');
      } else {
        await machineTranslationApi.discard(draft.id);
        toast.success('تُجوهلت الترجمة.');
      }
      refresh(draft.bookId);
    } catch (error) {
      if (isApiError(error) && error.code === 'MachineTranslation.SourceChanged') {
        // The Arabic moved on: translate again, or correct by hand and apply.
        setSourceChanged(true);
        setProblem('تغيّر النص العربي بعد الترجمة. أعد الترجمة، أو عدّلها بنفسك ثم طبّقها.');
      } else {
        setProblem(errorMessage(error));
      }
    } finally {
      setBusy(null);
    }
  };

  return (
    <article className={styles.draft} aria-labelledby={`draft-${String(draft.id)}`}>
      <header className={styles.draftHead}>
        <div className={styles.draftTitle}>
          <h3 id={`draft-${String(draft.id)}`}>
            <Link to={`${paths.admin.book(draft.bookId)}?lang=${draft.language}#translations`}>
              {draft.bookTitle}
            </Link>
          </h3>
          <p className={styles.meta}>
            <span className={styles.lang} lang={draft.language}>
              {draft.language.toUpperCase()}
            </span>
            {language}
            {draft.translatedAtUtc && ` · تُرجمت ${formatDateTime(draft.translatedAtUtc)}`}
            {draft.costUsd > 0 && ` · ${formatUsd(draft.costUsd, true)}`}
          </p>
        </div>
        <span className={cx(styles.status, styles[`status${draft.status}`])}>
          {STATUS_LABEL[draft.status]}
        </span>
      </header>

      {(sourceChanged || draft.bookHasTranslation || draft.overwrite) && (
        <ul className={styles.flags}>
          {sourceChanged && <li className={styles.flagWarn}>النص العربي تغيّر بعد الترجمة</li>}
          {draft.bookHasTranslation && (
            <li className={styles.flagInfo}>للكتاب ترجمة محفوظة أصلاً</li>
          )}
          {draft.overwrite && <li className={styles.flagInfo}>تستبدل الترجمة المحفوظة</li>}
        </ul>
      )}

      {failed && draft.lastError && (
        <p className={styles.error} role="note">
          <b>سبب الفشل ({formatCount(draft.attempts)} محاولات):</b> {draft.lastError}
        </p>
      )}

      {draft.title !== null && !editing && (
        <div className={styles.compare}>
          <div className={styles.compareHead} aria-hidden="true">
            <span />
            <span>العربية</span>
            <span>{language}</span>
          </div>
          <Pair label="العنوان" source={source?.title} target={draft.title} />
          {(source?.subtitle ?? draft.subtitle) && (
            <Pair label="العنوان الفرعي" source={source?.subtitle} target={draft.subtitle} />
          )}
          <Pair label="المؤلف" source={source?.author} target={draft.author} />
          {(source?.editionLabel ?? draft.editionLabel) && (
            <Pair label="الطبعة" source={source?.editionLabel} target={draft.editionLabel} />
          )}
          <Pair
            label="الوصف"
            source={
              source?.description ? <p className={styles.long}>{source.description}</p> : null
            }
            target={draft.description ? <p className={styles.long}>{draft.description}</p> : null}
          />
          {(draft.highlights.length > 0 || (source?.highlights.length ?? 0) > 0) && (
            <Pair
              label="أبرز الموضوعات"
              source={<List items={source?.highlights ?? []} />}
              target={<List items={draft.highlights} />}
            />
          )}
        </div>
      )}

      {problem && <FormAlert>{problem}</FormAlert>}

      {editing ? (
        <EditForm
          draft={draft}
          busy={busy === 'apply'}
          onCancel={() => {
            setEditing(false);
          }}
          onApply={(input) => {
            void run('apply', input);
          }}
        />
      ) : (
        (ready || failed) && (
          <div className={styles.actions}>
            {ready && !sourceChanged && (
              <Button
                variant="ink"
                size="sm"
                disabled={busy !== null}
                onClick={() => void run('apply')}
              >
                {busy === 'apply' ? 'جارٍ التطبيق…' : 'طبّق'}
              </Button>
            )}
            {ready && (
              <Button
                variant="ghost"
                size="sm"
                disabled={busy !== null}
                onClick={() => {
                  setEditing(true);
                }}
              >
                عدّل وطبّق
              </Button>
            )}
            <Button
              variant="ghost"
              size="sm"
              disabled={busy !== null}
              onClick={() => void run('retry')}
            >
              {busy === 'retry' ? '…' : failed ? 'أعد المحاولة' : 'أعد الترجمة'}
            </Button>
            <Button
              variant="ghost"
              size="sm"
              className={styles.discard}
              disabled={busy !== null}
              onClick={() => void run('discard')}
            >
              {busy === 'discard' ? '…' : 'تجاهل'}
            </Button>
          </div>
        )
      )}
    </article>
  );
}
