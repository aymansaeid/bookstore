import { useQuery } from '@tanstack/react-query';
import type { RefObject } from 'react';
import { useTranslation } from 'react-i18next';

import { directionOfCode, languageName, UI_LANGUAGE } from '@/app/locale';
import { checkoutApi } from '@/features/checkout/api';
import type { LegalDocumentType, LegalPreviewRequest } from '@/features/checkout/types';
import legalText from '@/features/legal/legalText.module.css';
import { errorMessage } from '@/shared/api/errorMessages';
import { cx } from '@/shared/lib/cx';
import { Button } from '@/shared/ui/Button/Button';
import { Icon } from '@/shared/ui/Icon/Icon';

import styles from './LegalDocumentsDialog.module.css';

const LEGAL_TABS = [
  { type: 'PreInformationForm', key: 'preInformation' },
  { type: 'DistanceSalesContract', key: 'contract' },
] as const satisfies readonly { type: LegalDocumentType; key: string }[];

function DocumentBody({ request, tab }: { request: LegalPreviewRequest; tab: LegalDocumentType }) {
  const { t } = useTranslation('checkout', { keyPrefix: 'legal' });

  // Fetched on demand: this endpoint shares the quote's 30 requests a minute (§5c).
  const preview = useQuery({
    queryKey: ['legal-preview', request] as const,
    queryFn: () => checkoutApi.legalPreview(request),
    staleTime: 5 * 60_000,
    retry: false,
  });

  if (preview.isPending) {
    return (
      <div className={styles.loading} aria-busy="true" aria-label={t('preparing')}>
        <p className={styles.state}>{t('preparing')}</p>
        <span className={styles.bar} />
        <span className={styles.bar} />
        <span className={cx(styles.bar, styles.short)} />
      </div>
    );
  }
  if (preview.isError) {
    return (
      <p className={styles.state} role="alert">
        {errorMessage(preview.error)}
      </p>
    );
  }

  const document =
    tab === 'PreInformationForm'
      ? preview.data.preInformationForm
      : preview.data.distanceSalesContract;
  if (!document) {
    return <p className={styles.state}>{t('notPublished')}</p>;
  }

  // Not published in this language yet: the text in force, in its own language.
  const other = document.language && document.language !== UI_LANGUAGE ? document.language : null;
  return (
    <>
      {other && (
        <p className={styles.notice}>{t('inLanguage', { language: languageName(other) })}</p>
      )}
      <article
        className={styles.document}
        aria-label={document.title}
        lang={other ?? undefined}
        dir={other ? directionOfCode(other) : undefined}
      >
        <header className={styles.docHead}>
          <span className={styles.docIcon} aria-hidden="true">
            <Icon name="doc" size={20} />
          </span>
          <div>
            <h3 className={styles.docTitle}>{document.title}</h3>
            <p className={styles.docMeta}>
              <span dir="ltr">v{document.version}</span>
              {' · '}
              {t('preparedFor')}
            </p>
          </div>
        </header>
        {/* Safe fragment rendered by the server, no scripts possible (§5c). */}
        <div className={legalText.legal} dangerouslySetInnerHTML={{ __html: document.html }} />
      </article>
    </>
  );
}

interface LegalDocumentsDialogProps {
  dialogRef: RefObject<HTMLDialogElement | null>;
  /** Built when the customer opens a document; null = nothing to show yet. */
  request: LegalPreviewRequest | null;
  tab: LegalDocumentType;
  onTab: (tab: LegalDocumentType) => void;
}

/**
 * The two documents filled in with this cart and buyer, before ordering (§5c).
 * A bottom sheet on phones, a centred window from 768px.
 */
export function LegalDocumentsDialog({
  dialogRef,
  request,
  tab,
  onTab,
}: LegalDocumentsDialogProps) {
  const { t } = useTranslation('checkout');
  const close = () => {
    dialogRef.current?.close();
  };

  return (
    <dialog ref={dialogRef} className={styles.dialog} aria-labelledby="legal-dialog-title">
      <div className={styles.head}>
        <span className={styles.handle} aria-hidden="true" />
        <div className={styles.headText}>
          <h2 id="legal-dialog-title" className={styles.title}>
            {t('legal.title')}
          </h2>
          <p className={styles.subtitle}>{t('legal.subtitle')}</p>
        </div>
        <button
          type="button"
          className={styles.close}
          aria-label={t('legal.close')}
          onClick={close}
        >
          <Icon name="x" size={22} />
        </button>
      </div>

      <div className={styles.tabs} role="group" aria-label={t('legal.title')}>
        {LEGAL_TABS.map((item) => (
          <button
            key={item.type}
            type="button"
            className={cx(styles.tab, item.type === tab && styles.active)}
            aria-pressed={item.type === tab}
            onClick={() => {
              onTab(item.type);
            }}
          >
            {t(`checkout.${item.key}`)}
          </button>
        ))}
      </div>

      <div className={styles.scroll}>
        {request ? <DocumentBody request={request} tab={tab} /> : null}
      </div>

      <div className={styles.foot}>
        <Button variant="ink" className={styles.done} onClick={close}>
          {t('legal.done')}
        </Button>
      </div>
    </dialog>
  );
}
