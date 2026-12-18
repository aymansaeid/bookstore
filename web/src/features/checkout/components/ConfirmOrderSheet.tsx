import { useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';

import type { ManualPaymentMethod, OrderChannel } from '@/shared/api/enums';
import { paymentMethodLabel } from '@/shared/api/enums';
import { formatCount } from '@/shared/lib/format';
import { Button } from '@/shared/ui/Button/Button';
import { Icon } from '@/shared/ui/Icon/Icon';

import styles from './ConfirmOrderSheet.module.css';

/** The confirm button stays locked this long, so a stray double tap can't order (API §5d). */
const LOCK_MS = 2000;

interface ConfirmOrderSheetProps {
  /** Already formatted, e.g. «٢٬٤٠٠ ₺». */
  total: string;
  method: ManualPaymentMethod;
  channel: OrderChannel;
  transferHoldHours: number;
  submitting: boolean;
  onConfirm: () => void;
  onClose: () => void;
}

/**
 * Step 3 of the confirmation (API §5d): «هل أنت متأكد؟», repeating the amount
 * and the payment method. A centred modal on wide screens, a bottom sheet on
 * phones. Mounted only while open.
 */
export function ConfirmOrderSheet({
  total,
  method,
  channel,
  transferHoldHours,
  submitting,
  onConfirm,
  onClose,
}: ConfirmOrderSheetProps) {
  const { t } = useTranslation('checkout', { keyPrefix: 'confirm' });
  const dialogRef = useRef<HTMLDialogElement>(null);
  const [unlocked, setUnlocked] = useState(false);

  useEffect(() => {
    const dialog = dialogRef.current;
    if (dialog && !dialog.open) dialog.showModal();
    const timer = window.setTimeout(() => {
      setUnlocked(true);
    }, LOCK_MS);
    return () => {
      window.clearTimeout(timer);
      dialog?.close();
    };
  }, []);

  const whatsApp = channel === 'WhatsApp';

  return (
    <dialog
      ref={dialogRef}
      className={styles.sheet}
      aria-labelledby="confirm-order-title"
      aria-describedby="confirm-order-text"
      onCancel={(event) => {
        // Esc: same as «رجوع», except while the order is being sent.
        event.preventDefault();
        if (!submitting) onClose();
      }}
    >
      <div className={styles.body}>
        <span className={styles.handle} aria-hidden="true" />
        <span className={styles.icon} aria-hidden="true">
          <Icon name={whatsApp ? 'whatsapp' : 'check'} size={26} />
        </span>
        <h2 id="confirm-order-title" className={styles.title}>
          {t('title')}
        </h2>
        <p id="confirm-order-text" className={styles.text}>
          {method === 'BankTransfer'
            ? t('transferText', { total, n: formatCount(transferHoldHours) })
            : t('codText', { total })}
        </p>

        <dl className={styles.facts}>
          <div>
            <dt>{t('amount')}</dt>
            <dd className={styles.amount}>{total}</dd>
          </div>
          <div>
            <dt>{t('method')}</dt>
            <dd>{paymentMethodLabel(method)}</dd>
          </div>
        </dl>

        {whatsApp && <p className={styles.note}>{t('whatsAppNote')}</p>}

        <div className={styles.actions}>
          <Button
            variant="red"
            className={styles.confirm}
            disabled={!unlocked || submitting}
            aria-busy={submitting || undefined}
            onClick={onConfirm}
          >
            {submitting ? (
              <>
                <span className={styles.spinner} aria-hidden="true" /> {t('sending')}
              </>
            ) : (
              <>
                <Icon name={whatsApp ? 'whatsapp' : 'check'} size={18} /> {t('yes')}
              </>
            )}
            {!unlocked && !submitting && <span className={styles.lock} aria-hidden="true" />}
          </Button>
          <Button variant="ghost" disabled={submitting} onClick={onClose}>
            {t('back')}
          </Button>
        </div>
      </div>
    </dialog>
  );
}
