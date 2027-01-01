import { useState } from 'react';

import styles from '@/features/admin/components/admin.module.css';
import { AdminPageHeader } from '@/features/admin/components/AdminPageHeader';
import {
  type CurrencyStatus,
  formatRate,
  formatUsd,
  usePinRate,
  useAdminCurrency,
  useRefreshRate,
  useSetMargin,
  useUnpinRate,
} from '@/features/admin/currency/api';
import { isApiError } from '@/shared/api/ApiError';
import { errorMessage } from '@/shared/api/errorMessages';
import { serverFieldErrors } from '@/shared/api/formErrors';
import { cx } from '@/shared/lib/cx';
import { formatCount, formatDateTime, formatPlainDate } from '@/shared/lib/format';
import { Button } from '@/shared/ui/Button/Button';
import { TextField } from '@/shared/ui/form/Field';
import { toast } from '@/shared/ui/toast/toastStore';

import local from './AdminCurrencyPage.module.css';

/** «12.5» or «12,5» → 12.5; anything else → null. */
const parseNumber = (text: string): number | null => {
  const value = Number(text.trim().replace(',', '.'));
  return text.trim() !== '' && Number.isFinite(value) ? value : null;
};

/** Bank rate, margin, the customers' rate and a worked example. */
function RateCard({ status }: { status: CurrencyStatus }) {
  const unpin = useUnpinRate();
  const pinned = status.manualRate !== null;

  return (
    <section className={cx(styles.card, local.rateCard)} aria-labelledby="rate-title">
      <h2 id="rate-title" className={styles.cardTitle}>
        السعر الذي يدفع به الزبائن
      </h2>

      {status.isStale && !pinned && (
        <p className={local.warn} role="alert">
          سعر البنك المركزي قديم ولم يتحدّث كما ينبغي. اضغط «تحديث الآن»، أو ثبّت سعراً يدوياً.
        </p>
      )}

      <p className={local.big}>
        <span className={local.bigLabel}>١ دولار =</span>
        <b dir="ltr">
          {status.effectiveRate === null ? '—' : `${formatRate(status.effectiveRate)} ₺`}
        </b>
        {pinned && <span className={local.badge}>سعر يدوي</span>}
      </p>

      <dl className={styles.facts}>
        <div>
          <dt>سعر البنك المركزي</dt>
          <dd>
            {status.marketRate === null ? (
              'لم يُجلب بعد'
            ) : (
              <>
                <span dir="ltr">{formatRate(status.marketRate)}</span>
                {status.publishedOn && (
                  <span className={styles.sub}>نُشر {formatPlainDate(status.publishedOn)}</span>
                )}
              </>
            )}
          </dd>
        </div>
        <div>
          <dt>الهامش</dt>
          <dd>
            {pinned ? (
              <span className={styles.muted}>لا يُطبّق على السعر اليدوي</span>
            ) : (
              `${formatCount(status.marginPercent)}٪`
            )}
          </dd>
        </div>
        {status.exampleTry !== null && (
          <div>
            <dt>مثال</dt>
            <dd>
              كتاب بـ <span dir="ltr">{formatUsd(status.exampleUsd)}</span> يراه الزبون بـ{' '}
              <b>{formatCount(status.exampleTry)} ₺</b>
            </dd>
          </div>
        )}
        {status.retrievedAtUtc && (
          <div>
            <dt>آخر جلب</dt>
            <dd>{formatDateTime(status.retrievedAtUtc)}</dd>
          </div>
        )}
        {pinned && status.manualRateSetAtUtc && (
          <div>
            <dt>ثُبّت في</dt>
            <dd>{formatDateTime(status.manualRateSetAtUtc)}</dd>
          </div>
        )}
      </dl>

      {pinned && (
        <Button
          variant="ghost"
          size="sm"
          disabled={unpin.isPending}
          onClick={() => {
            unpin.mutate(undefined, {
              onSuccess: () => {
                toast.success('أُلغي السعر اليدوي. عاد سعر البنك مع الهامش.');
              },
              onError: (error) => {
                toast.error(errorMessage(error));
              },
            });
          }}
        >
          {unpin.isPending ? 'جارٍ الإلغاء…' : 'إلغاء التثبيت والعودة لسعر البنك'}
        </Button>
      )}
    </section>
  );
}

/** «تحديث الآن»: fetch TCMB's rate now instead of waiting for the schedule. */
function RefreshCard() {
  const refresh = useRefreshRate();
  return (
    <section className={styles.card} aria-labelledby="refresh-title">
      <h2 id="refresh-title" className={styles.cardTitle}>
        سعر البنك المركزي
      </h2>
      <p className={styles.muted}>
        يُجلب السعر تلقائياً من البنك المركزي التركي كل يوم عمل. اضغط هنا إن أردته الآن.
      </p>
      <Button
        variant="ink"
        disabled={refresh.isPending}
        onClick={() => {
          refresh.mutate(undefined, {
            onSuccess: (result) => {
              toast.success(
                result.outcome === 'Updated'
                  ? `تحدّث السعر: ${formatRate(result.tryPerUsd)} (نُشر ${formatPlainDate(result.publishedOn)}).`
                  : `لا جديد: السعر ما زال ${formatRate(result.tryPerUsd)}.`,
              );
            },
            onError: (error) => {
              toast.error(errorMessage(error));
            },
          });
        }}
      >
        {refresh.isPending ? 'جارٍ التحديث…' : 'تحديث الآن'}
      </Button>
    </section>
  );
}

/** Margin 0–20 %: added on top of the bank rate to cover the bank's spread. */
function MarginForm({ current }: { current: number }) {
  const [text, setText] = useState(String(current));
  const save = useSetMargin();
  const value = parseNumber(text);
  const invalid = value === null || value < 0 || value > 20;
  const server = serverFieldErrors(save.error);

  return (
    <form
      noValidate
      className={styles.actionForm}
      onSubmit={(event) => {
        event.preventDefault();
        if (invalid) return;
        save.mutate(value, {
          onSuccess: () => {
            toast.success('حُفظ الهامش.');
          },
          onError: (error) => {
            if (!isApiError(error) || error.status !== 400) toast.error(errorMessage(error));
          },
        });
      }}
    >
      <h3 className={styles.actionTitle}>الهامش فوق سعر البنك</h3>
      <TextField
        label="الهامش (٪)"
        hint="بين ٠ و٢٠. الافتراضي ٢٪ لتغطية فرق التحويل."
        dir="ltr"
        inputMode="decimal"
        value={text}
        error={
          text.trim() !== '' && invalid
            ? 'أدخل رقماً بين ٠ و٢٠.'
            : (server.marginPercent ??
              (isApiError(save.error) && save.error.status === 400
                ? errorMessage(save.error)
                : undefined))
        }
        onChange={(event) => {
          setText(event.target.value);
        }}
      />
      <div className={styles.buttons}>
        <Button
          type="submit"
          variant="ink"
          size="sm"
          disabled={save.isPending || invalid || value === current}
        >
          {save.isPending ? 'جارٍ الحفظ…' : 'حفظ الهامش'}
        </Button>
      </div>
    </form>
  );
}

/** Pin a rate by hand (bank down, or a sharp move): used as is, no margin. */
function PinForm({ status }: { status: CurrencyStatus }) {
  const [text, setText] = useState('');
  const [confirming, setConfirming] = useState(false);
  const pin = usePinRate();
  const value = parseNumber(text);
  const invalid = value === null || value <= 0;

  return (
    <form
      noValidate
      className={styles.actionForm}
      onSubmit={(event) => {
        event.preventDefault();
        if (!invalid) setConfirming(true);
      }}
    >
      <h3 className={styles.actionTitle}>تثبيت سعر يدوي</h3>
      <TextField
        label="ليرة لكل دولار"
        hint={
          status.effectiveRate === null
            ? 'مثل 52.73'
            : `السعر الحالي للزبائن ${formatRate(status.effectiveRate)}`
        }
        dir="ltr"
        inputMode="decimal"
        value={text}
        error={text.trim() !== '' && invalid ? 'أدخل سعراً أكبر من صفر.' : undefined}
        onChange={(event) => {
          setText(event.target.value);
          setConfirming(false);
        }}
      />

      {confirming && value !== null ? (
        <div className={local.confirm} role="alert">
          <p>
            سيُستخدم هذا السعر (<b dir="ltr">{formatRate(value)}</b>) بدون هامش حتى تلغيه.
          </p>
          <div className={styles.buttons}>
            <Button
              variant="ink"
              size="sm"
              disabled={pin.isPending}
              onClick={() => {
                pin.mutate(value, {
                  onSuccess: () => {
                    toast.success('ثُبّت السعر. تتحدّث أسعار الليرة في المتجر الآن.');
                    setText('');
                    setConfirming(false);
                  },
                  onError: (error) => {
                    toast.error(errorMessage(error));
                  },
                });
              }}
            >
              {pin.isPending ? 'جارٍ التثبيت…' : 'نعم، ثبّته'}
            </Button>
            <Button
              variant="ghost"
              size="sm"
              disabled={pin.isPending}
              onClick={() => {
                setConfirming(false);
              }}
            >
              إلغاء
            </Button>
          </div>
        </div>
      ) : (
        <div className={styles.buttons}>
          <Button type="submit" variant="ghost" size="sm" disabled={invalid}>
            تثبيت السعر
          </Button>
        </div>
      )}
    </form>
  );
}

/** The last 30 rates; a table on desktop, stacked cards on phones. */
function History({ status }: { status: CurrencyStatus }) {
  const rows = status.history.slice(0, 30);
  return (
    <section className={styles.card} aria-labelledby="history-title">
      <h2 id="history-title" className={styles.cardTitle}>
        آخر الأسعار
      </h2>
      {rows.length === 0 ? (
        <p className={styles.muted}>لم يُجلب أي سعر بعد.</p>
      ) : (
        <table className={styles.table}>
          <thead>
            <tr>
              <th scope="col">تاريخ النشر</th>
              <th scope="col">ليرة لكل دولار</th>
              <th scope="col">وقت الجلب</th>
            </tr>
          </thead>
          <tbody>
            {rows.map((row) => (
              <tr key={`${row.publishedOn}|${row.retrievedAtUtc}`}>
                <td data-label="تاريخ النشر">{formatPlainDate(row.publishedOn)}</td>
                <td data-label="ليرة لكل دولار" className={styles.num}>
                  <span dir="ltr">{formatRate(row.tryPerUsd)}</span>
                </td>
                <td data-label="وقت الجلب">{formatDateTime(row.retrievedAtUtc)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </section>
  );
}

/**
 * «سعر الصرف»: prices are kept in dollars; lira customers pay at TCMB's
 * rate plus a margin, or at a rate the admin pins by hand.
 */
export default function AdminCurrencyPage() {
  const status = useAdminCurrency();

  return (
    <>
      <AdminPageHeader
        title="سعر الصرف"
        meta={
          <span>
            الأسعار محفوظة بالدولار، ومن يدفع بالليرة يرى السعر محوّلاً حسب سعر البنك المركزي مع
            الهامش. الطلبات القائمة لا تتغيّر.
          </span>
        }
      />

      {status.data ? (
        <div className={local.layout}>
          <RateCard status={status.data} />
          <div className={local.side}>
            <RefreshCard />
            <section className={styles.card} aria-labelledby="settings-title">
              <h2 id="settings-title" className={styles.cardTitle}>
                الإعدادات
              </h2>
              <MarginForm key={status.data.marginPercent} current={status.data.marginPercent} />
              <PinForm status={status.data} />
            </section>
          </div>
          <div className={local.wide}>
            <History status={status.data} />
          </div>
        </div>
      ) : status.isError ? (
        <div className={styles.empty} role="alert">
          <p>{errorMessage(status.error)}</p>
          <Button
            variant="ghost"
            size="sm"
            onClick={() => {
              void status.refetch();
            }}
          >
            إعادة المحاولة
          </Button>
        </div>
      ) : (
        <div className={styles.skeleton} aria-busy="true" aria-label="جارٍ التحميل" />
      )}
    </>
  );
}
