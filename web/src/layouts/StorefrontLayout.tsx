import { Outlet, useMatches } from 'react-router';

import { useShippingSummary } from '@/features/store/queries';
import { AnnouncementBar } from '@/layouts/storefront/AnnouncementBar';
import { BottomNav } from '@/layouts/storefront/BottomNav';
import { EfendiFab } from '@/layouts/storefront/EfendiFab';
import { isShellHandle, type ShellHandle } from '@/layouts/storefront/shellHandle';
import { SiteFooter } from '@/layouts/storefront/SiteFooter';
import { SiteHeader } from '@/layouts/storefront/SiteHeader';
import { TestModeBanner } from '@/layouts/storefront/TestModeBanner';
import { Toaster } from '@/shared/ui/toast/Toaster';

import { LanguageAlternates } from '@/layouts/storefront/LanguageAlternates';
import { LanguageSuggestion } from '@/layouts/storefront/LanguageSuggestion';
import { useTranslation } from 'react-i18next';
import styles from './StorefrontLayout.module.css';

function useShellOptions(): ShellHandle {
  const matches = useMatches();
  return matches.reduce<ShellHandle>(
    (options, match) => (isShellHandle(match.handle) ? { ...options, ...match.handle } : options),
    {},
  );
}

/** Storefront frame: announcement bar, header, page, footer, bottom nav / FAB. */
export default function StorefrontLayout() {
  const { t } = useTranslation();
  const { hideFooter = false, hideFab = false } = useShellOptions();
  const shipping = useShippingSummary();

  return (
   <div className={styles.shell}>
        <a href="#main-content" className={styles.skip}>
          {t('skipToContent')}
        </a>
      <LanguageAlternates />
      <LanguageSuggestion />
      <TestModeBanner />
      <AnnouncementBar
        freeShippingThreshold={shipping.freeShippingThreshold}
        currency={shipping.currency}
        countriesShippedTo={shipping.countries}
      />
      <SiteHeader />
      <main id="main-content" tabIndex={-1} className={styles.main}>
        <Outlet />
      </main>
      {!hideFooter && <SiteFooter />}
      {!hideFab && <EfendiFab />}
      <BottomNav />
      <Toaster />
    </div>
  );
}
