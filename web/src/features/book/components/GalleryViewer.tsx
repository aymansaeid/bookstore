import { type KeyboardEvent, type PointerEvent, useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';

import { UI_DIRECTION } from '@/app/locale';
import type { BookImage } from '@/features/catalog/types';
import { cx } from '@/shared/lib/cx';
import { formatCount } from '@/shared/lib/format';
import { Icon } from '@/shared/ui/Icon/Icon';

import styles from './GalleryViewer.module.css';

/** A swipe this long (px) changes the picture. */
const SWIPE = 50;
/** Zoom is offered only when the original is clearly bigger than the picture on screen. */
const MIN_GAIN = 1.25;

interface GalleryViewerProps {
  title: string;
  images: readonly BookImage[];
  start: number;
  /** Gets the picture last shown, so the page gallery can follow. */
  onClose: (last: number) => void;
}

/**
 * Full-screen viewer. Each picture fits the screen but is never stretched past
 * its real resolution, so it stays sharp. When the original is bigger than what
 * fits, a click shows it at full size and the mouse moves around it.
 */
export function GalleryViewer({ title, images, start, onClose }: GalleryViewerProps) {
  const { t } = useTranslation('book', { keyPrefix: 'gallery' });
  const dialogRef = useRef<HTMLDialogElement>(null);
  const thumbsRef = useRef<HTMLUListElement>(null);
  const canvasRef = useRef<HTMLDivElement>(null);
  const imageRef = useRef<HTMLImageElement>(null);
  const swipeRef = useRef<number | null>(null);
  const [index, setIndex] = useState(start);
  const [zoomed, setZoomed] = useState(false);
  const [canZoom, setCanZoom] = useState(false);
  const rtl = UI_DIRECTION === 'rtl';
  const image = images[index] ?? images[0];
  const count = images.length;

  useEffect(() => {
    const dialog = dialogRef.current;
    if (dialog && !dialog.open) dialog.showModal();
  }, []);

  useEffect(() => {
    const thumb = thumbsRef.current?.children[index] as HTMLElement | undefined;
    thumb?.scrollIntoView({ block: 'nearest', inline: 'center' });
  }, [index]);

  const go = (next: number) => {
    const target = Math.min(Math.max(next, 0), count - 1);
    if (target === index) return;
    setZoomed(false);
    setCanZoom(false);
    setIndex(target);
  };

  /** After load: is there more detail in the file than fits on screen? */
  const measure = () => {
    const img = imageRef.current;
    if (!img || img.clientWidth === 0) return;
    setCanZoom(img.naturalWidth / img.clientWidth >= MIN_GAIN);
  };

  /** Full-size picture: the point under the mouse comes into view. */
  const pan = (clientX: number, clientY: number) => {
    const canvas = canvasRef.current;
    const img = imageRef.current;
    if (!canvas || !img) return;
    const box = canvas.getBoundingClientRect();
    const fx = Math.min(Math.max((clientX - box.left) / box.width, 0), 1);
    const fy = Math.min(Math.max((clientY - box.top) / box.height, 0), 1);
    const x = Math.min(0, (box.width - img.naturalWidth) * fx);
    const y = Math.min(0, (box.height - img.naturalHeight) * fy);
    img.style.transform = `translate(${String(x)}px, ${String(y)}px)`;
  };

  const toggleZoom = (event: PointerEvent<HTMLImageElement>) => {
    if (event.pointerType !== 'mouse' || !canZoom) return;
    const img = imageRef.current;
    if (zoomed) {
      if (img) img.style.transform = '';
      setZoomed(false);
    } else {
      setZoomed(true);
      // Placed under the mouse once the full-size layout applies.
      const { clientX, clientY } = event;
      requestAnimationFrame(() => {
        pan(clientX, clientY);
      });
    }
  };

  const onKeyDown = (event: KeyboardEvent) => {
    if (event.key === 'ArrowLeft') go(rtl ? index + 1 : index - 1);
    else if (event.key === 'ArrowRight') go(rtl ? index - 1 : index + 1);
  };

  const onPointerDown = (event: PointerEvent) => {
    if (event.pointerType !== 'mouse') swipeRef.current = event.clientX;
  };
  const onPointerUp = (event: PointerEvent) => {
    const from = swipeRef.current;
    swipeRef.current = null;
    if (from === null) return;
    const dx = event.clientX - from;
    if (Math.abs(dx) < SWIPE) return;
    // Arabic: a swipe to the right brings the next picture (it comes from the left).
    const forward = rtl ? dx > 0 : dx < 0;
    go(forward ? index + 1 : index - 1);
  };

  if (!image) return null;

  return (
    <dialog
      ref={dialogRef}
      className={styles.viewer}
      aria-label={t('viewer', { title })}
      onKeyDown={onKeyDown}
      onClose={() => {
        onClose(index);
      }}
    >
      <div className={styles.bar}>
        <p className={styles.count}>
          {t('counter', { n: formatCount(index + 1), total: formatCount(count) })}
        </p>
        <p className={styles.title}>{title}</p>
        <button
          type="button"
          className={styles.close}
          aria-label={t('close')}
          onClick={() => dialogRef.current?.close()}
        >
          <Icon name="x" size={24} />
        </button>
      </div>

      <div
        className={styles.stage}
        onPointerDown={onPointerDown}
        onPointerUp={onPointerUp}
        onPointerCancel={() => {
          swipeRef.current = null;
        }}
      >
        <div ref={canvasRef} className={cx(styles.canvas, zoomed && styles.zoomed)}>
          {/* The original file, no srcset: the browser shows it at its real size or smaller, never stretched. */}
          <img
            ref={imageRef}
            key={image.id}
            className={cx(styles.image, canZoom && styles.zoomable)}
            src={image.url}
            width={image.width ?? undefined}
            height={image.height ?? undefined}
            alt={image.altText ?? t('image', { n: formatCount(index + 1) })}
            decoding="async"
            draggable={false}
            onLoad={measure}
            onPointerUp={toggleZoom}
            onPointerMove={(event) => {
              if (zoomed && event.pointerType === 'mouse') pan(event.clientX, event.clientY);
            }}
          />
        </div>
        {count > 1 && (
          <>
            <button
              type="button"
              className={cx(styles.arrow, styles.prev)}
              aria-label={t('prev')}
              disabled={index === 0}
              onClick={() => {
                go(index - 1);
              }}
            >
              <Icon name="arrow" size={24} />
            </button>
            <button
              type="button"
              className={cx(styles.arrow, styles.next)}
              aria-label={t('next')}
              disabled={index === count - 1}
              onClick={() => {
                go(index + 1);
              }}
            >
              <Icon name="arrow" size={24} />
            </button>
          </>
        )}
        {canZoom && (
          <p className={styles.hint} aria-hidden="true">
            {zoomed ? t('zoomOut') : t('zoomIn')}
          </p>
        )}
      </div>

      {count > 1 && (
        <ul ref={thumbsRef} className={styles.thumbs} aria-label={t('images')}>
          {images.map((item, i) => (
            <li key={item.id}>
              <button
                type="button"
                className={cx(styles.thumb, i === index && styles.active)}
                aria-label={item.altText ?? t('image', { n: formatCount(i + 1) })}
                aria-pressed={i === index}
                onClick={() => {
                  go(i);
                }}
              >
                <img src={item.variants[0]?.url ?? item.url} alt="" loading="lazy" />
              </button>
            </li>
          ))}
        </ul>
      )}
    </dialog>
  );
}
