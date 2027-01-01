import { useTranslation } from 'react-i18next';

import { UI_LOCALE } from '@/app/locale';
import { formatCount } from '@/shared/lib/format';
import { Button } from '@/shared/ui/Button/Button';

import { useSwitchCurrency } from './currency';
import styles from './RateNotices.module.css';

/** The quote problem that means «no rate for lira right now». */
export const RATE_UNAVAILABLE = 'Currency.RateUnavailable';

/** «الدفع بالليرة غير متاح مؤقتاً، بدّل للدولار» with the button that does it. */
export function RateUnavailableNotice() {
  const { t } = useTranslation();
  const switchTo = useSwitchCurrency();
  return (
    <div className={styles.unavailable} role="alert">
      <p>{t('currency.rateUnavailable')}</p>
      <Button
        variant="ink"
        size="sm"
        onClick={() => {
          void switchTo('USD');
        }}
      >
        {t('currency.switchToUsd')}
      </Button>
    </div>
  );
}

/** Rates have 2 decimals: «٥٢٫٧٣» / «52.73». */
const rateFormat = new Intl.NumberFormat(UI_LOCALE, {
  minimumFractionDigits: 2,
  maximumFractionDigits: 2,
});

/**
 * Under a lira total: «الأسعار بالليرة حسب سعر صرف اليوم: 1$ = 52.73 ₺».
 * The rate is the quote's own; nothing is computed with it here.
 */
export function RateLine({
  currency,
  rate,
}: {
  currency: string;
  rate: number | null | undefined;
}) {
  const { t } = useTranslation();
  if (currency !== 'TRY' || rate === null || rate === undefined) return null;
  return (
    <p className={styles.rate}>
      {t('currency.rateLine')}{' '}
      <bdi dir="ltr">
        {formatCount(1)}$ = {rateFormat.format(rate)} ₺
      </bdi>
    </p>
  );
}
