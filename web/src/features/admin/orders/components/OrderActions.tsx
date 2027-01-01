import { useState } from 'react';

import styles from '@/features/admin/components/admin.module.css';
import { PICKUP_METHOD } from '@/features/checkout/shipping';
import { isApiError } from '@/shared/api/ApiError';
import { formatCount, formatDateTime, formatMoney } from '@/shared/lib/format';
import { Button } from '@/shared/ui/Button/Button';
import { FormAlert, TextAreaField, TextField } from '@/shared/ui/form/Field';

import { type AdminOrder, adminOrdersApi, type ConfirmTransferBody } from '../api';
import { CARRIERS } from '../labels';
import { useOrderAction } from '../queries';

/**
 * «٢٬٤٠٠٫٥», «2,400.50», «2400,5» → the number; anything else → null.
 * A comma before 1–2 final digits is a decimal comma; otherwise a thousands mark.
 */
function parseAmount(text: string): number | null {
  let western = text
    .trim()
    .replace(/[٠-٩]/g, (digit) => String(digit.charCodeAt(0) - 0x0660))
    .replace(/[\s٬]/g, '')
    .replace('٫', '.');
  if (!western.includes('.')) western = western.replace(/,(\d{1,2})$/, '.$1');
  western = western.replace(/,/g, '');
  if (!/^\d+(\.\d{1,2})?$/.test(western)) return null;
  const value = Number(western);
  return value > 0 ? value : null;
}

/**
 * Bank transfer arrived (API §10): amount received (defaults to the total)
 * and an optional receipt number. Less than the total answers 409
 * Order.TransferAmountShort; the admin can then accept it knowingly.
 */
function ConfirmTransferAction({ order }: { order: AdminOrder }) {
  const [amount, setAmount] = useState(String(order.total));
  const [reference, setReference] = useState('');
  const [short, setShort] = useState(false);
  const action = useOrderAction(
    order.id,
    (body: ConfirmTransferBody) => adminOrdersApi.confirmTransfer(order.id, body),
    'سُجّل وصول التحويل، وأُرسل تأكيد الطلب إلى العميل.',
  );
  const value = parseAmount(amount);

  const send = (acceptShortfall: boolean) => {
    if (value === null) return;
    const text = reference.trim();
    action.mutate(
      { amountReceived: value, bankReference: text === '' ? null : text, acceptShortfall },
      {
        onError: (error) => {
          if (isApiError(error) && error.code === 'Order.TransferAmountShort') setShort(true);
        },
        onSuccess: () => {
          setShort(false);
        },
      },
    );
  };

  return (
    <form
      className={styles.actionForm}
      onSubmit={(event) => {
        event.preventDefault();
        send(false);
      }}
    >
      <p className={styles.actionTitle}>تأكيد وصول التحويل</p>
      <p className={styles.muted}>
        بعد أن ترى المبلغ في حساب البنك: يصبح الطلب «قيد التجهيز» ويصل العميلَ تأكيد الطلب.
      </p>
      <TextField
        label={`المبلغ الواصل ${order.currency === 'USD' ? 'بالدولار' : 'بالليرة'} (الإجمالي ${formatMoney(order.total, order.currency)})`}
        dir="ltr"
        inputMode="decimal"
        autoComplete="off"
        value={amount}
        error={amount.trim() !== '' && value === null ? 'أدخل مبلغاً صحيحاً' : undefined}
        onChange={(event) => {
          setAmount(event.target.value);
          setShort(false);
        }}
      />
      <TextField
        label="رقم الإيصال أو مرجع التحويل (اختياري)"
        dir="ltr"
        maxLength={100}
        autoComplete="off"
        value={reference}
        onChange={(event) => {
          setReference(event.target.value);
        }}
      />
      {short && value !== null && (
        <FormAlert>
          {`المبلغ الواصل (${formatMoney(value, order.currency)}) أقل من إجمالي الطلب (${formatMoney(order.total, order.currency)}). أكّده فقط إن قبلت النقص.`}
        </FormAlert>
      )}
      <div className={styles.buttons}>
        {short ? (
          <Button
            variant="red"
            size="sm"
            disabled={value === null || action.isPending}
            onClick={() => {
              send(true);
            }}
          >
            {action.isPending ? 'جارٍ الحفظ…' : 'تأكيد رغم النقص'}
          </Button>
        ) : (
          <Button
            type="submit"
            variant="ink"
            size="sm"
            disabled={value === null || action.isPending}
          >
            {action.isPending ? 'جارٍ الحفظ…' : 'تأكيد وصول التحويل'}
          </Button>
        )}
      </div>
    </form>
  );
}

const EXTEND_HOURS = [24, 48, 72] as const;

/** More time for an unpaid transfer (API §10): from the deadline, or from now if it passed. */
function ExtendPaymentAction({ order }: { order: AdminOrder }) {
  const [hours, setHours] = useState<number>(24);
  const action = useOrderAction(
    order.id,
    (value: number) => adminOrdersApi.extendPayment(order.id, value),
    'مُدّدت مهلة التحويل.',
  );
  return (
    <form
      className={styles.actionForm}
      onSubmit={(event) => {
        event.preventDefault();
        action.mutate(hours);
      }}
    >
      <p className={styles.actionTitle}>تمديد مهلة التحويل</p>
      <p className={styles.muted}>
        {order.paymentDueAtUtc
          ? `المهلة الحالية: ${formatDateTime(order.paymentDueAtUtc)}. تُضاف المدة إليها، أو إلى الآن إن كانت قد انتهت.`
          : 'تُضاف المدة إلى المهلة الحالية.'}
      </p>
      <div className={styles.buttons} role="radiogroup" aria-label="مدة التمديد">
        {EXTEND_HOURS.map((value) => (
          <Button
            key={value}
            variant={hours === value ? 'ink' : 'ghost'}
            size="sm"
            role="radio"
            aria-checked={hours === value}
            onClick={() => {
              setHours(value);
            }}
          >
            {`${formatCount(value)} ساعة`}
          </Button>
        ))}
      </div>
      <div className={styles.buttons}>
        <Button type="submit" variant="ink" size="sm" disabled={action.isPending}>
          {action.isPending ? 'جارٍ الحفظ…' : `تمديد ${formatCount(hours)} ساعة`}
        </Button>
      </div>
    </form>
  );
}

/** Cash on delivery: the store called the customer and they confirmed (API §10). */
function ConfirmCodAction({ order }: { order: AdminOrder }) {
  const [note, setNote] = useState('');
  const action = useOrderAction(
    order.id,
    (text: string | null) => adminOrdersApi.confirmCod(order.id, text),
    'أُكّد الطلب، وأُرسل تأكيده إلى العميل.',
  );
  return (
    <form
      className={styles.actionForm}
      onSubmit={(event) => {
        event.preventDefault();
        const text = note.trim();
        action.mutate(text === '' ? null : text);
      }}
    >
      <p className={styles.actionTitle}>تأكيد طلب الدفع عند الاستلام</p>
      <p className={styles.muted}>
        بعد الاتصال بالعميل وتأكيده الطلب: يُحجز المخزون نهائياً ويصبح الطلب جاهزاً للشحن، ويصل
        العميلَ تأكيد الطلب.
      </p>
      <TextAreaField
        label="ملاحظة (اختياري، تُحفظ في السجل)"
        rows={2}
        maxLength={300}
        value={note}
        onChange={(event) => {
          setNote(event.target.value);
        }}
      />
      <div className={styles.buttons}>
        <Button type="submit" variant="ink" size="sm" disabled={action.isPending}>
          {action.isPending ? 'جارٍ الحفظ…' : 'تأكيد الطلب (تم الاتصال)'}
        </Button>
      </div>
    </form>
  );
}

function TrackingForm({
  order,
  mode,
  onDone,
}: {
  order: AdminOrder;
  mode: 'ship' | 'correct';
  onDone?: () => void;
}) {
  const pickup = order.shippingMethodCode === PICKUP_METHOD;
  const [carrier, setCarrier] = useState(
    order.shippingCarrier ?? (pickup ? 'استلام من المكتبة' : ''),
  );
  const [tracking, setTracking] = useState(order.trackingNumber ?? '');
  const action = useOrderAction(
    order.id,
    ({ c, t }: { c: string; t: string }) =>
      mode === 'ship'
        ? adminOrdersApi.ship(order.id, c, t)
        : adminOrdersApi.correctTracking(order.id, c, t),
    mode === 'ship' ? 'شُحن الطلب، وأُرسل بريد إلى العميل.' : 'صُحّحت معلومات الشحن.',
  );
  const valid = carrier.trim() !== '' && tracking.trim() !== '';
  const listId = `carriers-${mode}`;

  return (
    <form
      className={styles.actionForm}
      onSubmit={(event) => {
        event.preventDefault();
        if (!valid) return;
        action.mutate({ c: carrier.trim(), t: tracking.trim() }, { onSuccess: onDone });
      }}
    >
      <p className={styles.actionTitle}>
        {mode === 'ship' ? 'شحن الطلب' : 'تصحيح شركة الشحن أو رقم التتبع'}
      </p>
      <p className={styles.muted}>
        {mode === 'ship'
          ? 'يتحول الطلب إلى «مشحون» ويصل العميلَ بريد فيه رقم التتبع.'
          : 'لتصحيح خطأ في الكتابة فقط. لا يُرسل بريد جديد.'}
      </p>
      <TextField
        label="شركة الشحن"
        list={listId}
        maxLength={100}
        value={carrier}
        onChange={(event) => {
          setCarrier(event.target.value);
        }}
      />
      <datalist id={listId}>
        {CARRIERS.map((name) => (
          <option key={name} value={name} />
        ))}
      </datalist>
      <TextField
        label={pickup ? 'رقم الإيصال أو مرجع الاستلام' : 'رقم التتبع'}
        dir="ltr"
        maxLength={100}
        autoComplete="off"
        value={tracking}
        onChange={(event) => {
          setTracking(event.target.value);
        }}
      />
      <div className={styles.buttons}>
        <Button type="submit" variant="ink" size="sm" disabled={!valid || action.isPending}>
          {action.isPending ? 'جارٍ الحفظ…' : mode === 'ship' ? 'شحن وإبلاغ العميل' : 'حفظ التصحيح'}
        </Button>
        {onDone && (
          <Button variant="ghost" size="sm" onClick={onDone}>
            إلغاء
          </Button>
        )}
      </div>
    </form>
  );
}

function DeliverAction({ order }: { order: AdminOrder }) {
  const [confirming, setConfirming] = useState(false);
  // Cash on delivery: delivery is when the money is collected and counts as revenue.
  const cod = order.paymentMethod === 'CashOnDelivery';
  const action = useOrderAction(
    order.id,
    () => adminOrdersApi.deliver(order.id),
    cod ? 'سُجّل التسليم وقبض المبلغ.' : 'سُجّل التسليم.',
  );
  return (
    <div className={styles.actionForm}>
      <p className={styles.actionTitle}>{cod ? 'التسليم وقبض المبلغ' : 'تأكيد التسليم'}</p>
      <p className={styles.muted}>
        {cod
          ? `عند تسليم الطلب واستلام ${formatMoney(order.total, order.currency)} نقداً. تبدأ بعدها مهلة الإرجاع.`
          : 'عند وصول الطلب إلى العميل. تبدأ بعدها مهلة الإرجاع.'}
      </p>
      {confirming ? (
        <div className={styles.buttons}>
          <Button
            variant="ink"
            size="sm"
            disabled={action.isPending}
            onClick={() => {
              action.mutate(undefined);
            }}
          >
            {action.isPending ? 'جارٍ الحفظ…' : cod ? 'نعم، سُلّم وقُبض المبلغ' : 'نعم، وصل الطلب'}
          </Button>
          <Button
            variant="ghost"
            size="sm"
            onClick={() => {
              setConfirming(false);
            }}
          >
            تراجع
          </Button>
        </div>
      ) : (
        <div className={styles.buttons}>
          <Button
            variant="ghost"
            size="sm"
            onClick={() => {
              setConfirming(true);
            }}
          >
            {cod ? 'تم التسليم وقبض المبلغ' : 'تمّ التسليم'}
          </Button>
        </div>
      )}
    </div>
  );
}

function CancelAction({ order }: { order: AdminOrder }) {
  const [open, setOpen] = useState(false);
  const [reason, setReason] = useState('');
  const action = useOrderAction(
    order.id,
    (text: string) => adminOrdersApi.cancel(order.id, text),
    'أُلغي الطلب وأُبلغ العميل.',
  );
  const manual = order.paymentMethod !== 'Card';
  // Card payments are refunded automatically; manual ones never are (API §10).
  const paid = order.status === 'Paid' && !manual;
  // A cash-on-delivery parcel that came back: refused at the door.
  const refusedParcel = order.paymentMethod === 'CashOnDelivery' && order.status === 'Shipped';
  const openLabel = refusedParcel ? 'رفض الاستلام / رجع الطرد' : 'إلغاء الطلب';

  if (!open) {
    return (
      <div className={styles.buttons}>
        <Button
          variant="ghost"
          size="sm"
          onClick={() => {
            setOpen(true);
          }}
        >
          {openLabel}
        </Button>
      </div>
    );
  }

  return (
    <form
      className={`${styles.actionForm} ${styles.danger}`}
      onSubmit={(event) => {
        event.preventDefault();
        if (reason.trim() !== '') action.mutate(reason.trim());
      }}
    >
      <p className={styles.actionTitle}>
        {refusedParcel ? 'رفض الاستلام / رجع الطرد' : 'إلغاء الطلب نهائياً'}
      </p>
      <p className={styles.muted}>
        {paid
          ? `يُسترد ${formatMoney(order.total, order.currency)} تلقائياً إلى وسيلة الدفع، وتعود الكتب إلى المخزون، ويُستعاد استخدام الكوبون، ويصل العميلَ بريد. لا يمكن التراجع.`
          : refusedParcel
            ? 'يُلغى الطلب وتعود الكتب إلى المخزون ويصل العميلَ بريد. لا يمكن التراجع.'
            : manual
              ? 'تعود الكتب إلى المخزون ويصل العميلَ بريد. إن كان المبلغ قد وصل، أرجعه للزبون يدوياً. لا يمكن التراجع.'
              : 'تعود الكتب إلى المخزون ويصل العميلَ بريد. لا يمكن التراجع.'}
      </p>
      <TextAreaField
        label="سبب الإلغاء (يُحفظ في السجل)"
        rows={3}
        maxLength={500}
        value={reason}
        onChange={(event) => {
          setReason(event.target.value);
        }}
      />
      <div className={styles.buttons}>
        <Button
          type="submit"
          variant="red"
          size="sm"
          disabled={reason.trim() === '' || action.isPending}
        >
          {action.isPending
            ? 'جارٍ الإلغاء…'
            : paid
              ? 'إلغاء واسترداد المبلغ'
              : refusedParcel
                ? 'تأكيد رجوع الطرد'
                : 'إلغاء الطلب'}
        </Button>
        <Button
          variant="ghost"
          size="sm"
          onClick={() => {
            setOpen(false);
          }}
        >
          تراجع
        </Button>
      </div>
    </form>
  );
}

/** The action card, built from allowedActions only (API §10). */
export function OrderActions({ order }: { order: AdminOrder }) {
  const [correcting, setCorrecting] = useState(false);
  const can = (action: AdminOrder['allowedActions'][number]) =>
    order.allowedActions.includes(action);

  if (order.allowedActions.length === 0) {
    return <p className={styles.muted}>لا إجراءات متاحة لهذا الطلب في حالته الحالية.</p>;
  }

  return (
    <div className={styles.facts}>
      {can('ConfirmTransfer') && <ConfirmTransferAction order={order} />}
      {can('ConfirmCashOnDelivery') && <ConfirmCodAction order={order} />}
      {can('ExtendPaymentDeadline') && <ExtendPaymentAction order={order} />}
      {can('Ship') && <TrackingForm order={order} mode="ship" />}
      {can('Deliver') && <DeliverAction order={order} />}
      {can('CorrectTracking') &&
        (correcting ? (
          <TrackingForm
            order={order}
            mode="correct"
            onDone={() => {
              setCorrecting(false);
            }}
          />
        ) : (
          <div className={styles.buttons}>
            <Button
              variant="ghost"
              size="sm"
              onClick={() => {
                setCorrecting(true);
              }}
            >
              تصحيح رقم التتبع
            </Button>
          </div>
        ))}
      {can('Cancel') && <CancelAction order={order} />}
    </div>
  );
}
