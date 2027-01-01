import { useState } from 'react';
import { useSearchParams } from 'react-router';

import { paths } from '@/app/paths';
import styles from '@/features/admin/components/admin.module.css';
import { AdminPageHeader } from '@/features/admin/components/AdminPageHeader';
import { DraftCard } from '@/features/admin/machineTranslation/DraftCard';
import {
  type ApplyReadyResult,
  type DraftStatus,
  formatUsd,
  machineTranslationApi,
  STATUS_LABEL,
  type TranslationSummary,
  useRefreshTranslations,
  useTranslationDrafts,
  useTranslationSummary,
} from '@/features/admin/machineTranslation/api';
import local from '@/features/admin/machineTranslation/MachineTranslation.module.css';
import { isApiError } from '@/shared/api/ApiError';
import { errorMessage } from '@/shared/api/errorMessages';
import { cx } from '@/shared/lib/cx';
import { formatCount } from '@/shared/lib/format';
import { Button } from '@/shared/ui/Button/Button';
import { Pagination } from '@/shared/ui/Pagination/Pagination';
import { Spark } from '@/shared/ui/Spark/Spark';
import { toast } from '@/shared/ui/toast/toastStore';

const STATUSES: readonly DraftStatus[] = ['Ready', 'Pending', 'Failed', 'Applied', 'Discarded'];
const LANGS = [
  { code: null, label: 'كل اللغات' },
  { code: 'en', label: 'الإنجليزية' },
  { code: 'tr', label: 'التركية' },
] as const;

const isStatus = (value: string | null): value is DraftStatus =>
  STATUSES.includes(value as DraftStatus);

/** Budget bar, what's missing, and where the queue stands. */
function Summary({ summary }: { summary: TranslationSummary }) {
  const share =
    summary.monthlyBudgetUsd > 0
      ? Math.min(summary.spentThisMonthUsd / summary.monthlyBudgetUsd, 1)
      : 0;
  const level = share >= 1 ? local.full : share >= 0.8 ? local.high : undefined;

  return (
    <section className={cx(styles.card, local.summary)} aria-labelledby="mt-summary">
      <h2 id="mt-summary" className={styles.cardTitle}>
        ميزانية هذا الشهر
      </h2>
      {!summary.enabled && <p className={local.warn}>الترجمة التلقائية متوقفة من الإعدادات.</p>}
      {summary.enabled && !summary.workerEnabled && (
        <p className={local.warn}>
          المترجم في الخلفية متوقف: «ترجم تلقائياً» في صفحة الكتاب يعمل، أما الترجمة الجماعية فتبقى
          في الانتظار.
        </p>
      )}
      <p className={local.amounts}>
        <b dir="ltr">{formatUsd(summary.spentThisMonthUsd)}</b>
        <span>
          من <span dir="ltr">{formatUsd(summary.monthlyBudgetUsd)}</span>
        </span>
      </p>
      <div
        className={cx(local.track, level)}
        role="progressbar"
        aria-label="المصروف من ميزانية الترجمة"
        aria-valuemin={0}
        aria-valuemax={100}
        aria-valuenow={Math.round(share * 100)}
      >
        <span style={{ inlineSize: `${String(share * 100)}%` }} />
      </div>
      {summary.budgetExhausted && <p className={local.warn}>نفدت ميزانية الترجمة لهذا الشهر.</p>}

      <dl className={local.counts}>
        <div>
          <dt>ناقص إنجليزي</dt>
          <dd>{formatCount(summary.missingEn)}</dd>
        </div>
        <div>
          <dt>ناقص تركي</dt>
          <dd>{formatCount(summary.missingTr)}</dd>
        </div>
        <div>
          <dt>قيد الترجمة</dt>
          <dd>{formatCount(summary.pending)}</dd>
        </div>
        <div>
          <dt>جاهزة</dt>
          <dd className={summary.ready > 0 ? local.hot : undefined}>
            {formatCount(summary.ready)}
          </dd>
        </div>
        <div>
          <dt>فشلت</dt>
          <dd>{formatCount(summary.failed)}</dd>
        </div>
        <div>
          <dt>طُبّقت هذا الشهر</dt>
          <dd>{formatCount(summary.appliedThisMonth)}</dd>
        </div>
      </dl>
      <p className={styles.muted}>من أصل {formatCount(summary.books)} كتاباً فعّالاً.</p>
    </section>
  );
}

/** «ترجم كل الكتب الناقصة» and «طبّق كل الجاهز», each with its own outcome. */
function BulkActions({ summary }: { summary: TranslationSummary }) {
  const refresh = useRefreshTranslations();
  const [confirming, setConfirming] = useState(false);
  const [queueing, setQueueing] = useState(false);
  const [applying, setApplying] = useState(false);
  const [left, setLeft] = useState(0);
  const missing = summary.missingEn + summary.missingTr;
  const canQueue = summary.enabled && !summary.budgetExhausted && missing > 0;

  const queue = async () => {
    setQueueing(true);
    try {
      const result = await machineTranslationApi.queue();
      const parts = [
        `أُضيف ${formatCount(result.queued + result.requeued)} إلى قائمة الترجمة`,
        result.alreadyQueued > 0 ? `${formatCount(result.alreadyQueued)} في القائمة أصلاً` : '',
        result.alreadyTranslated > 0 ? `${formatCount(result.alreadyTranslated)} مترجمة أصلاً` : '',
      ].filter(Boolean);
      toast.success(`${parts.join('، ')}.`);
      setConfirming(false);
      refresh();
    } catch (error) {
      toast.error(errorMessage(error));
    } finally {
      setQueueing(false);
    }
  };

  const applyReady = async () => {
    setApplying(true);
    try {
      const result: ApplyReadyResult = await machineTranslationApi.applyReady(200);
      const skipped = result.skippedSourceChanged + result.skippedInvalid + result.booksMissing;
      toast.success(
        `طُبّقت ${formatCount(result.applied)} ترجمة` +
          (skipped > 0 ? `، وتُركت ${formatCount(skipped)} للمراجعة اليدوية` : '') +
          '.',
      );
      setLeft(result.readyLeft);
      refresh();
    } catch (error) {
      toast.error(
        isApiError(error) && error.status === 409
          ? 'حدث تعديل في الوقت نفسه، اضغط مرة أخرى.'
          : errorMessage(error),
      );
    } finally {
      setApplying(false);
    }
  };

  return (
    <section className={cx(styles.card, local.bulk)} aria-labelledby="mt-bulk">
      <h2 id="mt-bulk" className={styles.cardTitle}>
        ترجمة جماعية
      </h2>

      {confirming ? (
        <div className={local.confirm} role="alert">
          <p>
            سيُترجم في الخلفية كل كتاب فعّال ينقصه نص:{' '}
            <b>{formatCount(summary.missingEn)} بالإنجليزية</b> و
            <b>{formatCount(summary.missingTr)} بالتركية</b>. لا يظهر شيء في الموقع قبل أن تطبّقه.
          </p>
          <div className={local.buttons}>
            <Button variant="ink" size="sm" disabled={queueing} onClick={() => void queue()}>
              {queueing ? 'جارٍ الإضافة…' : 'نعم، ترجمها'}
            </Button>
            <Button
              variant="ghost"
              size="sm"
              disabled={queueing}
              onClick={() => {
                setConfirming(false);
              }}
            >
              إلغاء
            </Button>
          </div>
        </div>
      ) : (
        <Button
          variant="ink"
          disabled={!canQueue}
          onClick={() => {
            setConfirming(true);
          }}
        >
          <Spark size={14} /> ترجم كل الكتب الناقصة
          {missing > 0 && ` (${formatCount(missing)})`}
        </Button>
      )}
      {missing === 0 && <p className={styles.muted}>كل الكتب الفعّالة مترجمة باللغتين.</p>}

      <Button
        variant="ghost"
        disabled={summary.ready === 0 || applying}
        onClick={() => void applyReady()}
      >
        {applying ? 'جارٍ التطبيق…' : `طبّق كل الجاهز (${formatCount(summary.ready)})`}
      </Button>
      {left > 0 && (
        <p className={local.left}>
          ما زال هناك {formatCount(left)} جاهزة.{' '}
          <button
            type="button"
            className={local.linkButton}
            disabled={applying}
            onClick={() => void applyReady()}
          >
            تابع التطبيق
          </button>
        </p>
      )}
      <p className={styles.muted}>
        «طبّق كل الجاهز» يأخذ فقط الكتب التي تنقصها تلك اللغة. ما تغيّر نصه العربي يبقى للمراجعة.
      </p>
    </section>
  );
}

/** «الترجمة التلقائية»: Claude's drafts for every book, reviewed and applied here. */
export default function AdminTranslationsPage() {
  const [params, setParams] = useSearchParams();
  const rawStatus = params.get('status');
  const status: DraftStatus = isStatus(rawStatus) ? rawStatus : 'Ready';
  const rawLang = params.get('lang');
  const lang = rawLang === 'en' || rawLang === 'tr' ? rawLang : null;
  const page = Math.max(Number(params.get('page')) || 1, 1);
  const summary = useTranslationSummary();
  const drafts = useTranslationDrafts(
    { status, lang, page },
    status === 'Pending' || (summary.data?.pending ?? 0) > 0,
  );

  const setFilter = (next: { status?: DraftStatus; lang?: string | null }) => {
    const query = new URLSearchParams(params);
    if (next.status) query.set('status', next.status);
    if (next.lang !== undefined) {
      if (next.lang) query.set('lang', next.lang);
      else query.delete('lang');
    }
    query.delete('page');
    setParams(query);
  };

  const hrefFor = (target: number) => {
    const query = new URLSearchParams(params);
    if (target > 1) query.set('page', String(target));
    else query.delete('page');
    const text = query.toString();
    return text ? `${paths.admin.translations}?${text}` : paths.admin.translations;
  };

  const counts: Partial<Record<DraftStatus, number>> = summary.data
    ? {
        Ready: summary.data.ready,
        Pending: summary.data.pending,
        Failed: summary.data.failed,
      }
    : {};

  return (
    <>
      <AdminPageHeader
        title="الترجمة التلقائية"
        meta={<span>يترجم Claude نصوص الكتب، ولا يظهر شيء في الموقع قبل أن تطبّقه.</span>}
      />

      {summary.data ? (
        <div className={local.top}>
          <Summary summary={summary.data} />
          <BulkActions summary={summary.data} />
        </div>
      ) : summary.isError ? (
        <div className={styles.empty} role="alert">
          <p>{errorMessage(summary.error)}</p>
        </div>
      ) : (
        <div className={styles.skeleton} aria-busy="true" aria-label="جارٍ التحميل" />
      )}

      <section className={local.drafts} aria-labelledby="mt-drafts">
        <h2 id="mt-drafts" className="sr-only">
          المسودات
        </h2>
        <div className={styles.filters} role="tablist" aria-label="حالة المسودة">
          {STATUSES.map((item) => (
            <button
              key={item}
              type="button"
              role="tab"
              aria-selected={item === status}
              className={cx(styles.filter, item === status && styles.filterOn)}
              onClick={() => {
                setFilter({ status: item });
              }}
            >
              {STATUS_LABEL[item]}
              {(counts[item] ?? 0) > 0 && ` (${formatCount(counts[item] ?? 0)})`}
            </button>
          ))}
        </div>
        <div className={styles.filters} role="group" aria-label="اللغة">
          {LANGS.map((item) => (
            <button
              key={item.label}
              type="button"
              aria-pressed={item.code === lang}
              className={cx(styles.filter, item.code === lang && styles.filterOn)}
              onClick={() => {
                setFilter({ lang: item.code });
              }}
            >
              {item.label}
            </button>
          ))}
        </div>

        {drafts.data ? (
          drafts.data.items.length === 0 ? (
            <div className={styles.empty}>
              <p>لا توجد مسودات «{STATUS_LABEL[status]}» هنا.</p>
            </div>
          ) : (
            <>
              <p className={styles.muted}>{formatCount(drafts.data.totalCount)} مسودة</p>
              <div className={cx(local.list, drafts.isPlaceholderData && styles.stale)}>
                {drafts.data.items.map((draft) => (
                  <DraftCard key={`${String(draft.id)}-${draft.status}`} draft={draft} />
                ))}
              </div>
              <Pagination
                page={drafts.data.page}
                totalPages={drafts.data.totalPages}
                hrefFor={hrefFor}
              />
            </>
          )
        ) : drafts.isError ? (
          <div className={styles.empty} role="alert">
            <p>{errorMessage(drafts.error)}</p>
            <Button variant="ghost" size="sm" onClick={() => void drafts.refetch()}>
              أعد المحاولة
            </Button>
          </div>
        ) : (
          <div className={styles.skeleton} aria-busy="true" aria-label="جارٍ تحميل المسودات" />
        )}
      </section>
    </>
  );
}
