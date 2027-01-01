import type { OrderDocument } from '@/features/orders/types';
import type { OrderChannel, OrderStatus, PaymentMethod } from '@/shared/api/enums';
import type { PagedResult } from '@/shared/api/types';

import { adminRequest } from '../session';

/** API §10 AdminOrderSummaryDto. */
export interface AdminOrderSummary {
  id: number;
  orderNumber: string;
  customerEmail: string;
  recipientName: string;
  countryCode: string;
  status: OrderStatus;
  itemCount: number;
  total: number;
  currency: string;
  createdAtUtc: string;
  paidAtUtc: string | null;
  shippedAtUtc: string | null;
}

export type OrderAction =
  | 'ConfirmTransfer'
  | 'ExtendPaymentDeadline'
  | 'ConfirmCashOnDelivery'
  | 'Ship'
  | 'Deliver'
  | 'CorrectTracking'
  | 'Cancel';

/** API §10 AdminOrderDetailsDto. */
export interface AdminOrder {
  id: number;
  orderNumber: string;
  customerEmail: string;
  status: OrderStatus;
  shippingAddress: {
    recipientName: string;
    phone: string;
    line1: string;
    line2: string | null;
    city: string;
    stateOrProvince: string | null;
    postalCode: string;
    countryCode: string;
  };
  lines: {
    bookId: number;
    title: string;
    quantity: number;
    unitPrice: number;
    lineTotal: number;
  }[];
  subtotal: number;
  shippingCost: number;
  /** Coupon part only. */
  discountAmount: number;
  total: number;
  /** The customer's currency, frozen with the order. */
  currency: string;
  /** TRY per USD the order was priced at; null for dollar orders. */
  exchangeRate: number | null;
  /** The total in the store's base currency (USD). */
  totalInBaseCurrency: number | null;
  appliedCouponCode: string | null;
  shippingCarrier: string | null;
  trackingNumber: string | null;
  cancellationReason: string | null;
  checkoutSessionId: string | null;
  paymentReference: string | null;
  createdAtUtc: string;
  paidAtUtc: string | null;
  shippedAtUtc: string | null;
  deliveredAtUtc: string | null;
  cancelledAtUtc: string | null;
  /** Render buttons from this, never from the status (API §10). */
  allowedActions: OrderAction[];
  shippingMethodCode: string;
  shippingMethodName: string | null;
  giftWrap: boolean;
  giftWrapFee: number;
  giftMessage: string | null;
  cancelledByCustomer: boolean;
  pathDiscountAmount: number;
  readingPathId: number | null;
  /** API §5d/§10. */
  paymentMethod: PaymentMethod;
  channel: OrderChannel;
  /** Unpaid bank transfer: when it is cancelled automatically. */
  paymentDueAtUtc: string | null;
  /** Cash on delivery confirmed by phone. */
  confirmedAtUtc: string | null;
}

export interface ConfirmTransferBody {
  amountReceived: number;
  bankReference: string | null;
  /** After 409 Order.TransferAmountShort: accept less than the total. */
  acceptShortfall: boolean;
}

export interface OrderListFilter {
  status: OrderStatus | null;
  search: string;
  page: number;
}

export const ADMIN_ORDERS_PAGE_SIZE = 20;

const BASE = '/api/admin/orders';
const one = (id: number) => `${BASE}/${String(id)}`;

export const adminOrdersApi = {
  list: ({ status, search, page }: OrderListFilter, signal?: AbortSignal) =>
    adminRequest<PagedResult<AdminOrderSummary>>(BASE, {
      query: { status, search: search || undefined, page, pageSize: ADMIN_ORDERS_PAGE_SIZE },
      signal,
    }),
  get: (id: number) => adminRequest<AdminOrder>(one(id)),
  /** Emails the customer. */
  ship: (id: number, carrier: string, trackingNumber: string) =>
    adminRequest<AdminOrder>(`${one(id)}/ship`, {
      method: 'POST',
      body: { carrier, trackingNumber },
    }),
  /** Fixes a typo; no new email. */
  correctTracking: (id: number, carrier: string, trackingNumber: string) =>
    adminRequest<AdminOrder>(`${one(id)}/tracking`, {
      method: 'PUT',
      body: { carrier, trackingNumber },
    }),
  deliver: (id: number) => adminRequest<AdminOrder>(`${one(id)}/deliver`, { method: 'POST' }),
  /** Refunds if paid, restocks, gives the coupon use back, emails the customer. */
  cancel: (id: number, reason: string) =>
    adminRequest<AdminOrder>(`${one(id)}/cancel`, { method: 'POST', body: { reason } }),
  documents: (id: number) => adminRequest<OrderDocument[]>(`${one(id)}/documents`),
  /** The transfer arrived: Paid, stock sold, confirmation email. 409 Order.TransferAmountShort if short. */
  confirmTransfer: (id: number, body: ConfirmTransferBody) =>
    adminRequest<AdminOrder>(`${one(id)}/confirm-transfer`, { method: 'POST', body }),
  /** 1–168 more hours for an unpaid transfer (from the deadline, or from now if it passed). */
  extendPayment: (id: number, hours: number) =>
    adminRequest<AdminOrder>(`${one(id)}/extend-payment`, { method: 'POST', body: { hours } }),
  /** Cash on delivery confirmed by phone: Confirmed, stock sold, confirmation email. */
  confirmCod: (id: number, note: string | null) =>
    adminRequest<AdminOrder>(`${one(id)}/confirm-cod`, { method: 'POST', body: { note } }),
};
