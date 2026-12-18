import { useQuery } from '@tanstack/react-query';
import { useEffect, useState } from 'react';
import { Trans, useTranslation } from 'react-i18next';
import { Link, useSearchParams } from 'react-router';

import { paths } from '@/app/paths';
import { useCartStore } from '@/features/cart/cartStore';
import {
  type CheckoutAttempt,
  useAttemptForOrder,
  useCheckoutStore,
} from '@/features/checkout/checkoutStore';
import { CheckoutSteps } from '@/features/checkout/components/CheckoutSteps';
import type { PaymentInstructions } from '@/features/checkout/types';
import { isWhatsAppUrl, openWhatsApp } from '@/features/checkout/whatsApp';
import { ordersApi } from '@/features/orders/api';
import { OrderSummary } from '@/features/orders/components/OrderSummary';
import { PaymentInstructionsCard } from '@/features/orders/components/PaymentInstructionsCard';
import { trackOrderUrl } from '@/features/orders/links';
import { isApiError } from '@/shared/api/ApiError';
import { orderStatusInfo } from '@/shared/api/enums';
import { errorMessage } from '@/shared/api/errorMessages';
import { copyText } from '@/shared/lib/copyText';
import { cx } from '@/shared/lib/cx';
import { formatMoney } from '@/shared/lib/format';
import { useMediaQuery } from '@/shared/lib/useMediaQuery';
import { Button, ButtonLink } from '@/shared/ui/Button/Button';
import { DocumentTitle } from '@/shared/ui/DocumentTitle';
import { FormAlert, TextField } from '@/shared/ui/form/Field';
import { Icon } from '@/shared/ui/Icon/Icon';
import { toast } from '@/shared/ui/toast/toastStore';

import styles from './CheckoutResult.module.css';

/**
 * API §5: payment confirmation can land a few seconds after the redirect, so
 * poll while PendingPayment. Lookups are limited to 10 a minute, so: the first
 * call, then every 3 s, 7 calls (about 20 s) in all.
 */
const POLL_MS = 3000;
const MAX_POLLS = 7;
const CONFIRMED = new Set(['Paid', 'Shipped', 'Delivered']);

function OrderStatusView({ orderNumber, email }: { orderNumber: string; email: string }) {
  const { t } = useTranslation('checkout', { keyPrefix: 'result' });
  const { t: tc } = useTranslation();

  const order = useQuery({
    queryKey: ['order-status', orderNumber, email] as const,
    queryFn: () => ordersApi.track(orderNumber, email),
    refetchInterval: (query) =>
      query.state.data?.status === 'PendingPayment' && query.state.dataUpdateCount < MAX_POLLS
        ? POLL_MS
        : false,
    refetchOnWindowFocus: false,
    staleTime: 0,
  });
  const status = order.data?.status;
  const attempt = useAttemptForOrder(orderNumber);

  useEffect(() => {
    if (!status || !attempt) return;
    if (CONFIRMED.has(status)) {
      // Paid: this tab's cart and checkout details are done with.
      useCartStore.getState().clear();
      useCheckoutStore.getState().reset();
    } else if (status !== 'PendingPayment') {
      // Expired or cancelled: the next payment must start a new attempt with a new key.
      useCheckoutStore.getState().clearAttempt();
    }
  }, [status, attempt]);

  if (order.isPending) {
    return (
      <div className={styles.state} aria-busy="true">
        <span className={styles.spinner} aria-hidden="true" />
        <h1 className={styles.title}>{t('confirming')}</h1>
      </div>
    );
  }

  if (order.isError) {
    return (
      <div className={styles.state}>
        <h1 className={styles.title}>{t('loadFailed')}</h1>
        <FormAlert>{errorMessage(order.error)}</FormAlert>
        <div className={styles.actions}>
          <Button
            variant="ink"
            onClick={() => {
              void order.refetch();
            }}
          >
            {tc('ui.retry')}
          </Button>
          <ButtonLink to={trackOrderUrl(orderNumber)} state={{ email }} variant="ghost">
            {t('track')}
          </ButtonLink>
        </div>
      </div>
    );
  }

  const data = order.data;

  if (data.status === 'PendingPayment') {
    return (
      <div className={styles.state}>
        <span className={styles.spinner} aria-hidden="true" />
        <h1 className={styles.title}>{t('pendingTitle')}</h1>
        <p>{t('pendingText')}</p>
        <p className={styles.orderNumber}>
          <Trans
            t={t}
            i18nKey="orderNumber"
            values={{ number: data.orderNumber }}
            components={{ b: <b dir="ltr" /> }}
          />
        </p>
        <div className={styles.actions}>
          <Button
            variant="ink"
            disabled={order.isFetching}
            onClick={() => {
              void order.refetch();
            }}
          >
            {t('checkAgain')}
          </Button>
          <ButtonLink to={trackOrderUrl(data.orderNumber)} state={{ email }} variant="ghost">
            {t('trackLater')}
          </ButtonLink>
        </div>
      </div>
    );
  }

  if (!CONFIRMED.has(data.status)) {
    return (
      <div className={styles.state}>
        <span className={cx(styles.badge, styles.badgeMuted)} aria-hidden="true">
          <Icon name="x" size={28} />
        </span>
        <h1 className={styles.title}>{t('notCompleted')}</h1>
        <p>{data.status === 'Expired' ? t('expired') : t('cancelled')}</p>
        <div className={styles.actions}>
          <ButtonLink to={paths.cart} variant="ink">
            {t('backToCart')}
          </ButtonLink>
        </div>
      </div>
    );
  }

  return (
    <div className={styles.success}>
      <div className={styles.state}>
        <span className={styles.badge} aria-hidden="true">
          <Icon name="check" size={30} />
        </span>
        <h1 className={styles.title}>{t('thanks')}</h1>
        <p>
          <Trans t={t} i18nKey="sentTo" values={{ email }} components={{ b: <b dir="ltr" /> }} />
        </p>
        <p className={styles.orderNumber}>
          <Trans
            t={t}
            i18nKey="orderNumber"
            values={{ number: data.orderNumber }}
            components={{ b: <b dir="ltr" /> }}
          />
        </p>
      </div>
      <OrderSummary order={data} />
      <div className={styles.actions}>
        <ButtonLink to={trackOrderUrl(data.orderNumber)} state={{ email }} variant="ink">
          <Icon name="truck" /> {t('track')}
        </ButtonLink>
        <ButtonLink to={paths.search} variant="ghost">
          {t('continueShopping')}
        </ButtonLink>
      </div>
    </div>
  );
}

/**
 * A WhatsApp link that opens the app in place on phones and a new tab on
 * computers (API §5d). Only https://wa.me/ links are rendered.
 */
function WhatsAppLink({
  url,
  primary,
  children,
}: {
  url: string | null;
  primary: boolean;
  children: string;
}) {
  const touch = useMediaQuery('(hover: none) and (pointer: coarse)');
  if (!isWhatsAppUrl(url)) return null;
  return (
    <a
      href={url}
      className={cx(styles.whatsApp, primary ? styles.whatsAppPrimary : styles.whatsAppGhost)}
      {...(touch ? {} : { target: '_blank', rel: 'noopener noreferrer' })}
    >
      <Icon name="whatsapp" size={20} /> {children}
    </a>
  );
}

/** Bank transfer or cash on delivery, placed (API §5d «صفحة النجاح»). */
function ManualOrderView({
  payment,
  email,
  attempt,
}: {
  payment: PaymentInstructions;
  email: string;
  attempt: CheckoutAttempt | null;
}) {
  const { t } = useTranslation('checkout', { keyPrefix: 'result' });
  const viaWhatsApp = attempt?.channel === 'WhatsApp';
  const whatsAppUrl = isWhatsAppUrl(payment.whatsAppUrl) ? payment.whatsAppUrl : null;
  const ended = payment.status === 'Cancelled' || payment.status === 'Expired';

  // The order exists: this tab's cart and checkout details are done with (once).
  useEffect(() => {
    if (!attempt || attempt.completed) return;
    useCartStore.getState().clear();
    useCheckoutStore.getState().completeManualOrder();
  }, [attempt]);

  // «اطلب عبر واتساب»: open the chat with the ready message once; a refresh doesn't.
  useEffect(() => {
    if (attempt?.channel !== 'WhatsApp' || attempt.whatsAppOpened || !whatsAppUrl || ended) return;
    useCheckoutStore.getState().markWhatsAppOpened();
    openWhatsApp(whatsAppUrl);
  }, [attempt, whatsAppUrl, ended]);

  if (ended) {
    return (
      <div className={styles.state}>
        <span className={cx(styles.badge, styles.badgeMuted)} aria-hidden="true">
          <Icon name="x" size={28} />
        </span>
        <h1 className={styles.title}>{t('notCompleted')}</h1>
        <p>{payment.status === 'Expired' ? t('transferExpired') : t('manualCancelled')}</p>
        <div className={styles.actions}>
          <ButtonLink to={paths.search} variant="ink">
            {t('continueShopping')}
          </ButtonLink>
        </div>
      </div>
    );
  }

  const awaiting = payment.status === 'PendingPayment' || payment.status === 'AwaitingConfirmation';

  return (
    <div className={styles.success}>
      <div className={styles.state}>
        <span className={styles.badge} aria-hidden="true">
          <Icon name="check" size={30} />
        </span>
        <h1 className={styles.title}>{t('received')}</h1>
        <div className={styles.number}>
          <span className={styles.numberLabel}>{t('orderNumberLabel')}</span>
          <b dir="ltr" className={styles.numberValue}>
            {payment.orderNumber}
          </b>
          <Button
            variant="ghost"
            size="sm"
            onClick={() => {
              void copyText(payment.orderNumber).then((copied) => {
                if (copied) toast.success(t('numberCopied'));
                else toast.error(t('copyFailed'));
              });
            }}
          >
            <Icon name="copy" size={16} /> {t('copyNumber')}
          </Button>
        </div>
        {!awaiting && (
          <p className={styles.status}>
            {t('statusNow', {
              status: orderStatusInfo(payment.status, payment.paymentMethod).label,
            })}
          </p>
        )}
      </div>

      {viaWhatsApp && whatsAppUrl && (
        <div className={styles.whatsAppBox}>
          <p>{t('whatsAppSend')}</p>
          <WhatsAppLink url={whatsAppUrl} primary>
            {t('sendWhatsApp')}
          </WhatsAppLink>
        </div>
      )}

      <PaymentInstructionsCard payment={payment} />

      <p className={styles.invoice}>
        <Icon name="doc" size={18} />{' '}
        <Trans t={t} i18nKey="invoiceSent" values={{ email }} components={{ b: <b dir="ltr" /> }} />
      </p>

      <div className={styles.actions}>
        <ButtonLink to={trackOrderUrl(payment.orderNumber)} state={{ email }} variant="ink">
          <Icon name="truck" /> {t('track')}
        </ButtonLink>
        {!viaWhatsApp && (
          <WhatsAppLink url={whatsAppUrl} primary={false}>
            {t('chatWhatsApp')}
          </WhatsAppLink>
        )}
        <ButtonLink to={paths.search} variant="ghost">
          {t('continueShopping')}
        </ButtonLink>
      </div>

      {awaiting && (
        <p className={styles.mistake}>
          {t('orderedByMistake')}{' '}
          <Link to={trackOrderUrl(payment.orderNumber)} state={{ email }}>
            {t('cancelOrder')}
          </Link>
        </p>
      )}
      <p className={styles.totalNote}>
        {t('totalNote', { total: formatMoney(payment.total, payment.currency) })}
      </p>
    </div>
  );
}

/**
 * Which success view: manual orders show their payment instructions, the
 * card flow (off for now) keeps its payment-confirmation polling. After a
 * refresh the instructions come again from /payment-instructions (API §5d).
 */
function SuccessView({ orderNumber, email }: { orderNumber: string; email: string }) {
  const { t } = useTranslation('checkout', { keyPrefix: 'result' });
  const { t: tc } = useTranslation();
  const attempt = useAttemptForOrder(orderNumber);
  const placed = attempt?.payment ?? undefined;

  const instructions = useQuery({
    queryKey: ['payment-instructions', orderNumber, email] as const,
    queryFn: () => ordersApi.paymentInstructions({ orderNumber, email }),
    placeholderData: placed,
    refetchOnWindowFocus: false,
    retry: (count, error) => !(isApiError(error) && error.status < 500) && count < 2,
  });
  const payment = instructions.data;

  if (payment?.paymentMethod === 'Card') {
    return <OrderStatusView orderNumber={orderNumber} email={email} />;
  }
  if (payment) {
    return <ManualOrderView payment={payment} email={email} attempt={attempt} />;
  }
  if (instructions.isError) {
    return (
      <div className={styles.state}>
        <h1 className={styles.title}>{t('loadFailed')}</h1>
        <FormAlert>{errorMessage(instructions.error)}</FormAlert>
        <div className={styles.actions}>
          <Button
            variant="ink"
            onClick={() => {
              void instructions.refetch();
            }}
          >
            {tc('ui.retry')}
          </Button>
          <ButtonLink to={trackOrderUrl(orderNumber)} state={{ email }} variant="ghost">
            {t('track')}
          </ButtonLink>
        </div>
      </div>
    );
  }
  return (
    <div className={styles.state} aria-busy="true">
      <span className={styles.spinner} aria-hidden="true" />
      <h1 className={styles.title}>{t('loading')}</h1>
    </div>
  );
}

/** Opened in another tab or device: the email isn't in this tab, so ask for it. */
function EmailPrompt({ onEmail }: { onEmail: (email: string) => void }) {
  const { t } = useTranslation('checkout', { keyPrefix: 'result' });
  const [value, setValue] = useState('');
  const [error, setError] = useState<string | null>(null);
  return (
    <form
      className={styles.state}
      noValidate
      onSubmit={(event) => {
        event.preventDefault();
        const email = value.trim();
        if (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(email)) {
          setError(t('emailInvalid'));
          return;
        }
        onEmail(email);
      }}
    >
      <h1 className={styles.title}>{t('viewTitle')}</h1>
      <p>{t('viewText')}</p>
      <TextField
        className={styles.emailField}
        label={t('email')}
        type="email"
        dir="ltr"
        inputMode="email"
        autoComplete="email"
        value={value}
        error={error ?? undefined}
        onChange={(event) => {
          setValue(event.target.value);
        }}
      />
      <Button type="submit" variant="ink">
        {t('view')}
      </Button>
    </form>
  );
}

export default function CheckoutSuccessPage() {
  const { t } = useTranslation('checkout', { keyPrefix: 'result' });
  const [params] = useSearchParams();
  const orderNumber = params.get('order')?.trim() ?? '';
  const attempt = useAttemptForOrder(orderNumber);
  // Kept in state: the stored attempt is cleared once a card order is confirmed.
  const [email, setEmail] = useState<string | null>(() => attempt?.email ?? null);

  return (
    <div className={cx('wrap', styles.page)}>
      <DocumentTitle title={t('confirmTitle')} />
      <CheckoutSteps current="done" />
      {orderNumber === '' ? (
        <div className={styles.state}>
          <h1 className={styles.title}>{t('noOrder')}</h1>
          <ButtonLink to={paths.trackOrder} variant="ink">
            {t('trackAny')}
          </ButtonLink>
        </div>
      ) : email ? (
        <SuccessView orderNumber={orderNumber} email={email} />
      ) : (
        <EmailPrompt onEmail={setEmail} />
      )}
    </div>
  );
}
