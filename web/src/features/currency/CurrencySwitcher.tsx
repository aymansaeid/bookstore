import { useTranslation } from 'react-i18next';
import { useSearchParams } from 'react-router';

import { type CurrencyCode, isCurrencyCode } from '@/shared/api/currency';
import { cx } from '@/shared/lib/cx';

import { useCurrency, useCurrencyInfo, useSwitchCurrency } from './currency';
import styles from './CurrencySwitcher.module.css';

const SIGN: Record<CurrencyCode, string> = { TRY: '₺', USD: '$' };

/**
 * «₺ | $». Hidden while the API offers one currency (no exchange rate yet).
 * A price filter in the old currency would mean something else, so it's cleared.
 */
export function CurrencySwitcher({
  variant = 'header',
  className,
}: {
  variant?: 'header' | 'inline';
  className?: string;
}) {
  const { t } = useTranslation();
  const info = useCurrencyInfo().data;
  const current = useCurrency() ?? (info && isCurrencyCode(info.current) ? info.current : null);
  const switchTo = useSwitchCurrency();
  const [params, setParams] = useSearchParams();

  const choices = (info?.available ?? [])
    .map((choice) => choice.code)
    .filter((code): code is CurrencyCode => isCurrencyCode(code));
  if (choices.length < 2) return null;

  const pick = (code: CurrencyCode) => {
    if (code === current) return;
    if (params.has('minPrice') || params.has('maxPrice')) {
      const next = new URLSearchParams(params);
      next.delete('minPrice');
      next.delete('maxPrice');
      next.delete('page');
      setParams(next, { replace: true });
    }
    void switchTo(code);
  };

  return (
    <div
      className={cx(styles.switcher, styles[variant], className)}
      role="group"
      aria-label={t('currency.label')}
    >
      {choices.map((code) => (
        <button
          key={code}
          type="button"
          className={cx(styles.option, code === current && styles.on)}
          aria-pressed={code === current}
          title={t(`currency.${code}`)}
          onClick={() => {
            pick(code);
          }}
        >
          <span aria-hidden="true">{SIGN[code]}</span>
          <span className="sr-only">{t(`currency.${code}`)}</span>
        </button>
      ))}
    </div>
  );
}
