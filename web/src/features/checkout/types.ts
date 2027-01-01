import type {
  ManualPaymentMethod,
  OrderChannel,
  OrderStatus,
  PaymentMethod,
} from '@/shared/api/enums';

/** API guide §5b. */
export interface QuoteRequest {
  lines: { bookId: number; quantity: number }[];
  countryCode: string | null;
  savedAddressId: number | null;
  couponCode: string | null;
  shippingMethod: string | null;
  giftWrap: boolean;
  readingPathId: number | null;
  /** The currency to price and pay in (the visitor's choice); null → the API's default. */
  currency: string | null;
}

export interface QuoteLine {
  bookId: number;
  title: string;
  originalTitle?: string | null;
  slug: string;
  coverImageUrl: string | null;
  coverThumbnailUrl?: string | null;
  unitPrice: number;
  oldPrice: number | null;
  quantity: number;
  lineTotal: number;
  /** false → Checkout.InsufficientStock for this line. */
  available: boolean;
}

export interface ShippingOption {
  code: string;
  /** null for "standard": label it «الشحن العادي». */
  name: string | null;
  carrier: string | null;
  price: number;
  isFree: boolean;
  minDays: number;
  maxDays: number;
  isPickup: boolean;
  isRecommended: boolean;
}

export interface PathDiscount {
  readingPathId: number;
  title: string;
  discountPercentage: number;
  amount: number;
  applied: boolean;
  missingBookIds: number[];
}

export interface QuoteProblem {
  code: string;
  bookId: number | null;
}

export interface Quote {
  currency: string;
  lines: QuoteLine[];
  subtotal: number;
  coupon: { code: string; discountPercentage: number } | null;
  /** Coupon part only. */
  discountAmount: number;
  pathDiscountAmount: number;
  pathDiscount: PathDiscount | null;
  shippingOptions: ShippingOption[];
  selectedShippingMethod: string | null;
  shippingCost: number;
  freeShipping: { threshold: number; remaining: number; qualified: boolean } | null;
  giftWrap: { available: boolean; fee: number; selected: boolean };
  total: number;
  canCheckout: boolean;
  problems: QuoteProblem[];
  /** TRY per USD behind lira amounts; null when priced in dollars. */
  exchangeRate: number | null;
}

/** API §5 ShippingAddressDto. For pickup only recipientName and phone matter. */
export interface ShippingAddressInput {
  recipientName: string;
  phone: string;
  line1: string;
  line2: string | null;
  city: string;
  stateOrProvince: string | null;
  postalCode: string;
  countryCode: string;
}

/** API §5 / §5b / §5c. Exactly one of shippingAddress and savedAddressId. */
export interface CheckoutRequest {
  customerEmail: string;
  lines: { bookId: number; quantity: number }[];
  shippingAddress: ShippingAddressInput | null;
  savedAddressId: number | null;
  couponCode: string | null;
  acceptedTermsVersion: string;
  shippingMethod: string | null;
  giftWrap: boolean;
  giftMessage: string | null;
  language: string;
  readingPathId: number | null;
  /** Required while card payment is off (API §5d). */
  paymentMethod: ManualPaymentMethod;
  channel: OrderChannel;
  /** Always true, and sent only after the review, the checkbox and the confirm sheet. */
  confirmOrder: true;
  /** Exactly the quote total the customer confirmed; never computed here. */
  confirmedTotal: number;
  /** The last quote's currency: the order is priced and paid in it. */
  currency: string;
}

/** API §5d BankAccountDto. */
export interface BankAccount {
  accountHolder: string;
  bankName: string;
  iban: string;
  swift: string | null;
  /** This account's currency: a lira order gets the lira IBAN, a dollar order the dollar one. */
  currency: string;
}

/**
 * API §5d: what the customer needs after a manual order. Also returned by
 * POST /api/orders/payment-instructions for the success and tracking pages.
 */
export interface PaymentInstructions {
  orderNumber: string;
  paymentMethod: PaymentMethod;
  status: OrderStatus;
  total: number;
  currency: string;
  /** Bank transfer only. */
  paymentDueAtUtc: string | null;
  /** Only while a transfer is still awaited. */
  bankAccount: BankAccount | null;
  transferDescription: string;
  /** null when the store has no WhatsApp number. */
  whatsAppUrl: string | null;
}

/**
 * Manual payments return `payment` and no checkoutUrl; the card flow (off
 * for now) returns checkoutUrl to redirect to.
 */
export interface CheckoutResponse {
  orderNumber: string;
  checkoutUrl: string | null;
  expiresAtUtc: string | null;
  payment?: PaymentInstructions | null;
}

export type PaymentUnavailableReason =
  | 'CountryNotSupported'
  | 'CurrencyNotSupported'
  | 'OrderTotalTooHigh'
  | 'CountryRequired'
  | 'Disabled';

/** API §5d GET /api/orders/payment-methods. */
export interface PaymentMethodOption {
  method: PaymentMethod;
  available: boolean;
  unavailableReason: PaymentUnavailableReason | null;
}

export interface PaymentMethods {
  methods: PaymentMethodOption[];
  transferHoldHours: number;
  cashOnDeliveryMaxTotal: number | null;
  whatsAppOrdering: boolean;
}

/** API §5c POST /api/legal/checkout-preview. */
export interface LegalPreviewRequest {
  language: string;
  quote: QuoteRequest;
  buyer: {
    name: string;
    email: string | null;
    phone: string;
    line1: string | null;
    line2: string | null;
    city: string | null;
    stateOrProvince: string | null;
    postalCode: string | null;
    countryCode: string | null;
  };
}

export type LegalDocumentType = 'PreInformationForm' | 'DistanceSalesContract';

export interface RenderedLegalDocument {
  type: LegalDocumentType;
  version: string;
  title: string;
  /** Safe server-rendered fragment (no scripts possible), §5c. */
  html: string;
  /**
   * The text's own language. It differs from the page's when that language's
   * texts aren't published yet (Turkish → English → Arabic). Older APIs omit it.
   */
  language?: string;
}

export interface LegalPreview {
  preInformationForm: RenderedLegalDocument | null;
  distanceSalesContract: RenderedLegalDocument | null;
}

/** Development stand-in for the payment provider (API §5, mock payment page). */
export interface MockPaymentSession {
  sessionId: string;
  orderNumber: string;
  total: number;
  currency: string;
  expiresAtUtc: string;
  status: 'Open' | 'Completed' | 'Expired';
}
