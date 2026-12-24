/** Build-time flags, read once. Import from here, never from import.meta.env directly. */
export const env = {
  isDev: import.meta.env.DEV,
  /**
   * The backend only issues mock checkout URLs in Development (it refuses to
   * start with the mock provider otherwise), so the page exists in dev builds
   * and when explicitly enabled for a preview build.
   */
  mockPaymentsEnabled: import.meta.env.DEV || import.meta.env.VITE_ENABLE_MOCK_PAYMENTS === 'true',
  /** '' = same origin (dev proxy). No trailing slash. */
  apiBaseUrl: (import.meta.env.VITE_API_BASE_URL ?? '').trim().replace(/\/+$/, ''),
  /**
   * Comma-separated UI languages switched on, e.g. "ar,en,tr". Arabic is
   * always on. A language goes live only when its translations are complete.
   */
  languages: (import.meta.env.VITE_LANGUAGES ?? 'ar').split(',').map((code) => code.trim()),
  /** The store's WhatsApp, digits with country code (905551234567); '' hides WhatsApp links. */
  whatsAppNumber: (import.meta.env.VITE_WHATSAPP_NUMBER ?? '').replace(/\D/g, ''),
} as const;
