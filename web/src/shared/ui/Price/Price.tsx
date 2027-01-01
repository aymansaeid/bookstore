import { moneyParts } from '@/shared/lib/format';

/**
 * A big price with a smaller sign, in the currency the API sent: «٢٬٤٠٠ ₺»
 * (sign after) or «$12.50» (sign first, kept left-to-right in Arabic).
 * Renders inside the parent's price element, which styles `small`.
 */
export function PriceText({ amount, currency }: { amount: number; currency: string }) {
  const parts = moneyParts(amount, currency);
  if (!parts.sign) return <>{parts.text}</>;
  return parts.before ? (
    <bdi dir="ltr">
      <small>{parts.sign}</small>
      {parts.number}
    </bdi>
  ) : (
    <>
      {parts.number}
      <small>{parts.sign}</small>
    </>
  );
}
