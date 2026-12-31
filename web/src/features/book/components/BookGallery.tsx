import { type PointerEvent, type ReactNode, useState } from 'react';
import { useTranslation } from 'react-i18next';

import { BookCover } from '@/features/catalog/components/BookCover';
import type { PublicBook } from '@/features/catalog/types';
import { WishlistButton } from '@/features/wishlist/WishlistButton';
import { i18n } from '@/i18n';
import { cx } from '@/shared/lib/cx';
import { formatCount, formatPercent } from '@/shared/lib/format';
import { Icon } from '@/shared/ui/Icon/Icon';
import { toast } from '@/shared/ui/toast/toastStore';

import styles from './BookGallery.module.css';

async function share(title: string) {
  const url = window.location.href;
  try {
    // Phones open the share sheet; desktops copy the link.
    if (typeof navigator.share === 'function') {
      await navigator.share({ title, url });
    } else {
      await navigator.clipboard.writeText(url);
      toast.success(i18n.t('gallery.copied', { ns: 'book' }));
    }
  } catch {
    // The user closed the share sheet: nothing to report.
  }
}

function aim(event: PointerEvent<HTMLDivElement>) {
  const box = event.currentTarget.getBoundingClientRect();
  const x = Math.min(Math.max((event.clientX - box.left) / box.width, 0), 1);
  const y = Math.min(Math.max((event.clientY - box.top) / box.height, 0), 1);
  // Straight on the element: no React render on every mouse move.
  event.currentTarget.style.setProperty('--zoom-x', `${String(x * 100)}%`);
  event.currentTarget.style.setProperty('--zoom-y', `${String(y * 100)}%`);
  event.currentTarget.dataset.zoom = 'on';
}

/**
 * Magnifies the picture under the mouse, inside its own frame. Only for a
 * mouse (CSS: hover + fine pointer); touch screens and keyboards are untouched.
 */
function HoverZoom({ children }: { children: ReactNode }) {
  return (
    <div
      className={styles.zoom}
      onPointerMove={(event) => {
        if (event.pointerType === 'mouse') aim(event);
      }}
      onPointerLeave={(event) => {
        delete event.currentTarget.dataset.zoom;
      }}
    >
      {children}
    </div>
  );
}

/** Spec 5.4 stage: big cover on a patterned paper stage, badges, tools, thumbnails. */
export function BookGallery({ book }: { book: PublicBook }) {
  const { t } = useTranslation('book', { keyPrefix: 'gallery' });
  const images = [...book.images].sort(
    (a, b) => Number(b.isCover) - Number(a.isCover) || a.displayOrder - b.displayOrder,
  );
  const [active, setActive] = useState(0);
  const current = images[active] ?? images[0];

  return (
    <div className={styles.gallery}>
      <div className={styles.stage}>
        <div className={styles.badges}>
          {(book.savingsPercent ?? 0) > 0 && (
            <span className={styles.sale}>
              {t('save', { percent: formatPercent(book.savingsPercent ?? 0) })}
            </span>
          )}
          {book.badges.includes('Bestseller') && (
            <span className={styles.best}>{t('bestseller')}</span>
          )}
          {book.badges.includes('New') && <span className={styles.new}>{t('new')}</span>}
        </div>

        <div className={styles.tools}>
          <WishlistButton book={book} />
          <button
            type="button"
            className={styles.tool}
            aria-label={t('share')}
            onClick={() => {
              void share(book.title);
            }}
          >
            <span>
              <Icon name="send" size={17} />
            </span>
          </button>
        </div>

        <HoverZoom>
          {current && !current.isCover ? (
            // A spine, the back or a page: shown whole, not cut to a cover's shape.
            <div className={styles.photoFrame}>
              <img
                className={styles.photo}
                src={current.url}
                srcSet={current.srcSet || undefined}
                sizes="(max-width: 768px) 70vw, 340px"
                width={current.width ?? undefined}
                height={current.height ?? undefined}
                alt={current.altText ?? ''}
                decoding="async"
              />
            </div>
          ) : (
            <BookCover
              className={styles.cover}
              title={book.title}
              src={current?.url ?? book.coverImageUrl}
              srcSet={current?.srcSet ?? book.coverImageSrcSet}
              sizes="(max-width: 768px) 70vw, 340px"
              priority
            />
          )}
        </HoverZoom>
      </div>

      {images.length > 1 && (
        <ul className={styles.thumbs} aria-label={t('images')}>
          {images.map((image, index) => (
            <li key={image.id}>
              <button
                type="button"
                className={cx(styles.thumb, index === active && styles.thumbActive)}
                aria-label={image.altText ?? t('image', { n: formatCount(index + 1) })}
                aria-pressed={index === active}
                onClick={() => {
                  setActive(index);
                }}
              >
                <img
                  className={image.isCover ? undefined : styles.thumbPhoto}
                  src={image.variants[0]?.url ?? image.url}
                  alt=""
                  width={64}
                  height={88}
                  loading="lazy"
                />
              </button>
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}
