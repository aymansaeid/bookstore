import { type RefObject, useEffect } from 'react';
import { Link, useLocation } from 'react-router';

import type { NavId } from '@/app/navigation';
import { paths } from '@/app/paths';
import { CurrencySwitcher } from '@/features/currency/CurrencySwitcher';
import { logout, useSession } from '@/features/auth/session';
import { cx } from '@/shared/lib/cx';
import { Icon } from '@/shared/ui/Icon/Icon';
import { Logo } from '@/shared/ui/Logo/Logo';
import { LanguageSwitcher } from '@/shared/ui/LanguageSwitcher/LanguageSwitcher';
import { PrimaryNav } from './PrimaryNav';
import styles from './MobileDrawer.module.css';
import { useTranslation } from 'react-i18next';
interface MobileDrawerProps {
  dialogRef: RefObject<HTMLDialogElement | null>;
  active: NavId | null;
}


export function MobileDrawer({ dialogRef, active }: MobileDrawerProps) {
  const { t } = useTranslation();
  const location = useLocation();
  const { status } = useSession();

  // Any navigation (a link inside, or back/forward) closes the menu.
  useEffect(() => {
    dialogRef.current?.close();
  }, [location.key, dialogRef]);

  const close = () => {
    dialogRef.current?.close();
  };

  return (
    <dialog ref={dialogRef} className={styles.drawer} aria-labelledby="drawer-title">
    <div className={styles.head}>
        <h2 id="drawer-title" className="sr-only">
          {t('drawer.title')}
        </h2>
        <Logo className={styles.logo} alt="" />
        <button
          type="button"
          className={styles.close}
          aria-label={t('drawer.close')}
          onClick={close}
        >
          <Icon name="x" size={22} />
        </button>
      </div>

      <PrimaryNav active={active} label={t('drawer.nav')} variant="drawer" />

      <ul className={styles.secondary}>
        <li>
          <Link to={paths.account.root} className={styles.link}>
            <Icon name="user" />
            {t('account.title')}
          </Link>
        </li>
        <li>
          <Link to={paths.account.wishlist} className={styles.link}>
            <Icon name="heart" />
            {t('drawer.wishlist')}
          </Link>
        </li>
        <li>
          <Link to={paths.trackOrder} className={styles.link}>
            <Icon name="truck" />
            {t('drawer.trackOrder')}
          </Link>
        </li>
        <li>
          {status === 'authenticated' ? (
            <button
              type="button"
              className={cx(styles.link, styles.button)}
              onClick={() => {
                close();
                logout().catch(() => undefined);
              }}
            >
              <Icon name="lock" />
              {t('account.signOut')}
            </button>
          ) : (
            <Link to={paths.login} className={styles.link}>
              <Icon name="lock" />
              {t('account.signIn')}
            </Link>
          )}
        </li>
</ul>

      <LanguageSwitcher variant="inline" className={styles.languages} />
      <CurrencySwitcher variant="inline" className={styles.currency} />
    </dialog>
  );
}
