import { useAssistantUsage } from '@/features/assistant/queries';
import { errorMessage } from '@/shared/api/errorMessages';
import { cx } from '@/shared/lib/cx';
import { formatCount } from '@/shared/lib/format';
import { EffendiAvatar } from '@/shared/ui/EffendiAvatar/EffendiAvatar';

import styles from './EfendiUsageCard.module.css';

/** Claude's bill is in dollars, not the store's lira. */
const usd = new Intl.NumberFormat('ar-EG', {
  style: 'currency',
  currency: 'USD',
  minimumFractionDigits: 2,
  maximumFractionDigits: 2,
});
const usdPrecise = new Intl.NumberFormat('ar-EG', {
  style: 'currency',
  currency: 'USD',
  minimumFractionDigits: 2,
  maximumFractionDigits: 4,
});
const monthName = new Intl.DateTimeFormat('ar-EG', {
  month: 'long',
  year: 'numeric',
  timeZone: 'UTC',
});

/** «2026-12» → «ديسمبر ٢٠٢٦». */
function formatMonth(month: string): string {
  const date = new Date(`${month}-01T00:00:00Z`);
  return Number.isNaN(date.getTime()) ? month : monthName.format(date);
}

/**
 * «استهلاك أفندي هذا الشهر» (GET /api/admin/assistant/usage): spend against
 * the monthly budget, questions asked, and the average cost of one.
 */
export function EfendiUsageCard() {
  const now = new Date();
  const usage = useAssistantUsage(now.getUTCFullYear(), now.getUTCMonth() + 1);
  const data = usage.data;
  const share = data && data.budgetUsd > 0 ? Math.min(data.spentUsd / data.budgetUsd, 1) : 0;
  const level = share >= 1 ? styles.full : share >= 0.8 ? styles.high : undefined;

  return (
    <section className={styles.card} aria-labelledby="efendi-usage-title">
      <div className={styles.head}>
        <EffendiAvatar size={36} />
        <div>
          <h2 id="efendi-usage-title" className={styles.title}>
            استهلاك أفندي هذا الشهر
          </h2>
          <p className={styles.sub}>
            {data ? formatMonth(data.month) : 'فاتورة Claude'} · بالدولار، لا من مبيعات المتجر
          </p>
        </div>
      </div>

      {usage.isError && !data ? (
        <p className={styles.muted} role="alert">
          {errorMessage(usage.error)}
        </p>
      ) : !data ? (
        <div className={styles.skeleton} aria-busy="true" aria-label="جارٍ تحميل الاستهلاك" />
      ) : (
        <>
          <p className={styles.amounts}>
            <b>{usd.format(data.spentUsd)}</b>
            <span>من {usd.format(data.budgetUsd)}</span>
          </p>
          <div
            className={cx(styles.track, level)}
            role="progressbar"
            aria-label="المصروف من ميزانية الشهر"
            aria-valuemin={0}
            aria-valuemax={100}
            aria-valuenow={Math.round(share * 100)}
          >
            <span style={{ inlineSize: `${String(share * 100)}%` }} />
          </div>
          <p className={styles.muted}>
            {share >= 1
              ? 'نفدت ميزانية الشهر: أفندي متوقف حتى بداية الشهر القادم أو رفع الميزانية.'
              : `المتبقي ${usd.format(data.remainingUsd)}`}
          </p>
          <dl className={styles.facts}>
            <div>
              <dt>الأسئلة</dt>
              <dd>{formatCount(data.questions)}</dd>
            </div>
            <div>
              <dt>المحادثات</dt>
              <dd>{formatCount(data.conversations)}</dd>
            </div>
            <div>
              <dt>متوسط كلفة السؤال</dt>
              <dd>
                {data.questions > 0 ? usdPrecise.format(data.averageCostPerQuestionUsd) : '—'}
              </dd>
            </div>
          </dl>
        </>
      )}
    </section>
  );
}
