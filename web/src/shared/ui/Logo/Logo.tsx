import logoDark from '@/assets/brand/kitap-efendi-logo-dark.svg';
import logoLight from '@/assets/brand/kitap-efendi-logo.svg';
import { i18n } from '@/i18n';
import { cx } from '@/shared/lib/cx';

import styles from './Logo.module.css';

interface LogoProps {
  className?: string;
  alt?: string;
  /** Header logo is above the fold: load it first (spec §8.4 LCP). */
  priority?: boolean;
  /** 'dark' for dark backgrounds (footer, admin sidebar): light-grey book and moustache. */
  tone?: 'light' | 'dark';
}

/**
 * Full wordmark (spec §2) as a vector: sharp at any size and transparent, so it
 * needs no white box. Height comes from className; width follows the 740×270 ratio.
 */
export function Logo({ className, alt, priority = false, tone = 'light' }: LogoProps) {
  return (
    <img
      className={cx(styles.logo, className)}
      src={tone === 'dark' ? logoDark : logoLight}
      width={170}
      height={62}
      alt={alt ?? i18n.t('siteName')}
      decoding="async"
      fetchPriority={priority ? 'high' : 'auto'}
    />
  );
}