import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';

import { paths } from '@/app/paths';
import {
  type ManualPaymentMethod,
  type OrderChannel,
  paymentMethodLabel,
} from '@/shared/api/enums';
import { cx } from '@/shared/lib/cx';
import { countryName, formatCount, formatMoney } from '@/shared/lib/format';
import { Button } from '@/shared/ui/Button/Button';
import { Checkbox, FormAlert } from '@/shared/ui/form/Field';
import { Icon } from '@/shared/ui/Icon/Icon';
import type { IconName } from '@/shared/ui/Icon/icons';

import type { Quote } from '../types';
import styles from './OrderReview.module.css';
import { QuoteTotals } from './QuoteTotals';

export type ReviewSection = 'address' | 'shipping' | 'payment';

export interface ReviewDelivery {
  email: string;
  recipientName: string;
  phone: string;
  /** Street, details, city/state and postal code; empty for store pickup. */
  addressLines: string[];
  countryCode: string | null;
  pickup: boolean;
  shippingLabel: string;
  giftMessage: string | null;
}

interface OrderReviewProps {
  quote: Quote;
  /** The cart changed in another tab and the new quote isn't back yet. */
  stale: boolean;
  quantities: ReadonlyMap<number, number>;
  delivery: ReviewDelivery;
  method: ManualPaymentMethod;
  transferHoldHours: number;
  channel: OrderChannel;
  agreed: boolean;
  onAgree: (agreed: boolean) => void;
  onEdit: (section: ReviewSection) => void;
  onConfirm: () => void;
  error: string | null;
  busy: boolean;
}

function Block({
  title,
  icon,
  action,
  children,
}: {
  title: string;
  icon: IconName;
  action: ReactNode;
  children: ReactNode;
}) {
  return (
    <section className={styles.block}>
      <div className={styles.blockHead}>
        <h3 className={styles.blockTitle}>
          <Icon name={icon} size={18} /> {title}
        </h3>
        {action}
      </div>
      {children}
    </section>
  );
}

/**
 * Step 1 and 2 of the confirmation (API §5d): everything that will be
 * ordered, each part with «تعديل», then a checkbox that names the amount and
 * how it will be paid. «تأكيد الطلب» stays off until it is ticked.
 */
export function OrderReview({
  quote,
  stale,
  quantities,
  delivery,
  method,
  transferHoldHours,
  channel,
  agreed,
  onAgree,
  onEdit,
  onConfirm,
  error,
  busy,
}: OrderReviewProps) {
  const { t } = useTranslation('checkout', { keyPrefix: 'review' });
  const total = formatMoney(quote.total, quote.currency);
  const whatsApp = channel === 'WhatsApp';
  const canConfirm = agreed && !stale && quote.canCheckout && !busy;

  const edit = (section: ReviewSection, label: string) => (
    <button
      type="button"
      className={styles.edit}
      aria-label={t('editNamed', { section: label })}
      onClick={() => {
        onEdit(section);
      }}
    >
      {t('edit')}
    </button>
  );

  const confirmLabel = whatsApp ? t('confirmWhatsApp') : t('confirm');

  return (
    <div className={styles.review}>
      <div className={styles.main}>
        <div className={styles.intro}>
          <h2 className={styles.title}>{t('title')}</h2>
          <p className={styles.lead}>{t('lead')}</p>
        </div>

        <Block
          title={t('books', { n: formatCount(quote.lines.length) })}
          icon="book"
          action={
            <Link to={paths.cart} className={styles.edit}>
              {t('edit')}
            </Link>
          }
        >
          <ul className={cx(styles.items, stale && styles.stale)}>
            {quote.lines.map((line) => {
              const cover = line.coverThumbnailUrl ?? line.coverImageUrl;
              const quantity = quantities.get(line.bookId) ?? line.quantity;
              return (
                <li key={line.bookId} className={styles.item}>
                  <span className={styles.thumb}>
                    {cover && <img src={cover} alt="" width={44} height={64} loading="lazy" />}
                  </span>
                  <span className={styles.itemTitle}>
                    {line.title}
                    <span className={styles.qty}>
                      {t('quantity', { n: formatCount(quantity) })}
                    </span>
                  </span>
                  <span className={styles.itemTotal}>
                    {formatMoney(line.lineTotal, quote.currency)}
                  </span>
                </li>
              );
            })}
          </ul>
        </Block>

        <Block
          title={delivery.pickup ? t('pickup') : t('address')}
          icon={delivery.pickup ? 'pin' : 'home'}
          action={edit('address', delivery.pickup ? t('pickup') : t('address'))}
        >
          <address className={styles.address}>
            <b>{delivery.recipientName}</b>
            <span dir="ltr" className={styles.ltr}>
              {delivery.phone}
            </span>
            {delivery.pickup ? (
              <span>{t('pickupText')}</span>
            ) : (
              <>
                {delivery.addressLines.map((text) => (
                  <span key={text}>{text}</span>
                ))}
                {delivery.countryCode && <span>{countryName(delivery.countryCode)}</span>}
              </>
            )}
            <span dir="ltr" className={styles.ltr}>
              {delivery.email}
            </span>
          </address>
        </Block>

        <Block title={t('shipping')} icon="truck" action={edit('shipping', t('shipping'))}>
          <p className={styles.line}>{delivery.shippingLabel}</p>
          {delivery.giftMessage !== null && (
            <p className={styles.gift}>
              <Icon name="gift" size={16} />{' '}
              {delivery.giftMessage === '' ? t('giftWrap') : t('giftMessage')}
              {delivery.giftMessage !== '' && (
                <q className={styles.giftText}>{delivery.giftMessage}</q>
              )}
            </p>
          )}
        </Block>

        <Block
          title={t('payment')}
          icon={method === 'BankTransfer' ? 'bank' : 'cash'}
          action={edit('payment', t('payment'))}
        >
          <p className={styles.line}>
            <b>{paymentMethodLabel(method)}</b>
          </p>
          <p className={styles.muted}>
            {method === 'BankTransfer'
              ? t('transferNext', { n: formatCount(transferHoldHours) })
              : t('codNext')}
          </p>
          {whatsApp && <p className={styles.whatsApp}>{t('whatsAppNext')}</p>}
        </Block>
      </div>

      <aside className={styles.side} aria-labelledby="review-total-title">
        <h2 id="review-total-title" className={styles.sideTitle}>
          {t('total')}
        </h2>
        <QuoteTotals quote={quote} stale={stale} />

        <div className={styles.agree}>
          <Checkbox
            checked={agreed}
            onChange={(event) => {
              onAgree(event.target.checked);
            }}
          >
            {method === 'BankTransfer'
              ? t('agreeTransfer', { total, n: formatCount(transferHoldHours) })
              : t('agreeCod', { total })}
          </Checkbox>
        </div>

        {error && <FormAlert>{error}</FormAlert>}

        <Button variant="red" className={styles.confirm} disabled={!canConfirm} onClick={onConfirm}>
          <Icon name={whatsApp ? 'whatsapp' : 'check'} /> {confirmLabel}
        </Button>
        {!agreed && <p className={styles.hint}>{t('agreeHint')}</p>}
        <p className={styles.noCard}>
          <Icon name="shield" size={16} /> {t('noCharge')}
        </p>
      </aside>

      <div className={styles.mobileBar}>
        <div>
          <p className={styles.mobileLabel}>{t('total')}</p>
          <p className={styles.mobileTotal}>{total}</p>
        </div>
        <Button variant="red" size="sm" disabled={!canConfirm} onClick={onConfirm}>
          <Icon name={whatsApp ? 'whatsapp' : 'check'} size={16} /> {confirmLabel}
        </Button>
      </div>
    </div>
  );
}
