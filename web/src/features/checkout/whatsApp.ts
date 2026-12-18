/**
 * WhatsApp links (API §5d). Only https://wa.me/ links are ever followed, so a
 * bad response can't send the customer anywhere else.
 */
export const isWhatsAppUrl = (url: string | null | undefined): url is string =>
  typeof url === 'string' && url.startsWith('https://wa.me/');

/** Phones and tablets open the app in place; computers open a new tab. */
const isTouchDevice = () => window.matchMedia('(hover: none) and (pointer: coarse)').matches;

/**
 * Opens the chat with the ready-made message. Returns false when nothing
 * opened (bad link, or a desktop pop-up blocker), so the page keeps its
 * «أرسل الطلب عبر واتساب» button in view.
 */
export function openWhatsApp(url: string | null | undefined): boolean {
  if (!isWhatsAppUrl(url)) return false;
  if (isTouchDevice()) {
    window.location.href = url;
    return true;
  }
  const opened = window.open(url, '_blank');
  if (!opened) return false;
  opened.opener = null; // same as rel="noopener"
  return true;
}

/** wa.me link for a customer's phone (admin «واتساب» button): digits only. */
export function whatsAppChatUrl(phone: string): string | null {
  const digits = phone.replace(/\D+/g, '').replace(/^00/, '');
  return digits.length >= 8 ? `https://wa.me/${digits}` : null;
}
