import { useId } from 'react';
import { useLocation, useNavigate } from 'react-router';

import { searchUrl } from '@/app/navigation';
import { paths } from '@/app/paths';
import { cx } from '@/shared/lib/cx';
import { Icon } from '@/shared/ui/Icon/Icon';
import { useTranslation } from 'react-i18next';
import styles from './HeaderSearch.module.css';

/**
 * Header search (spec §4.1): the catalog search (API §4d). Search by meaning,
 * by photo and by voice aren't built, so there's no camera, mic or «بحث ذكي».
 */
export function HeaderSearch({ className }: { className?: string }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const { pathname, search } = useLocation();
  const inputId = useId();
  // Mirror ?q= on the search page; `key` remounts the input when it changes.
  const currentQuery =
    pathname === paths.search ? (new URLSearchParams(search).get('q') ?? '') : '';

  return (
    <form
      role="search"
      className={cx(styles.form, className)}
      onSubmit={(event) => {
        event.preventDefault();
        const value = new FormData(event.currentTarget).get('q');
        const query = typeof value === 'string' ? value.trim() : '';
        void navigate(query ? searchUrl(query) : paths.search);
      }}
    >
      <Icon name="search" className={styles.searchIcon} />
      <label htmlFor={inputId} className="sr-only">
        {t('search.label')}
      </label>
      <input
        key={currentQuery}
        id={inputId}
        name="q"
        type="search"
        className={styles.input}
        defaultValue={currentQuery}
        placeholder={t('search.placeholder')}
        autoComplete="off"
        enterKeyHint="search"
        maxLength={200}
      />
      <button type="submit" className={styles.submit}>
        <Icon name="search" size={14} />
        <em className={styles.submitLabel}>{t('search.submit')}</em>
      </button>
    </form>
  );
}
