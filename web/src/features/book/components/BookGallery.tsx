import { type KeyboardEvent, type PointerEvent, useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';

import { UI_DIRECTION } from '@/app/locale';
import { BookCover } from '@/features/catalog/components/BookCover';
import type { BookImage, PublicBook } from '@/features/catalog/types';
import { WishlistButton } from '@/features/wishlist/WishlistButton';
import { i18n } from '@/i18n';
import { cx } from '@/shared/lib/cx';
import { formatCount, formatPercent } from '@/shared/lib/format';
import { Icon } from '@/shared/ui/Icon/Icon';
import { toast } from '@/shared/ui/toast/toastStore';

import styles from './BookGallery.module.css';
import { GalleryViewer } from './GalleryViewer';

/** At most this much magnification on hover, and never past the original's real pixels. */
const ZOOM = 2.5;
/** Below this the original has too little extra detail: no zoom rather than a blurry one. */
const MIN_ZOOM = 1.3;
const PAGE_SIZES = '(max-width: 768px) 92vw, 560px';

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

/** The cover first, then the rest in the order the admin set. */
function orderImages(images: readonly BookImage[]): BookImage[] {
  return [...images].sort(
    (a, b) => Number(b.isCover) - Number(a.isCover) || a.displayOrder - b.displayOrder,
  );
}

/** Scrolls a box (never the page) so `child` is fully inside it. */
function revealIn(box: HTMLElement, child: HTMLElement) {
  const outer = box.getBoundingClientRect();
  const inner = child.getBoundingClientRect();
  if (inner.left < outer.left) box.scrollLeft -= outer.left - inner.left + 8;
  else if (inner.right > outer.right) box.scrollLeft += inner.right - outer.right + 8;
}

/**
 * Spec 5.4 product gallery: one big picture at a time on a clean stage,
 * swipe or arrows to move, every thumbnail visible under it, magnify under
 * the mouse, and a full-screen viewer on click or tap.
 */
export function BookGallery({ book }: { book: PublicBook }) {
  const { t } = useTranslation('book', { keyPrefix: 'gallery' });
  const images = orderImages(book.images);
  const count = Math.max(images.length, 1);
  const [active, setActive] = useState(0);
  const [viewerAt, setViewerAt] = useState<number | null>(null);
  const trackRef = useRef<HTMLUListElement>(null);
  const thumbsRef = useRef<HTMLUListElement>(null);
  const lensRef = useRef<HTMLSpanElement>(null);
  /** While a programmatic scroll runs, the in-between slides don't flash in the thumbnails. */
  const targetRef = useRef<number | null>(null);
  const rtl = UI_DIRECTION === 'rtl';

  const go = (index: number, smooth = true) => {
    const next = Math.min(Math.max(index, 0), count - 1);
    const track = trackRef.current;
    const slide = track?.children[next] as HTMLElement | undefined;
    if (track && slide) {
      targetRef.current = next;
      const left =
        slide.getBoundingClientRect().left - track.getBoundingClientRect().left + track.scrollLeft;
      track.scrollTo({ left, behavior: smooth ? 'smooth' : 'auto' });
      // Arrow keys on a picture: focus follows to the new one.
      if (track.contains(document.activeElement)) {
        slide.querySelector('button')?.focus({ preventScroll: true });
      }
    }
    setActive(next);
  };

  // Swipes and the scroll-snap decide which picture is showing.
  const onScroll = () => {
    const track = trackRef.current;
    if (!track || track.clientWidth === 0) return;
    const index = Math.round(Math.abs(track.scrollLeft) / track.clientWidth);
    if (targetRef.current !== null) {
      if (index !== targetRef.current) return;
      targetRef.current = null;
    }
    if (index !== active) setActive(Math.min(index, count - 1));
  };

  // Keep the active thumbnail in view when the strip scrolls (phones).
  useEffect(() => {
    const strip = thumbsRef.current;
    const thumb = strip?.children[active] as HTMLElement | undefined;
    if (strip && thumb) revealIn(strip, thumb);
  }, [active]);

  const onKeyDown = (event: KeyboardEvent) => {
    // Arrow keys follow the reading direction: in Arabic ← is the next picture.
    if (event.key === 'ArrowLeft') {
      event.preventDefault();
      go(rtl ? active + 1 : active - 1);
    } else if (event.key === 'ArrowRight') {
      event.preventDefault();
      go(rtl ? active - 1 : active + 1);
    }
  };

  // ---- hover zoom: the sharp original fills the whole stage and follows the mouse ----

  const zoomSource = images[active]?.url ?? null;

  const onZoomMove = (event: PointerEvent<HTMLElement>) => {
    const lens = lensRef.current;
    const track = trackRef.current;
    if (event.pointerType !== 'mouse' || !lens || !track || !zoomSource) return;
    const shown = track.children[active]?.querySelector('img');
    if (!shown) return;

    const stage = track.getBoundingClientRect();
    const box = shown.getBoundingClientRect();
    if (box.width === 0) return;
    // The picture as actually drawn (object-fit: contain), so the zoom keeps its shape.
    const naturalWidth = shown.naturalWidth || box.width;
    const naturalHeight = shown.naturalHeight || box.height;
    const fit = Math.min(box.width / naturalWidth, box.height / naturalHeight);
    const picture = {
      width: naturalWidth * fit,
      height: naturalHeight * fit,
      left: box.left + (box.width - naturalWidth * fit) / 2,
      top: box.top + (box.height - naturalHeight * fit) / 2,
    };
    // The original's real width (from the API), so the zoom never stretches it.
    const originalWidth = images[active]?.width ?? naturalWidth;
    const zoom = Math.min(ZOOM, originalWidth / picture.width);
    if (zoom < MIN_ZOOM) {
      delete lens.dataset.on;
      return;
    }
    if (lens.dataset.src !== zoomSource) {
      // Loaded only on hover: the 2400 px original is never fetched for visitors who don't zoom.
      lens.style.backgroundImage = `url("${zoomSource}")`;
      lens.dataset.src = zoomSource;
    }
    const width = picture.width * zoom;
    const height = picture.height * zoom;
    const fx = Math.min(Math.max((event.clientX - picture.left) / picture.width, 0), 1);
    const fy = Math.min(Math.max((event.clientY - picture.top) / picture.height, 0), 1);
    const x = width > stage.width ? (stage.width - width) * fx : (stage.width - width) / 2;
    const y = height > stage.height ? (stage.height - height) * fy : (stage.height - height) / 2;
    lens.style.backgroundSize = `${String(width)}px ${String(height)}px`;
    lens.style.backgroundPosition = `${String(x)}px ${String(y)}px`;
    lens.dataset.on = 'true';
  };

  const onZoomLeave = () => {
    if (lensRef.current) delete lensRef.current.dataset.on;
  };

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

        <ul
          ref={trackRef}
          className={styles.track}
          aria-label={t('images')}
          onScroll={onScroll}
          onPointerMove={onZoomMove}
          onPointerLeave={onZoomLeave}
        >
          {images.length === 0 ? (
            <li className={styles.slide}>
              <div className={styles.frame}>
                <BookCover className={styles.cover} title={book.title} src={null} sizes="1px" />
              </div>
            </li>
          ) : (
            images.map((image, index) => (
              <li
                key={image.id}
                className={styles.slide}
                aria-current={index === active ? 'true' : undefined}
              >
                <button
                  type="button"
                  className={styles.frame}
                  tabIndex={index === active ? 0 : -1}
                  onKeyDown={onKeyDown}
                  aria-label={t('open', { n: formatCount(index + 1), total: formatCount(count) })}
                  onClick={() => {
                    setViewerAt(index);
                  }}
                >
                  {image.isCover ? (
                    <BookCover
                      className={styles.cover}
                      title={book.title}
                      src={image.url}
                      srcSet={image.srcSet || undefined}
                      sizes={PAGE_SIZES}
                      priority={index === 0}
                    />
                  ) : (
                    <img
                      className={styles.photo}
                      src={image.url}
                      srcSet={image.srcSet || undefined}
                      sizes={PAGE_SIZES}
                      width={image.width ?? undefined}
                      height={image.height ?? undefined}
                      alt={image.altText ?? ''}
                      loading={index === 0 ? 'eager' : 'lazy'}
                      decoding="async"
                    />
                  )}
                </button>
              </li>
            ))
          )}
        </ul>

        {/* The magnified original, over the whole stage; the mouse moves it. */}
        <span ref={lensRef} className={styles.lens} aria-hidden="true" />

        {count > 1 && (
          <>
            <button
              type="button"
              className={cx(styles.arrow, styles.prev)}
              aria-label={t('prev')}
              disabled={active === 0}
              onClick={() => {
                go(active - 1);
              }}
            >
              <Icon name="arrow" size={20} />
            </button>
            <button
              type="button"
              className={cx(styles.arrow, styles.next)}
              aria-label={t('next')}
              disabled={active === count - 1}
              onClick={() => {
                go(active + 1);
              }}
            >
              <Icon name="arrow" size={20} />
            </button>
            <p className={styles.counter} aria-live="polite">
              {t('counter', { n: formatCount(active + 1), total: formatCount(count) })}
            </p>
          </>
        )}
        {/* Only where the original has the detail to show: about 1.3× a 560 px stage. */}
        {(images[active]?.width ?? 0) >= 750 && (
          <p className={styles.hint} aria-hidden="true">
            <Icon name="search" size={14} /> {t('zoomHint')}
          </p>
        )}
      </div>

      {images.length > 1 && (
        <ul ref={thumbsRef} className={styles.thumbs} aria-label={t('images')}>
          {images.map((image, index) => (
            <li key={image.id}>
              <button
                type="button"
                className={cx(styles.thumb, index === active && styles.thumbActive)}
                aria-label={image.altText ?? t('image', { n: formatCount(index + 1) })}
                aria-pressed={index === active}
                onClick={() => {
                  go(index);
                }}
              >
                <img
                  src={image.variants[0]?.url ?? image.url}
                  alt=""
                  width={72}
                  height={72}
                  loading="lazy"
                  decoding="async"
                />
              </button>
            </li>
          ))}
        </ul>
      )}

      {viewerAt !== null && images.length > 0 && (
        <GalleryViewer
          title={book.title}
          images={images}
          start={viewerAt}
          onClose={(last) => {
            setViewerAt(null);
            go(last, false);
          }}
        />
      )}
    </div>
  );
}
