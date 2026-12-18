import { useTranslation } from 'react-i18next';

import { type ManualPaymentMethod, paymentMethodLabel } from '@/shared/api/enums';
import { cx } from '@/shared/lib/cx';
import { formatCount } from '@/shared/lib/format';
import { Icon } from '@/shared/ui/Icon/Icon';

import type { PaymentMethodOption, PaymentMethods } from '../types';
import styles from './PaymentChoice.module.css';

/** Card stays hidden while the gateway is off; its code comes back with it. */
const manualOptions = (
  methods: PaymentMethods,
): (PaymentMethodOption & {
  method: ManualPaymentMethod;
})[] =>
  methods.methods.filter(
    (option): option is PaymentMethodOption & { method: ManualPaymentMethod } =>
      option.method === 'BankTransfer' || option.method === 'CashOnDelivery',
  );

interface PaymentChoiceProps {
  methods: PaymentMethods | undefined;
  loading: boolean;
  selected: ManualPaymentMethod | null;
  onSelect: (method: ManualPaymentMethod) => void;
  /** «اختر طريقة الدفع» after trying to continue without one. */
  error: string | null;
}

/**
 * «٣ الدفع» (spec 5.7): one radio card per method from /payment-methods.
 * Nothing is preselected; an unavailable method stays visible, disabled,
 * with the reason under it (API §5d).
 */
export function PaymentChoice({ methods, loading, selected, onSelect, error }: PaymentChoiceProps) {
  const { t } = useTranslation('checkout', { keyPrefix: 'payment' });

  if (!methods) {
    return loading ? (
      <div className={styles.skeleton} aria-busy="true" aria-label={t('loading')} />
    ) : (
      <p className={styles.error} role="alert">
        {t('loadFailed')}
      </p>
    );
  }

  const options = manualOptions(methods);
  if (options.length === 0) {
    return (
      <p className={styles.error} role="alert">
        {t('none')}
      </p>
    );
  }

  const hint = (method: ManualPaymentMethod) =>
    method === 'BankTransfer'
      ? t('transferHint', { n: formatCount(methods.transferHoldHours) })
      : t('codHint');

  return (
    <fieldset
      className={styles.options}
      aria-describedby={error ? 'payment-choice-error' : undefined}
      aria-invalid={error ? true : undefined}
    >
      <legend className="sr-only">{t('legend')}</legend>
      {options.map((option) => {
        const checked = option.available && option.method === selected;
        const reason = option.unavailableReason ?? 'Disabled';
        return (
          <label
            key={option.method}
            className={cx(
              styles.option,
              checked && styles.checked,
              !option.available && styles.disabled,
            )}
          >
            <input
              type="radio"
              name="payment-method"
              value={option.method}
              checked={checked}
              disabled={!option.available}
              onChange={() => {
                onSelect(option.method);
              }}
            />
            <span className={styles.radio} aria-hidden="true" />
            <span className={styles.icon} aria-hidden="true">
              <Icon name={option.method === 'BankTransfer' ? 'bank' : 'cash'} size={22} />
            </span>
            <span className={styles.body}>
              <span className={styles.name}>{paymentMethodLabel(option.method)}</span>
              <span className={styles.detail}>
                {option.available ? hint(option.method) : t(`unavailable.${reason}`)}
              </span>
            </span>
          </label>
        );
      })}
      {error && (
        <p id="payment-choice-error" className={styles.error} role="alert">
          {error}
        </p>
      )}
    </fieldset>
  );
}
