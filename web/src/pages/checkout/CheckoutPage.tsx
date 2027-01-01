import { useQueryClient } from '@tanstack/react-query';
import { type ReactNode, useEffect, useMemo, useRef, useState } from 'react';
import { useForm } from 'react-hook-form';
import { Trans, useTranslation } from 'react-i18next';
import { Link, Navigate, useNavigate } from 'react-router';

import { languageName, STORE_COUNTRY, UI_DIRECTION, UI_LANGUAGE } from '@/app/locale';
import { paths } from '@/app/paths';
import type { SavedAddress } from '@/features/addresses/api';
import { useSavedAddresses } from '@/features/addresses/queries';
import { endSessionLocally, getSession, useSession } from '@/features/auth/session';
import type { Customer } from '@/features/auth/types';
import { useCartStore } from '@/features/cart/cartStore';
import { useCheckoutStore } from '@/features/checkout/checkoutStore';
import { CheckoutClosedNotice } from '@/features/checkout/components/CheckoutClosedNotice';
import { CheckoutSteps } from '@/features/checkout/components/CheckoutSteps';
import { ConfirmOrderSheet } from '@/features/checkout/components/ConfirmOrderSheet';
import { LegalDocumentsDialog } from '@/features/checkout/components/LegalDocumentsDialog';
import {
  OrderReview,
  type ReviewDelivery,
  type ReviewSection,
} from '@/features/checkout/components/OrderReview';
import { PaymentChoice } from '@/features/checkout/components/PaymentChoice';
import { QuoteTotals } from '@/features/checkout/components/QuoteTotals';
import { SavedAddressPicker } from '@/features/checkout/components/SavedAddressPicker';
import { CountrySelect, ShippingOptions } from '@/features/checkout/components/ShippingChoice';
import { placeOrder, redirectToPayment } from '@/features/checkout/placeOrder';
import {
  type CheckoutValues,
  checkoutResolver,
  GIFT_MESSAGE_MAX,
} from '@/features/checkout/schema';
import { PICKUP_METHOD, shippingOptionName } from '@/features/checkout/shipping';
import type {
  CheckoutRequest,
  LegalDocumentType,
  LegalPreviewRequest,
} from '@/features/checkout/types';
import { quoteKeys, useQuote } from '@/features/checkout/useQuote';
import { useQuoteSelfHeal } from '@/features/checkout/useQuoteSelfHeal';
import { paymentMethodKeys, usePaymentMethods } from '@/features/checkout/usePaymentMethods';
import { storeKeys, useStoreConfig } from '@/features/store/queries';
import { i18n } from '@/i18n';
import { useCurrency } from '@/features/currency/currency';
import { RATE_UNAVAILABLE, RateUnavailableNotice } from '@/features/currency/RateNotices';
import { ApiError } from '@/shared/api/ApiError';
import { getCurrency } from '@/shared/api/currency';
import type { ManualPaymentMethod, OrderChannel } from '@/shared/api/enums';
import { codeMessage, errorMessage } from '@/shared/api/errorMessages';
import { serverFieldErrors } from '@/shared/api/formErrors';
import { cx } from '@/shared/lib/cx';
import { formatCount, formatMoney } from '@/shared/lib/format';
import { buttonClass } from '@/shared/ui/Button/buttonClass';
import { DocumentTitle } from '@/shared/ui/DocumentTitle';
import { ForwardArrow } from '@/shared/ui/ForwardArrow/ForwardArrow';
import { Checkbox, FormAlert, TextAreaField, TextField } from '@/shared/ui/form/Field';
import { Icon } from '@/shared/ui/Icon/Icon';
import { toast } from '@/shared/ui/toast/toastStore';

import styles from './CheckoutPage.module.css';

/** Errors that change what the quote shows: fetch it again so the page explains them. */
const REQUOTE = new Set([
  'Checkout.InsufficientStock',
  'Checkout.BookNotFound',
  'Checkout.CouponInvalid',
  'Checkout.ShippingZoneNotSupported',
  'Checkout.ShippingMethodUnavailable',
  'Checkout.GiftWrapUnavailable',
  'Checkout.PathIncomplete',
  'Checkout.PathAlreadyOwned',
  'Checkout.PathUnavailable',
]);

/** Quote problems the self-heal fixes on its own; the rest are listed above the cards. */
const SELF_HEALED = new Set([
  'Checkout.BookNotFound',
  'Checkout.ShippingMethodUnavailable',
  'Checkout.GiftWrapUnavailable',
]);

/**
 * Failures worth retrying from the review with the same Idempotency-Key: the
 * order may or may not exist yet, and the same key returns it either way.
 */
const RETRY_IN_REVIEW = new Set(['Network', 'RateLimited']);

/** The numbered cards, so «تعديل» in the review lands on the right one. */
const SECTION_CARD: Record<ReviewSection, number> = { address: 1, shipping: 2, payment: 3 };

const scrollToCard = (number: number) => {
  // After React has shown the form again.
  window.setTimeout(() => {
    document
      .getElementById(`checkout-card-${String(number)}`)
      ?.scrollIntoView({ behavior: 'smooth', block: 'start' });
  }, 0);
};

const FORM_FIELDS = new Set<keyof CheckoutValues>([
  'email',
  'recipientName',
  'phone',
  'line1',
  'line2',
  'city',
  'stateOrProvince',
  'postalCode',
  'giftMessage',
]);

/** Server paths (customerEmail, shippingAddress.phone) → this form's field names. */
function formField(path: string): keyof CheckoutValues | null {
  const name = path === 'customerEmail' ? 'email' : path.replace(/^shippingAddress\./, '');
  return FORM_FIELDS.has(name as keyof CheckoutValues) ? (name as keyof CheckoutValues) : null;
}

const fullName = (customer: Customer | null) =>
  customer ? `${customer.firstName} ${customer.lastName}`.trim() : '';

function Card({ number, title, children }: { number: number; title: string; children: ReactNode }) {
  const id = `checkout-card-${String(number)}`;
  return (
    <section className={styles.card} aria-labelledby={id}>
      <h2 id={id} className={styles.cardTitle}>
        <span className={styles.number} aria-hidden="true">
          {formatCount(number)}
        </span>
        {title}
      </h2>
      {children}
    </section>
  );
}

function CheckoutForm({ customer }: { customer: Customer | null }) {
  const { t } = useTranslation('checkout', { keyPrefix: 'checkout' });
  const guest = customer === null;
  const queryClient = useQueryClient();
  const navigate = useNavigate();
  const config = useStoreConfig();
  const addresses = useSavedAddresses();

  const lines = useCartStore((state) => state.lines);
  const countryCode = useCartStore((state) => state.countryCode);
  const setCountry = useCartStore((state) => state.setCountry);
  const shippingMethod = useCartStore((state) => state.shippingMethod);
  const giftWrap = useCartStore((state) => state.giftWrap);
  const setGiftWrap = useCartStore((state) => state.setGiftWrap);
  const addressChoice = useCheckoutStore((state) => state.addressChoice);
  const setAddressChoice = useCheckoutStore((state) => state.setAddressChoice);
  const chosenMethod = useCheckoutStore((state) => state.paymentMethod);
  const setPaymentMethod = useCheckoutStore((state) => state.setPaymentMethod);

  const savedAddresses: SavedAddress[] = guest ? [] : (addresses.data ?? []);
  const selectedAddress =
    typeof addressChoice === 'number'
      ? (savedAddresses.find((address) => address.id === addressChoice) ?? null)
      : null;
  const pickup = shippingMethod === PICKUP_METHOD;

  const quote = useQuote({ savedAddressId: selectedAddress?.id ?? null });
  const data = quote.data;
  useQuoteSelfHeal(quote);

  // API §5d: asked again when the country or the total changes.
  const payments = usePaymentMethods(
    selectedAddress?.countryCode ?? countryCode,
    data?.total ?? null,
    data?.currency ?? null,
  );
  const methods = payments.data;
  // A choice that became unavailable (new country or total) counts as no choice.
  const method: ManualPaymentMethod | null =
    chosenMethod !== null &&
    methods?.methods.some((option) => option.method === chosenMethod && option.available)
      ? chosenMethod
      : null;
  const holdHours = methods?.transferHoldHours ?? 48;

  const [accepted, setAccepted] = useState(false);
  const [termsError, setTermsError] = useState(false);
  const [methodError, setMethodError] = useState<string | null>(null);
  const [submitError, setSubmitError] = useState<string | null>(null);
  const [redirecting, setRedirecting] = useState(false);
  const [previewRequest, setPreviewRequest] = useState<LegalPreviewRequest | null>(null);
  const [documentTab, setDocumentTab] = useState<LegalDocumentType>('PreInformationForm');
  const dialogRef = useRef<HTMLDialogElement>(null);

  // The confirmation (API §5d): review → checkbox → «هل أنت متأكد؟» → send.
  const [review, setReview] = useState<{ values: CheckoutValues; channel: OrderChannel } | null>(
    null,
  );
  /** The total the checkbox was ticked for: a new total unticks it by itself. */
  const [agreedTotal, setAgreedTotal] = useState<number | null>(null);
  const [confirming, setConfirming] = useState(false);
  const [sending, setSending] = useState(false);
  /** Two taps in the same instant send one request (the same key would return the same order anyway). */
  const inFlight = useRef(false);
  const [reviewError, setReviewError] = useState<string | null>(null);
  /** 409 Checkout.TotalChanged: the re-quoted total is shown once it arrives. */
  const [totalChanged, setTotalChanged] = useState(false);
  /** 409 Currency.RateUnavailable at checkout, for this currency (the quote may not know yet). */
  const [rateRefusedFor, setRateRefusedFor] = useState<string | null>(null);
  const currency = useCurrency();

  // Rules are read from the stores when validation runs (see checkoutResolver).
  const resolver = useMemo(
    () =>
      checkoutResolver(() => ({
        guest: getSession().status !== 'authenticated',
        savedAddress: typeof useCheckoutStore.getState().addressChoice === 'number',
        pickup: useCartStore.getState().shippingMethod === PICKUP_METHOD,
      })),
    [],
  );

  const {
    register,
    handleSubmit,
    getValues,
    setError,
    subscribe,
    formState: { errors, isSubmitting },
  } = useForm<CheckoutValues>({
    resolver,
    defaultValues: (() => {
      const draft = useCheckoutStore.getState().draft;
      return {
        ...draft,
        recipientName: draft.recipientName === '' ? fullName(customer) : draft.recipientName,
        phone: draft.phone === '' ? (customer?.phone ?? '') : draft.phone,
      };
    })(),
    mode: 'onTouched',
  });

  // Keep what was typed for this tab, so the cancel page can send them back here.
  useEffect(
    () =>
      subscribe({
        formState: { values: true },
        callback: ({ values }) => {
          useCheckoutStore.getState().saveDraft(values);
        },
      }),
    [subscribe],
  );

  // Pick the default saved address once the list arrives ("new" when there are none).
  useEffect(() => {
    if (guest || !addresses.data) return;
    const store = useCheckoutStore.getState();
    const choice = store.addressChoice;
    const list = addresses.data;
    if (choice === 'new' || list.some((address) => address.id === choice)) return;
    const preferred = list.find((address) => address.isDefault) ?? list[0];
    store.setAddressChoice(preferred ? preferred.id : 'new');
    if (preferred) useCartStore.getState().setCountry(preferred.countryCode);
  }, [guest, addresses.data]);

  // The saved address was deleted meanwhile (another tab): reload the list and choose again.
  const savedMissing =
    quote.isCurrent && data?.problems.some((p) => p.code === 'Checkout.SavedAddressNotFound');
  useEffect(() => {
    if (!savedMissing) return;
    useCheckoutStore.getState().setAddressChoice(null);
    void queryClient.invalidateQueries({ queryKey: ['me', 'addresses'] });
  }, [savedMissing, queryClient]);

  const chooseAddress = (choice: number | 'new') => {
    setAddressChoice(choice);
    const address = savedAddresses.find((item) => item.id === choice);
    if (address) setCountry(address.countryCode);
  };

  const buildRequest = (
    values: CheckoutValues,
    termsVersion: string,
    paymentMethod: ManualPaymentMethod,
    channel: OrderChannel,
    confirmedTotal: number,
    currency: string,
  ): CheckoutRequest => {
    const cart = useCartStore.getState();
    const optional = (value: string) => (value === '' ? null : value);
    return {
      customerEmail: guest ? values.email : customer.email,
      lines: cart.lines.map(({ bookId, quantity }) => ({ bookId, quantity })),
      shippingAddress: selectedAddress
        ? null
        : {
            recipientName: values.recipientName,
            phone: values.phone,
            // Pickup needs only who collects it and how to reach them (§5b).
            line1: pickup ? '' : values.line1,
            line2: pickup ? null : optional(values.line2),
            city: pickup ? '' : values.city,
            stateOrProvince: pickup ? null : optional(values.stateOrProvince),
            postalCode: pickup ? '' : values.postalCode,
            countryCode: cart.countryCode,
          },
      savedAddressId: selectedAddress?.id ?? null,
      couponCode: cart.couponCode,
      acceptedTermsVersion: termsVersion,
      shippingMethod: cart.shippingMethod,
      giftWrap: cart.giftWrap,
      giftMessage: cart.giftWrap ? optional(values.giftMessage) : null,
      language: UI_LANGUAGE,
      readingPathId: cart.readingPathId,
      paymentMethod,
      channel,
      confirmOrder: true,
      confirmedTotal,
      currency,
    };
  };

  /**
   * Side effects of a checkout error (re-quote, drop a dead coupon, re-ask the
   * terms…). Returns true when the error was a form field, already shown there.
   */
  const applyError = (error: unknown): boolean => {
    if (!(error instanceof ApiError)) return false;
    if (REQUOTE.has(error.code)) void queryClient.invalidateQueries({ queryKey: quoteKeys.all });
    switch (error.code) {
      case 'Checkout.TermsUnavailable':
        // Published or withdrawn since the page loaded: reload termsAvailable.
        void queryClient.invalidateQueries({ queryKey: storeKeys.config(UI_LANGUAGE) });
        break;
      case 'Checkout.TermsOutdated':
        setAccepted(false);
        void queryClient.invalidateQueries({ queryKey: storeKeys.config(UI_LANGUAGE) });
        break;
      case 'Checkout.CouponInvalid':
        useCartStore.getState().setCoupon(null);
        break;
      case 'Checkout.SavedAddressNotFound':
        setAddressChoice(null);
        void queryClient.invalidateQueries({ queryKey: ['me', 'addresses'] });
        break;
      case 'Checkout.CustomerNotFound':
        endSessionLocally();
        break;
      case 'Validation': {
        let mapped = false;
        for (const [path, message] of Object.entries(serverFieldErrors(error))) {
          const name = formField(path);
          if (name) {
            setError(name, { message }, { shouldFocus: !mapped });
            mapped = true;
          }
        }
        return mapped;
      }
    }
    return false;
  };

  /** Back from the review to the form, showing why. */
  const backToForm = (message: string | null, card?: number) => {
    setConfirming(false);
    setReview(null);
    setAgreedTotal(null);
    setReviewError(null);
    setSubmitError(message);
    if (message) toast.error(message);
    if (card) scrollToCard(card);
  };

  const handleOrderError = (error: unknown) => {
    setConfirming(false);
    const code = error instanceof ApiError ? error.code : 'Network';

    if (code === 'Checkout.TotalChanged') {
      // Re-quote, show the new total, confirm again with a new key (API §5d).
      // Never sent again on its own: the customer ticks and confirms the new total.
      useCheckoutStore.getState().clearAttempt();
      setAgreedTotal(null);
      void queryClient.invalidateQueries({ queryKey: quoteKeys.all });
      setReviewError(null);
      setTotalChanged(true);
      toast.error(t('totalChanged'));
      return;
    }
    if (code === 'Currency.RateUnavailable') {
      // No lira rate right now: stay on the review and offer dollars.
      useCheckoutStore.getState().clearAttempt();
      setAgreedTotal(null);
      void queryClient.invalidateQueries({ queryKey: quoteKeys.all });
      setRateRefusedFor(data?.currency ?? currency);
      setReviewError(null);
      toast.error(errorMessage(error));
      return;
    }
    if (code === 'Currency.Unsupported') {
      // A bug on our side (we only send TRY or USD): log it, don't alarm the customer.
      console.error('Checkout refused the currency', error);
      return;
    }
    if (code === 'Checkout.PaymentMethodUnavailable') {
      void queryClient.invalidateQueries({ queryKey: paymentMethodKeys.all });
      setPaymentMethod(null);
      setMethodError(errorMessage(error));
      backToForm(null, SECTION_CARD.payment);
      return;
    }
    if (
      RETRY_IN_REVIEW.has(code) ||
      (error instanceof ApiError && error.status >= 500) ||
      !(error instanceof ApiError)
    ) {
      // Try again from here: the same key returns the same order if it was made.
      const message = errorMessage(error);
      setReviewError(message);
      toast.error(message);
      return;
    }
    const mapped = applyError(error);
    backToForm(mapped ? null : errorMessage(error), mapped ? SECTION_CARD.address : undefined);
  };

  /** «مراجعة الطلب» or «اطلب عبر واتساب»: check everything, then show the review. */
  const toReview = (channel: OrderChannel) => (values: CheckoutValues) => {
    setSubmitError(null);
    let ok = true;
    if (!accepted) {
      setTermsError(true);
      toast.error(i18n.t('checkout.termsRequired', { ns: 'checkout' }));
      ok = false;
    }
    if (method === null) {
      setMethodError(t('chooseMethod'));
      if (ok) scrollToCard(SECTION_CARD.payment);
      ok = false;
    }
    if (!ok || !canContinue) return;
    setMethodError(null);
    setReviewError(null);
    setAgreedTotal(null);
    setReview({ values, channel });
    window.scrollTo({ top: 0, behavior: 'smooth' });
  };

  const onInvalid = () => {
    if (!accepted) setTermsError(true);
    if (method === null) setMethodError(t('chooseMethod'));
  };

  const startReview = (channel: OrderChannel) => {
    void handleSubmit(toReview(channel), onInvalid)();
  };

  /** «نعم، أكّد الطلب»: the only place an order is sent. */
  const sendOrder = async () => {
    const termsVersion = config.data?.termsVersion;
    if (!review || !method || !data || !quote.isCurrent || !termsVersion) return;
    if (agreedTotal !== data.total || inFlight.current) return;
    inFlight.current = true;
    setSending(true);
    setReviewError(null);
    setTotalChanged(false);
    try {
      const response = await placeOrder(
        buildRequest(
          review.values,
          termsVersion,
          method,
          review.channel,
          data.total,
          data.currency,
        ),
      );
      if (response.payment) {
        // Manual order placed: the success page shows the IBAN or the COD note.
        void navigate(
          `${paths.checkoutSuccess}?${new URLSearchParams({ order: response.orderNumber }).toString()}`,
          { replace: true },
        );
        return;
      }
      // Card flow (off for now, kept for when the gateway returns).
      setRedirecting(true);
      if (!redirectToPayment(response.checkoutUrl)) {
        setRedirecting(false);
        handleOrderError(new Error('Invalid checkout response'));
      }
    } catch (error) {
      handleOrderError(error);
    } finally {
      inFlight.current = false;
      setSending(false);
    }
  };

  const openDocument = (type: LegalDocumentType) => {
    const values = getValues();
    const cart = useCartStore.getState();
    const optional = (value: string) => (value.trim() === '' ? null : value.trim());
    const email = guest ? optional(values.email) : customer.email;
    const address = selectedAddress;
    // Missing details show as «—» in the documents until the customer fills them in.
    setPreviewRequest({
      language: UI_LANGUAGE,
      quote: {
        lines: cart.lines,
        countryCode: cart.countryCode,
        savedAddressId: address?.id ?? null,
        couponCode: cart.couponCode,
        shippingMethod: cart.shippingMethod,
        giftWrap: cart.giftWrap,
        readingPathId: cart.readingPathId,
        currency: data?.currency ?? getCurrency(),
      },
      buyer: {
        name: address?.recipientName ?? optional(values.recipientName) ?? '—',
        email: email !== null && /^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(email) ? email : null,
        phone: address?.phone ?? optional(values.phone) ?? '—',
        line1: pickup ? null : (address?.line1 ?? optional(values.line1)),
        line2: pickup ? null : (address?.line2 ?? optional(values.line2)),
        city: pickup ? null : (address?.city ?? optional(values.city)),
        stateOrProvince: pickup
          ? null
          : (address?.stateOrProvince ?? optional(values.stateOrProvince)),
        postalCode: pickup ? null : (address?.postalCode ?? optional(values.postalCode)),
        countryCode: address?.countryCode ?? cart.countryCode,
      },
    });
    setDocumentTab(type);
    dialogRef.current?.showModal();
  };

  const problems = (data?.problems ?? []).filter((problem) => !SELF_HEALED.has(problem.code));
  // No lira rate (in the quote, or a 409 at checkout): offer dollars instead.
  const rateUnavailable =
    (rateRefusedFor !== null && rateRefusedFor === currency) ||
    problems.some((problem) => problem.code === RATE_UNAVAILABLE);
  const listedProblems = problems.filter((problem) => problem.code !== RATE_UNAVAILABLE);
  const quantities = new Map(lines.map((line) => [line.bookId, line.quantity]));
  const busy = isSubmitting || redirecting || sending;
  // Only an older API closes checkout for a language; it now always falls back (API §2b).
  const termsClosed = config.data?.termsAvailable === false;
  // Turkish (or English) texts not published yet: the buyer accepts the texts in force.
  const termsLanguage =
    config.data?.termsLanguage && config.data.termsLanguage !== UI_LANGUAGE
      ? config.data.termsLanguage
      : null;
  const canContinue =
    data !== undefined &&
    data.canCheckout &&
    quote.isCurrent &&
    config.data !== undefined &&
    !termsClosed;
  const whatsAppOrdering = methods?.whatsAppOrdering === true;
  // Card returns with the gateway: its note shows only when the API lists it again.
  const cardListed = methods?.methods.some((option) => option.method === 'Card') === true;
  const showAddressForm = guest || selectedAddress === null;
  const addressesLoading = !guest && addresses.isPending;
  const selectedShipping = data?.shippingOptions.find(
    (option) => option.code === data.selectedShippingMethod,
  );

  // ───────── Step 3 «التأكيد»: the review, the checkbox and the confirm sheet ─────────
  if (review && data && method) {
    const values = review.values;
    const delivery: ReviewDelivery = {
      email: guest ? values.email : customer.email,
      recipientName: selectedAddress?.recipientName ?? values.recipientName,
      phone: selectedAddress?.phone ?? values.phone,
      addressLines: selectedAddress
        ? [
            selectedAddress.line1,
            selectedAddress.line2 ?? '',
            [selectedAddress.city, selectedAddress.stateOrProvince].filter(Boolean).join('، '),
            selectedAddress.postalCode,
          ].filter((text) => text !== '')
        : [
            values.line1,
            values.line2,
            [values.city, values.stateOrProvince].filter(Boolean).join('، '),
            values.postalCode,
          ].filter((text) => text !== ''),
      countryCode: selectedAddress?.countryCode ?? countryCode,
      pickup,
      shippingLabel: selectedShipping
        ? `${shippingOptionName(selectedShipping)} · ${
            selectedShipping.isFree
              ? i18n.t('shipping.free', { ns: 'checkout' })
              : formatMoney(selectedShipping.price, data.currency)
          }`
        : '—',
      giftMessage: giftWrap ? values.giftMessage.trim() : null,
    };

    return (
      <div className={cx('wrap', styles.page)}>
        <DocumentTitle title={t('reviewTitle')} />
        <header className={styles.header}>
          <h1 className={styles.title}>{t('reviewTitle')}</h1>
          <CheckoutSteps current="done" />
        </header>

        {rateUnavailable && <RateUnavailableNotice />}
        {listedProblems.length > 0 && (
          <div className={styles.problems} role="alert">
            {listedProblems.map((problem) => (
              <p key={problem.code}>{codeMessage(problem.code)}</p>
            ))}
            <Link to={paths.cart} className={buttonClass('ghost', 'sm')}>
              {t('editCart')}
            </Link>
          </div>
        )}

        <button
          type="button"
          className={styles.back}
          disabled={sending}
          onClick={() => {
            backToForm(null);
          }}
        >
          <Icon name={UI_DIRECTION === 'rtl' ? 'arrowr' : 'arrow'} size={18} /> {t('backToDetails')}
        </button>

        <OrderReview
          quote={data}
          stale={!quote.isCurrent}
          quantities={quantities}
          delivery={delivery}
          method={method}
          transferHoldHours={holdHours}
          channel={review.channel}
          agreed={agreedTotal === data.total}
          onAgree={(agreed) => {
            setAgreedTotal(agreed ? data.total : null);
            if (agreed) setReviewError(null);
          }}
          onEdit={(section) => {
            backToForm(null, SECTION_CARD[section]);
          }}
          onConfirm={() => {
            if (agreedTotal === data.total && quote.isCurrent) setConfirming(true);
          }}
          error={
            totalChanged
              ? quote.isCurrent
                ? t('totalChangedTo', { amount: formatMoney(data.total, data.currency) })
                : t('totalChanged')
              : reviewError
          }
          busy={sending || redirecting}
        />

        {confirming && (
          <ConfirmOrderSheet
            total={formatMoney(data.total, data.currency)}
            method={method}
            channel={review.channel}
            transferHoldHours={holdHours}
            submitting={sending || redirecting}
            onConfirm={() => {
              void sendOrder();
            }}
            onClose={() => {
              setConfirming(false);
            }}
          />
        )}
      </div>
    );
  }

  // ───────── Steps 1–2: address, shipping, payment method ─────────
  return (
    <form
      id="checkout-form"
      className={cx('wrap', styles.page)}
      noValidate
      onSubmit={(event) => {
        event.preventDefault();
        startReview('Website');
      }}
    >
      <DocumentTitle title={t('title')} />

      <header className={styles.header}>
        <h1 className={styles.title}>{t('title')}</h1>
        <CheckoutSteps current="checkout" />
      </header>

      {rateUnavailable && <RateUnavailableNotice />}
      {listedProblems.length > 0 && (
        <div className={styles.problems} role="alert">
          {listedProblems.map((problem) => (
            <p key={problem.code}>{codeMessage(problem.code)}</p>
          ))}
          <Link to={paths.cart} className={buttonClass('ghost', 'sm')}>
            {t('editCart')}
          </Link>
        </div>
      )}

      <div className={styles.layout}>
        <div className={styles.cards}>
          <Card number={1} title={t('address')}>
            {guest ? (
              <>
                <p className={styles.note}>
                  <Trans
                    t={t}
                    i18nKey="haveAccount"
                    components={{ a: <Link to={paths.loginWithReturn(paths.checkout)} /> }}
                  />
                </p>
                <TextField
                  label={t('email')}
                  type="email"
                  dir="ltr"
                  inputMode="email"
                  autoComplete="email"
                  placeholder="name@example.com"
                  hint={t('emailHint')}
                  error={errors.email?.message}
                  {...register('email')}
                />
              </>
            ) : (
              <p className={styles.note}>
                <Trans
                  t={t}
                  i18nKey="confirmationTo"
                  values={{ email: customer.email }}
                  components={{ b: <b dir="ltr" /> }}
                />
              </p>
            )}

            {addressesLoading ? (
              <div
                className={styles.skeleton}
                aria-busy="true"
                aria-label={t('loadingAddresses')}
              />
            ) : (
              savedAddresses.length > 0 && (
                <SavedAddressPicker
                  addresses={savedAddresses}
                  choice={addressChoice}
                  onChoose={chooseAddress}
                />
              )
            )}

            {showAddressForm && !addressesLoading && (
              <div className={styles.fields}>
                <TextField
                  label={pickup ? t('pickupName') : t('recipient')}
                  autoComplete="name"
                  error={errors.recipientName?.message}
                  {...register('recipientName')}
                />
                <TextField
                  label={t('phone')}
                  type="tel"
                  dir="ltr"
                  inputMode="tel"
                  autoComplete="tel"
                  placeholder="+90 5xx xxx xx xx"
                  hint={t('phoneHint')}
                  error={errors.phone?.message}
                  {...register('phone')}
                />
                {pickup ? (
                  <p className={cx(styles.note, styles.full)}>
                    <Icon name="pin" size={16} /> {t('pickupNote')}
                  </p>
                ) : (
                  <>
                    <div className={cx(styles.countryField, styles.full)}>
                      <label htmlFor="checkout-country" className={styles.label}>
                        {t('country')}
                      </label>
                      <CountrySelect
                        id="checkout-country"
                        value={countryCode}
                        onChange={setCountry}
                      />
                    </div>
                    <TextField
                      className={styles.full}
                      label={t('line1')}
                      autoComplete="address-line1"
                      placeholder={t('line1Placeholder')}
                      error={errors.line1?.message}
                      {...register('line1')}
                    />
                    <TextField
                      className={styles.full}
                      label={t('line2')}
                      autoComplete="address-line2"
                      placeholder={t('line2Placeholder')}
                      error={errors.line2?.message}
                      {...register('line2')}
                    />
                    <TextField
                      label={t('city')}
                      autoComplete="address-level2"
                      error={errors.city?.message}
                      {...register('city')}
                    />
                    <TextField
                      label={t('state')}
                      autoComplete="address-level1"
                      error={errors.stateOrProvince?.message}
                      {...register('stateOrProvince')}
                    />
                    <TextField
                      label={t('postalCode')}
                      dir="ltr"
                      inputMode={countryCode === STORE_COUNTRY ? 'numeric' : 'text'}
                      autoComplete="postal-code"
                      error={errors.postalCode?.message}
                      {...register('postalCode')}
                    />
                  </>
                )}
              </div>
            )}
          </Card>

          <Card number={2} title={t('shipping')}>
            {data && data.shippingOptions.length > 0 ? (
              <ShippingOptions quote={data} />
            ) : data ? (
              <p className={styles.problemText}>
                {codeMessage('Checkout.ShippingZoneNotSupported')}
              </p>
            ) : (
              <div
                className={styles.skeleton}
                aria-busy="true"
                aria-label={t('calculatingShipping')}
              />
            )}

            {data?.giftWrap.available && (
              <div className={styles.gift}>
                <Checkbox
                  checked={giftWrap}
                  onChange={(event) => {
                    setGiftWrap(event.target.checked);
                  }}
                >
                  <Icon name="gift" size={18} />{' '}
                  {i18n.t('summary.giftWrap', {
                    ns: 'checkout',
                    fee: formatMoney(data.giftWrap.fee, data.currency),
                  })}
                </Checkbox>
                {giftWrap && (
                  <TextAreaField
                    label={t('giftMessage')}
                    hint={t('giftMessageHint', { n: formatCount(GIFT_MESSAGE_MAX) })}
                    maxLength={GIFT_MESSAGE_MAX}
                    rows={3}
                    error={errors.giftMessage?.message}
                    {...register('giftMessage')}
                  />
                )}
              </div>
            )}
          </Card>

          <Card number={3} title={t('payment')}>
            <PaymentChoice
              methods={methods}
              loading={payments.isPending}
              selected={method}
              onSelect={(value) => {
                setPaymentMethod(value);
                setMethodError(null);
                // A new choice always goes through the review again.
                setReview(null);
              }}
              error={methodError}
            />
            {cardListed && (
              // The card flow (API §5), hidden while the gateway is off.
              <div className={styles.payment}>
                <span className={styles.paymentIcon} aria-hidden="true">
                  <Icon name="lock" size={22} />
                </span>
                <div>
                  <p className={styles.paymentTitle}>{t('paymentTitle')}</p>
                  <p className={styles.note}>{t('paymentText')}</p>
                  {config.data && (
                    <p className={styles.note}>
                      {t('hold', { n: formatCount(config.data.checkoutSessionMinutes) })}
                    </p>
                  )}
                  {config.data?.isTestMode && <p className={styles.testMode}>{t('testMode')}</p>}
                </div>
              </div>
            )}
          </Card>
        </div>

        <aside className={styles.summary} aria-labelledby="checkout-summary-title">
          <div className={styles.summaryHead}>
            <h2 id="checkout-summary-title" className={styles.summaryTitle}>
              {t('summary')}
            </h2>
            <Link to={paths.cart} className={styles.edit}>
              {t('edit')}
            </Link>
          </div>

          {data ? (
            <>
              <ul className={cx(styles.items, !quote.isCurrent && styles.stale)}>
                {data.lines.map((line) => {
                  const cover = line.coverThumbnailUrl ?? line.coverImageUrl;
                  return (
                    <li key={line.bookId} className={styles.item}>
                      <span className={styles.thumb}>
                        {cover && <img src={cover} alt="" width={44} height={64} loading="lazy" />}
                        <span className={styles.qty}>
                          {formatCount(quantities.get(line.bookId) ?? line.quantity)}
                        </span>
                      </span>
                      <span className={styles.itemTitle}>{line.title}</span>
                      <span className={styles.itemTotal}>
                        {formatMoney(line.lineTotal, data.currency)}
                      </span>
                    </li>
                  );
                })}
              </ul>
              <QuoteTotals quote={data} stale={!quote.isCurrent} />
            </>
          ) : quote.isError ? (
            <p className={styles.problemText} role="alert">
              {errorMessage(quote.error)}
            </p>
          ) : (
            <div className={styles.skeleton} aria-busy="true" aria-label={t('calculating')} />
          )}

          <div className={styles.terms}>
            <Checkbox
              checked={accepted}
              aria-invalid={termsError && !accepted ? true : undefined}
              aria-describedby="terms-documents"
              onChange={(event) => {
                setAccepted(event.target.checked);
                if (event.target.checked) setTermsError(false);
              }}
            >
              {t('accept')}
            </Checkbox>
            <p id="terms-documents" className={styles.documents}>
              <button
                type="button"
                className={styles.docLink}
                onClick={() => {
                  openDocument('PreInformationForm');
                }}
              >
                {t('preInformation')}
              </button>
              <span aria-hidden="true">·</span>
              <button
                type="button"
                className={styles.docLink}
                onClick={() => {
                  openDocument('DistanceSalesContract');
                }}
              >
                {t('contract')}
              </button>
            </p>
            {termsLanguage && (
              <p className={styles.termsLanguage}>
                {t('termsLanguage', { language: languageName(termsLanguage) })}
              </p>
            )}
            {termsError && !accepted && (
              <p className={styles.termsError} role="alert">
                {t('acceptRequired')}
              </p>
            )}
          </div>

          {termsClosed && <CheckoutClosedNotice />}
          {submitError && <FormAlert>{submitError}</FormAlert>}

          <button
            type="submit"
            className={buttonClass('red', 'md', styles.pay)}
            disabled={!canContinue || busy}
          >
            {t('review')} <ForwardArrow />
          </button>
          {whatsAppOrdering && (
            <button
              type="button"
              className={buttonClass('ghost', 'md', cx(styles.pay, styles.whatsApp))}
              disabled={!canContinue || busy}
              onClick={() => {
                startReview('WhatsApp');
              }}
            >
              <Icon name="whatsapp" /> {t('orderWhatsApp')}
            </button>
          )}
          <p className={styles.secure}>
            <Icon name="shield" size={16} /> {t('noPaymentYet')}
          </p>
        </aside>
      </div>

      {data && (
        <div className={styles.mobileBar}>
          <div>
            <p className={styles.mobileLabel}>{i18n.t('cart.total', { ns: 'checkout' })}</p>
            <p className={styles.mobileTotal}>{formatMoney(data.total, data.currency)}</p>
          </div>
          <button
            type="submit"
            className={buttonClass('red', 'sm')}
            disabled={!canContinue || busy}
          >
            {t('review')}
          </button>
        </div>
      )}

      <LegalDocumentsDialog
        dialogRef={dialogRef}
        request={previewRequest}
        tab={documentTab}
        onTab={setDocumentTab}
      />
    </form>
  );
}

export default function CheckoutPage() {
  const { t } = useTranslation('checkout', { keyPrefix: 'checkout' });
  const { status, customer } = useSession();
  const hasLines = useCartStore((state) => state.lines.length > 0);

  if (!hasLines) return <Navigate to={paths.cart} replace />;
  if (status === 'unknown') {
    return (
      <div className={cx('wrap', styles.page)} aria-busy="true">
        <DocumentTitle title={t('title')} />
        <div className={styles.skeletonPage} />
      </div>
    );
  }
  // Remount on sign-in/out (another tab, or an expired session) so defaults follow the session.
  return <CheckoutForm key={customer?.id ?? 'guest'} customer={customer} />;
}
