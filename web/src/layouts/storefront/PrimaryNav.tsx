import { Link } from 'react-router';

import { type NavId, primaryNav } from '@/app/navigation';
import { useEfendiAvailable } from '@/features/assistant/queries';
import { cx } from '@/shared/lib/cx';
import { Spark } from '@/shared/ui/Spark/Spark';
import { useTranslation } from 'react-i18next';
import styles from './PrimaryNav.module.css';

interface PrimaryNavProps {
  active: NavId | null;
  label: string;
  variant?: 'bar' | 'drawer';
  className?: string;
}

export function PrimaryNav({ active, label, variant = 'bar', className }: PrimaryNavProps) {
  const { t } = useTranslation();
  // «اسأل أفندي» only while Efendi is on (GET /api/assistant/status).
  const efendi = useEfendiAvailable();
  const items = efendi ? primaryNav : primaryNav.filter((item) => item.id !== 'ask');
  return (
    <nav aria-label={label} className={cx(variant === 'drawer' && styles.drawer, className)}>
      <ul className={styles.list}>
        {items.map((item) => {
          const isActive = item.id === active;
          return (
            <li key={item.id}>
              <Link
                to={item.to}
                className={cx(styles.link, isActive && styles.active)}
                aria-current={isActive ? 'page' : undefined}
              >
                {item.spark && <Spark size={14} />}
                {t(`nav.${item.id}`)}
                {item.aiBadge && (
                  <span className={styles.ai} lang="en">
                    AI
                  </span>
                )}
              </Link>
            </li>
          );
        })}
      </ul>
    </nav>
  );
}
