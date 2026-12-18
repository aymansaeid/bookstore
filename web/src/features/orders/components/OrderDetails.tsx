import { useQuery } from '@tanstack/react-query';
import type { TFunction } from 'i18next';
import { useRef, useState } from 'react';
import { Trans, useTranslation } from 'react-i18next';

import { ordersApi } from '@/features/orders/api';
import { returnsUrl } from '@/features/orders/links';
import type { OrderLookup, PublicOrder } from '@/features/orders/types';
import { isManualPayment, orderStatusInfo, paymentMethodLabel } from '@/shared/api/enums';
import { formatDate } from '@/shared/lib/format';
import { Button, ButtonLink } from '@/shared/ui/Button/Button';
import { StatusBadge } from '@/shared/ui/StatusBadge/StatusBadge';
import { toast } from '@/shared/ui/toast/toastStore';

import { CancelOrderDialog } from './CancelOrderDialog';
import styles from './OrderDetails.module.css';
import { OrderDocumentsDialog } from './OrderDocumentsDialog';
import { OrderProgress } from './OrderProgress';
import { OrderSummary } from './OrderSummary';
import { PaymentInstructionsCard } from './PaymentInstructionsCard';

/** What happened, in one sentence, for each status (API §6, §5d). */
function statusNote(t: TFunction<'orders'>, order: PublicOrder): string | null {
  if (order.status === 'Shipped' && order.shippingMethodCode === 'pickup') {
    return t('status.ShippedPickup');
  }
  const transfer = order.paymentMethod === 'BankTransfer';
  switch (order.status) {
    case 'PendingPayment':
      return transfer ? t('status.PendingTransfer') : t('status.PendingPayment');
    case 'Cancelled':
      if (transfer) return t('status.CancelledTransfer');
      return order.paymentMethod === 'CashOnDelivery'
        ? t('status.CancelledCod')
        : t('status.Cancelled');
    case 'Expired':
      return transfer ? t('status.ExpiredTransfer') : t('status.Expired');
    case 'AwaitingConfirmation':
    case 'Confirmed':
    case 'Paid':
    case 'Shipped':
    case 'Delivered':
    case 'Refunded':
      return t(`status.${order.status}`);
  }
}

/** An unpaid transfer: the IBAN and deadline again, from /payment-instructions (API §5d). */
function TransferInstructions({ lookup }: { lookup: OrderLookup }) {
  const instructions = useQuery({
    queryKey: ['payment-instructions', lookup.orderNumber, lookup.email] as const,
    queryFn: () => ordersApi.paymentInstructions(lookup),
    refetchOnWindowFocus: false,
    retry: false,
  });
  return instructions.data ? <PaymentInstructionsCard payment={instructions.data} /> : null;
}

function TrackingNumber({ carrier, number }: { carrier: string | null; number: string }) {
  const { t } = useTranslation('orders', { keyPrefix: 'details' });
  return (
    <div className={styles.tracking}>
      <span className={styles.trackingLabel}>{carrier ?? t('trackingNumber')}</span>
      <code dir="ltr" className={styles.trackingNumber}>
        {number}
      </code>
      <Button
        variant="ghost"
        size="sm"
        onClick={() => {
          navigator.clipboard.writeText(number).then(
            () => {
              toast.success(t('copied'));
            },
            () => {
              toast.error(t('copyFailed'));
            },
          );
        }}
      >
        {t('copy')}
      </Button>
    </div>
  );
}

interface OrderDetailsProps {
  order: PublicOrder;
  /** Number + email: what cancel, documents and returns are keyed by (API §6, §9). */
  lookup: OrderLookup;
  onCancelled: (order: PublicOrder) => void;
  onStale: () => void;
}

/**
 * One order in full: status, tracking bar, carrier, summary and the actions
 * the API allows. Used by /track and «طلباتي».
 */
export function OrderDetails({ order, lookup, onCancelled, onStale }: OrderDetailsProps) {
  const { t } = useTranslation('orders');
  const cancelRef = useRef<HTMLDialogElement>(null);
  const documentsRef = useRef<HTMLDialogElement>(null);
  const [documentsOpened, setDocumentsOpened] = useState(false);
  const status = orderStatusInfo(order.status, order.paymentMethod);
  const note = statusNote(t, order);
  const awaitingTransfer =
    order.status === 'PendingPayment' && order.paymentMethod === 'BankTransfer';

  return (
    <div className={styles.details}>
      <div className={styles.head}>
        <div>
          <h2 className={styles.title}>
            <Trans
              t={t}
              i18nKey="details.title"
              values={{ number: order.orderNumber }}
              components={{ n: <span dir="ltr" /> }}
            />
          </h2>
          <p className={styles.muted}>
            {t('details.placed', { date: formatDate(order.createdAtUtc) })}
            {isManualPayment(order.paymentMethod) &&
              ` · ${paymentMethodLabel(order.paymentMethod)}`}
          </p>
        </div>
        <StatusBadge label={status.label} tone={status.tone} />
      </div>

      <OrderProgress order={order} />
      {note && <p className={styles.note}>{note}</p>}
      {awaitingTransfer && <TransferInstructions lookup={lookup} />}

      {order.trackingNumber && (
        <TrackingNumber carrier={order.shippingCarrier} number={order.trackingNumber} />
      )}

      <OrderSummary order={order} />

      <div className={styles.actions}>
        {order.status === 'Delivered' && (
          <ButtonLink
            to={returnsUrl(order.orderNumber)}
            state={{ email: lookup.email }}
            variant="ink"
          >
            {t('details.return')}
          </ButtonLink>
        )}
        {order.canBeCancelled && (
          <Button
            variant="ghost"
            onClick={() => {
              cancelRef.current?.showModal();
            }}
          >
            {t('details.cancel')}
          </Button>
        )}
        <Button
          variant="ghost"
          onClick={() => {
            setDocumentsOpened(true);
            documentsRef.current?.showModal();
          }}
        >
          {t('details.documents')}
        </Button>
      </div>
      {order.status === 'Shipped' && order.shippingMethodCode !== 'pickup' && (
        <p className={styles.muted}>{t('details.returnWindow')}</p>
      )}

      {order.canBeCancelled && (
        <CancelOrderDialog
          dialogRef={cancelRef}
          lookup={lookup}
          order={order}
          onCancelled={onCancelled}
          onStale={onStale}
        />
      )}
      <OrderDocumentsDialog dialogRef={documentsRef} lookup={lookup} opened={documentsOpened} />
    </div>
  );
}
