import { Trans, useTranslation } from 'react-i18next';

import type { PaymentInstructions } from '@/features/checkout/types';
import { copyText } from '@/shared/lib/copyText';
import { formatCount, formatDateTime, formatMoney } from '@/shared/lib/format';
import { useNow } from '@/shared/lib/useNow';
import { Button } from '@/shared/ui/Button/Button';
import { Icon } from '@/shared/ui/Icon/Icon';
import { toast } from '@/shared/ui/toast/toastStore';

import styles from './PaymentInstructionsCard.module.css';

/** «TR00 0000 …» for reading; copied without spaces, as banking apps expect. */
const groupIban = (iban: string) =>
  iban
    .replace(/\s+/g, '')
    .replace(/(.{4})/g, '$1 ')
    .trim();

/** «1541» / «29.22»: what a banking app accepts in its amount field. */
const plainAmount = (amount: number, currency: string) =>
  amount.toFixed(currency === 'TRY' ? 0 : 2);

function CopyButton({ text, label, done }: { text: string; label: string; done: string }) {
  const { t } = useTranslation('orders', { keyPrefix: 'payment' });
  return (
    <Button
      variant="ghost"
      size="sm"
      className={styles.copy}
      onClick={() => {
        void copyText(text).then((copied) => {
          if (copied) toast.success(done);
          else toast.error(t('copyFailed'));
        });
      }}
    >
      <Icon name="copy" size={16} /> {label}
    </Button>
  );
}

/** «متبقٍ ٤٧ س ٥٩ د», ticking every 30 s; nothing once the deadline has passed. */
function Countdown({ dueAtUtc }: { dueAtUtc: string }) {
  const { t } = useTranslation('orders', { keyPrefix: 'payment' });
  const now = useNow(30_000);
  if (now === null) return null;
  const left = Date.parse(dueAtUtc) - now;
  if (!Number.isFinite(left) || left <= 0) return null;
  const minutes = Math.floor(left / 60_000);
  return (
    <span className={styles.countdown}>
      {t('timeLeft', {
        h: formatCount(Math.floor(minutes / 60)),
        m: formatCount(minutes % 60),
      })}
    </span>
  );
}

/**
 * What to do to pay a manual order (API §5d): the IBAN card while a transfer
 * is awaited, or the cash-on-delivery note. Shared by the success page and
 * order tracking. Renders nothing for other cases (paid, cancelled, card).
 */
export function PaymentInstructionsCard({ payment }: { payment: PaymentInstructions }) {
  const { t } = useTranslation('orders', { keyPrefix: 'payment' });
  const total = formatMoney(payment.total, payment.currency);

  if (payment.paymentMethod === 'BankTransfer' && payment.bankAccount) {
    const account = payment.bankAccount;
    const iban = account.iban.replace(/\s+/g, '');
    // The account's currency picks the IBAN (₺ order → lira account, $ → dollar one).
    const sendIn = account.currency === 'USD' ? 'USD' : payment.currency === 'USD' ? 'USD' : 'TRY';
    return (
      <section className={styles.card} aria-labelledby="transfer-title">
        <h2 id="transfer-title" className={styles.title}>
          <Icon name="bank" size={22} /> {t('transferTitle')}
        </h2>

        <div className={styles.amount}>
          <span>{t('amount')}</span>
          <b>{total}</b>
        </div>
        <p className={styles.text}>
          {sendIn === 'USD'
            ? t('transferInUSD', { amount: total })
            : t('transferInTRY', { amount: total })}
        </p>
        <CopyButton
          text={plainAmount(payment.total, sendIn)}
          label={t('copyAmount')}
          done={t('amountCopied')}
        />

        <dl className={styles.facts}>
          <div>
            <dt>{t('holder')}</dt>
            <dd>{account.accountHolder}</dd>
          </div>
          <div>
            <dt>{t('bank')}</dt>
            <dd>{account.bankName}</dd>
          </div>
          <div className={styles.ibanRow}>
            <dt>IBAN</dt>
            <dd>
              <code dir="ltr" className={styles.iban}>
                {groupIban(iban)}
              </code>
            </dd>
          </div>
          {account.swift && (
            <div>
              <dt>SWIFT</dt>
              <dd>
                <code dir="ltr" className={styles.mono}>
                  {account.swift}
                </code>
              </dd>
            </div>
          )}
        </dl>
        <CopyButton text={iban} label={t('copyIban')} done={t('ibanCopied')} />

        <p className={styles.reference}>
          <Icon name="doc" size={18} />
          <span>
            <Trans
              t={t}
              i18nKey="writeNumber"
              values={{ number: payment.transferDescription }}
              components={{ b: <b dir="ltr" className={styles.mono} /> }}
            />
          </span>
        </p>

        {payment.paymentDueAtUtc && (
          <p className={styles.deadline}>
            <Icon name="clock" size={18} />
            <span>
              {t('deadline', { date: formatDateTime(payment.paymentDueAtUtc) })}{' '}
              <Countdown dueAtUtc={payment.paymentDueAtUtc} />
            </span>
          </p>
        )}
        <p className={styles.muted}>{t('autoCancel')}</p>
      </section>
    );
  }

  if (
    payment.paymentMethod === 'CashOnDelivery' &&
    (payment.status === 'AwaitingConfirmation' || payment.status === 'Confirmed')
  ) {
    return (
      <section className={styles.card} aria-labelledby="cod-title">
        <h2 id="cod-title" className={styles.title}>
          <Icon name="cash" size={22} /> {t('codTitle')}
        </h2>
        <p className={styles.text}>
          {payment.status === 'Confirmed' ? t('codConfirmed', { total }) : t('codText', { total })}
        </p>
      </section>
    );
  }

  return null;
}
