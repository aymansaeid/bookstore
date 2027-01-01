import {
  type KeyboardEvent,
  type TouchEvent,
  useCallback,
  useId,
  useRef,
  useState,
  useSyncExternalStore,
} from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';

import { UI_DIRECTION } from '@/app/locale';
import { paths } from '@/app/paths';
import { BookCover } from '@/features/catalog/components/BookCover';
import { useCatalogSearch } from '@/features/catalog/queries';
import { writeFilters } from '@/features/catalog/searchParams';
import type { CatalogSearchParams } from '@/features/catalog/types';
import type { ReadingPathSummary } from '@/features/paths/api';
import { useReadingPaths } from '@/features/paths/queries';
import { useShippingSummary } from '@/features/store/queries';
import { cx } from '@/shared/lib/cx';
import {
  booksPhrase,
  formatCount,
  formatMoney,
  formatPercent,
  volumesLabel,
} from '@/shared/lib/format';
import { useMediaQuery } from '@/shared/lib/useMediaQuery';
import { ButtonLink } from '@/shared/ui/Button/Button';
import type { ButtonVariant } from '@/shared/ui/Button/buttonClass';
import { ForwardArrow } from '@/shared/ui/ForwardArrow/ForwardArrow';
import { Icon } from '@/shared/ui/Icon/Icon';
import type { IconName } from '@/shared/ui/Icon/icons';

import styles from './OffersCarousel.module.css';

/** How long each slide stays before the next one (the tab's progress bar). */
const SLIDE_MS = 6500;
const SWIPE_PX = 40;
const SHELF_SIZE = 4;
const COVER_SIZES = '(min-width: 900px) 132px, 28vw';

type Tone = 'red' | 'emerald' | 'ink' | 'paper' | 'gold' | 'green';

interface ShelfBook {
  key: string;
  title: string;
  /** Book page; path covers link to the path instead. */
  to: string;
  coverUrl: string | null;
  coverSrcSet?: string | null | undefined;
  price?: number;
  oldPrice?: number | null;
  savingsPercent?: number | null;
  currency?: string;
}

interface Slide {
  id: string;
  tone: Tone;
  icon: IconName;
  tab: string;
  kicker: string;
  title: string;
  text: string;
  cta: string;
  to: string;
  /** Big round figure on the shelf: «حتى ٪٢٥», «خصم ٪١٥». */
  stamp?: string;
  books: ShelfBook[];
  /** Free-shipping slide: no books, a truck on the road to the threshold. */
  threshold?: number;
  /** The threshold's currency, from the same response. */
  thresholdCurrency?: string;
}

const BUTTON: Record<Tone, ButtonVariant> = {
  red: 'ink',
  emerald: 'gold',
  ink: 'red',
  paper: 'ink',
  gold: 'red',
  green: 'glass',
};

const searchHref = (filters: CatalogSearchParams) =>
  `${paths.search}?${writeFilters(filters).toString()}`;

/** The most-chosen path with a bundle discount, else any path with one. */
function pickPath(list: ReadingPathSummary[] | undefined): ReadingPathSummary | undefined {
  const discounted = (list ?? []).filter(
    (path) => path.pricing.discountPercentage > 0 && path.covers.length > 0,
  );
  return discounted.find((path) => path.isMostChosen) ?? discounted[0];
}

/** document.hidden as state, so a background tab doesn't rotate unseen slides. */
function usePageVisible(): boolean {
  return useSyncExternalStore(
    (onChange) => {
      document.addEventListener('visibilitychange', onChange);
      return () => {
        document.removeEventListener('visibilitychange', onChange);
      };
    },
    () => !document.hidden,
    () => true,
  );
}

const DEALS: CatalogSearchParams = {
  onSale: true,
  inStock: true,
  sort: 'Bestselling',
  pageSize: SHELF_SIZE,
};
/** Same rule as the «الموسوعات» menu link and the encyclopedia banner. */
const SETS: CatalogSearchParams = {
  minVolumes: 10,
  inStock: true,
  sort: 'Bestselling',
  pageSize: SHELF_SIZE,
};
const FRESH: CatalogSearchParams = {
  badge: 'New',
  inStock: true,
  sort: 'Newest',
  pageSize: SHELF_SIZE,
};
const DELUXE: CatalogSearchParams = {
  badge: 'Deluxe',
  inStock: true,
  sort: 'Bestselling',
  pageSize: SHELF_SIZE,
};

/**
 * Home offers slider (like a shop's rotating campaign banner, but drawn in
 * the site's own design). Every slide is built from live shop data and is
 * left out when that data is empty, so it never advertises a sale that
 * doesn't exist.
 */
export function OffersCarousel() {
  const { t } = useTranslation('home', { keyPrefix: 'offers' });
  const deals = useCatalogSearch(DEALS);
  const sets = useCatalogSearch(SETS);
  const fresh = useCatalogSearch(FRESH);
  const deluxe = useCatalogSearch(DELUXE);
  const readingPaths = useReadingPaths();
  const { freeShippingThreshold, currency: shippingCurrency } = useShippingSummary();

  const baseId = useId();
  const [index, setIndex] = useState(0);
  const [stopped, setStopped] = useState(false);
  const [hovered, setHovered] = useState(false);
  const [focused, setFocused] = useState(false);
  const reducedMotion = useMediaQuery('(prefers-reduced-motion: reduce)');
  const visible = usePageVisible();
  const tabRefs = useRef<(HTMLButtonElement | null)[]>([]);
  const touch = useRef<{ x: number; y: number } | null>(null);

  const slides: Slide[] = [];

  const dealBooks = deals.data?.results.items ?? [];
  if (dealBooks.length > 0) {
    const best = Math.max(...dealBooks.map((book) => book.savingsPercent ?? 0));
    const total = deals.data?.results.totalCount ?? dealBooks.length;
    slides.push({
      id: 'deals',
      tone: 'red',
      icon: 'tag',
      tab: t('deals.tab'),
      kicker: t('deals.kicker'),
      title: t('deals.title'),
      text: t('deals.text', { books: booksPhrase(total), n: formatCount(total) }),
      cta: t('deals.cta'),
      to: searchHref({ onSale: true, sort: 'Bestselling' }),
      stamp: best > 0 ? t('deals.stamp', { percent: formatPercent(best) }) : undefined,
      books: dealBooks.map((book) => ({
        key: `deal-${String(book.id)}`,
        title: book.title,
        to: paths.book(book.slug),
        coverUrl: book.coverImageUrl,
        coverSrcSet: book.coverImageSrcSet,
        price: book.price,
        oldPrice: book.oldPrice,
        savingsPercent: book.savingsPercent,
        currency: book.currency,
      })),
    });
  }

  const setBooks = sets.data?.results.items ?? [];
  const topSet = setBooks[0];
  if (topSet) {
    const saving = topSet.oldPrice != null ? topSet.oldPrice - topSet.price : 0;
    slides.push({
      id: 'sets',
      tone: 'emerald',
      icon: 'layers',
      tab: t('sets.tab'),
      kicker: t('sets.kicker'),
      title: topSet.title,
      text:
        topSet.volumes != null && topSet.volumes > 1
          ? t('sets.text', { volumes: volumesLabel(topSet.volumes) })
          : t('sets.textPlain'),
      cta: t('sets.cta'),
      to:
        setBooks.length > 1
          ? searchHref({ minVolumes: 10, sort: 'Bestselling' })
          : paths.book(topSet.slug),
      stamp:
        saving > 0 ? t('sets.stamp', { amount: formatMoney(saving, topSet.currency) }) : undefined,
      books: setBooks.map((book) => ({
        key: `set-${String(book.id)}`,
        title: book.title,
        to: paths.book(book.slug),
        coverUrl: book.coverImageUrl,
        coverSrcSet: book.coverImageSrcSet,
        price: book.price,
        oldPrice: book.oldPrice,
        currency: book.currency,
      })),
    });
  }

  const path = pickPath(readingPaths.data);
  if (path) {
    slides.push({
      id: 'path',
      tone: 'ink',
      icon: 'route',
      tab: t('path.tab'),
      kicker: path.isMostChosen ? t('path.mostChosen') : t('path.kicker'),
      title: path.title,
      text: t('path.text', {
        books: booksPhrase(path.stageCount),
        amount: formatMoney(path.pricing.savings, path.pricing.currency),
      }),
      cta: t('path.cta'),
      to: paths.readingPath(path.slug),
      stamp: t('path.stamp', { percent: formatPercent(path.pricing.discountPercentage) }),
      books: path.covers.slice(0, SHELF_SIZE).map((cover) => ({
        key: `path-${String(cover.stageNumber)}`,
        title: cover.title,
        to: paths.readingPath(path.slug),
        coverUrl: cover.coverThumbnailUrl,
      })),
    });
  }

  const freshBooks = fresh.data?.results.items ?? [];
  if (freshBooks.length > 0) {
    slides.push({
      id: 'fresh',
      tone: 'paper',
      icon: 'sparkle',
      tab: t('fresh.tab'),
      kicker: t('fresh.kicker'),
      title: t('fresh.title'),
      text: t('fresh.text'),
      cta: t('fresh.cta'),
      to: searchHref({ badge: 'New', sort: 'Newest' }),
      books: freshBooks.map((book) => ({
        key: `new-${String(book.id)}`,
        title: book.title,
        to: paths.book(book.slug),
        coverUrl: book.coverImageUrl,
        coverSrcSet: book.coverImageSrcSet,
        price: book.price,
        oldPrice: book.oldPrice,
        currency: book.currency,
      })),
    });
  }

  const deluxeBooks = deluxe.data?.results.items ?? [];
  if (deluxeBooks.length > 0) {
    slides.push({
      id: 'deluxe',
      tone: 'gold',
      icon: 'gift',
      tab: t('deluxe.tab'),
      kicker: t('deluxe.kicker'),
      title: t('deluxe.title'),
      text: t('deluxe.text'),
      cta: t('deluxe.cta'),
      to: searchHref({ badge: 'Deluxe', sort: 'Bestselling' }),
      books: deluxeBooks.map((book) => ({
        key: `deluxe-${String(book.id)}`,
        title: book.title,
        to: paths.book(book.slug),
        coverUrl: book.coverImageUrl,
        coverSrcSet: book.coverImageSrcSet,
        price: book.price,
        oldPrice: book.oldPrice,
        currency: book.currency,
      })),
    });
  }

  if (freeShippingThreshold !== undefined) {
    const amount = formatMoney(freeShippingThreshold, shippingCurrency);
    slides.push({
      id: 'shipping',
      tone: 'green',
      icon: 'truck',
      tab: t('shipping.tab'),
      kicker: t('shipping.kicker'),
      title: t('shipping.title', { amount }),
      text: t('shipping.text'),
      cta: t('shipping.cta'),
      to: searchHref({ sort: 'Bestselling' }),
      books: [],
      threshold: freeShippingThreshold,
      thresholdCurrency: shippingCurrency,
    });
  }

  const count = slides.length;
  const current = count === 0 ? 0 : Math.min(index, count - 1);
  const autoplay = !reducedMotion && count > 1;
  const running = autoplay && !stopped && !hovered && !focused && visible;

  const goTo = useCallback(
    (next: number) => {
      if (count === 0) return;
      setIndex(((next % count) + count) % count);
    },
    [count],
  );

  // Slides appear as their data arrives; wait for the main queries so the
  // order doesn't shuffle under the reader. Same height as the real thing.
  const loading =
    deals.isPending ||
    sets.isPending ||
    readingPaths.isPending ||
    fresh.isPending ||
    deluxe.isPending;
  if (loading) {
    return (
      <section className={styles.offers} aria-busy="true" aria-label={t('label')}>
        <div className="wrap">
          <div className={styles.skeleton} />
        </div>
      </section>
    );
  }
  if (count === 0) return null;

  const forward = UI_DIRECTION === 'rtl' ? 'ArrowLeft' : 'ArrowRight';
  const backward = UI_DIRECTION === 'rtl' ? 'ArrowRight' : 'ArrowLeft';

  const onTabKey = (event: KeyboardEvent<HTMLButtonElement>) => {
    let next: number | null = null;
    if (event.key === forward) next = (current + 1) % count;
    else if (event.key === backward) next = (current - 1 + count) % count;
    else if (event.key === 'Home') next = 0;
    else if (event.key === 'End') next = count - 1;
    if (next === null) return;
    event.preventDefault();
    goTo(next);
    tabRefs.current[next]?.focus();
  };

  const onTouchStart = (event: TouchEvent) => {
    const point = event.touches[0];
    touch.current = point ? { x: point.clientX, y: point.clientY } : null;
  };
  const onTouchEnd = (event: TouchEvent) => {
    const start = touch.current;
    const point = event.changedTouches[0];
    touch.current = null;
    if (!start || !point) return;
    const dx = point.clientX - start.x;
    const dy = point.clientY - start.y;
    if (Math.abs(dx) < SWIPE_PX || Math.abs(dx) < Math.abs(dy)) return;
    // The next slide comes from the reading direction: swipe toward it.
    const toNext = UI_DIRECTION === 'rtl' ? dx > 0 : dx < 0;
    goTo(toNext ? current + 1 : current - 1);
  };

  const slideId = (i: number) => `${baseId}-slide-${String(i)}`;
  const tabId = (i: number) => `${baseId}-tab-${String(i)}`;

  return (
    <section
      className={styles.offers}
      aria-roledescription={t('roledescription')}
      aria-label={t('label')}
      onMouseEnter={() => {
        setHovered(true);
      }}
      onMouseLeave={() => {
        setHovered(false);
      }}
      onFocus={() => {
        setFocused(true);
      }}
      onBlur={(event) => {
        if (!event.currentTarget.contains(event.relatedTarget)) setFocused(false);
      }}
    >
      <div className="wrap">
        <div className={styles.viewport} onTouchStart={onTouchStart} onTouchEnd={onTouchEnd}>
          {slides.map((slide, i) => (
            <SlidePanel
              key={slide.id}
              slide={slide}
              active={i === current}
              id={slideId(i)}
              labelledBy={tabId(i)}
              position={t('position', { n: formatCount(i + 1), total: formatCount(count) })}
            />
          ))}
        </div>

        {count > 1 && (
          <div className={styles.controls}>
            <button
              type="button"
              className={styles.round}
              aria-label={t('previous')}
              onClick={() => {
                goTo(current - 1);
              }}
            >
              <Icon name={UI_DIRECTION === 'rtl' ? 'arrowr' : 'arrow'} />
            </button>

            <div className={styles.tabs} role="tablist" aria-label={t('choose')}>
              {slides.map((slide, i) => {
                const selected = i === current;
                return (
                  <button
                    key={slide.id}
                    ref={(node) => {
                      tabRefs.current[i] = node;
                    }}
                    type="button"
                    role="tab"
                    id={tabId(i)}
                    aria-selected={selected}
                    aria-controls={slideId(i)}
                    tabIndex={selected ? 0 : -1}
                    className={cx(styles.tab, styles[`tab_${slide.tone}`])}
                    onClick={() => {
                      goTo(i);
                    }}
                    onKeyDown={onTabKey}
                  >
                    <span className={styles.tabIcon}>
                      <Icon name={slide.icon} size={18} />
                    </span>
                    <span className={styles.tabLabel}>{slide.tab}</span>
                    {selected && autoplay && (
                      // Restarts on every slide (key); its end moves the slider on,
                      // and pausing it pauses the slider. No timers to leak.
                      <span
                        key={`bar-${String(current)}`}
                        className={styles.bar}
                        style={{
                          animationDuration: `${String(SLIDE_MS)}ms`,
                          animationPlayState: running ? 'running' : 'paused',
                        }}
                        onAnimationEnd={() => {
                          goTo(current + 1);
                        }}
                        aria-hidden="true"
                      />
                    )}
                  </button>
                );
              })}
            </div>

            <button
              type="button"
              className={styles.round}
              aria-label={t('next')}
              onClick={() => {
                goTo(current + 1);
              }}
            >
              <Icon name={UI_DIRECTION === 'rtl' ? 'arrow' : 'arrowr'} />
            </button>

            {autoplay && (
              <button
                type="button"
                className={cx(styles.round, styles.pause)}
                aria-label={stopped ? t('play') : t('pause')}
                aria-pressed={!stopped}
                onClick={() => {
                  setStopped((value) => !value);
                }}
              >
                <Icon name={stopped ? 'play' : 'pause'} size={18} />
              </button>
            )}
          </div>
        )}
      </div>
    </section>
  );
}

interface SlidePanelProps {
  slide: Slide;
  active: boolean;
  id: string;
  labelledBy: string;
  position: string;
}

function SlidePanel({ slide, active, id, labelledBy, position }: SlidePanelProps) {
  const { t } = useTranslation('home', { keyPrefix: 'offers' });
  return (
    <div
      id={id}
      role="tabpanel"
      aria-roledescription={t('slide')}
      aria-labelledby={labelledBy}
      aria-describedby={`${id}-pos`}
      aria-hidden={!active}
      inert={!active}
      className={cx(styles.slide, styles[slide.tone], active && styles.active)}
    >
      <span id={`${id}-pos`} className="sr-only">
        {position}
      </span>
      <div className={styles.copy}>
        <span className={styles.kicker}>
          <Icon name={slide.icon} size={16} />
          {slide.kicker}
        </span>
        <h2 className={styles.title}>{slide.title}</h2>
        <p className={styles.text}>{slide.text}</p>
        <ButtonLink to={slide.to} variant={BUTTON[slide.tone]} className={styles.cta}>
          {slide.cta} <ForwardArrow />
        </ButtonLink>
      </div>

      <div className={styles.visual}>
        {slide.stamp && (
          <span className={styles.stamp} aria-hidden="true">
            {slide.stamp}
          </span>
        )}
        {slide.threshold !== undefined ? (
          <ShippingRoad
            amount={formatMoney(slide.threshold, slide.thresholdCurrency ?? 'USD')}
            label={t('shipping.road')}
          />
        ) : (
          <ul className={styles.shelf}>
            {slide.books.map((book) => (
              <li key={book.key} className={styles.item}>
                <Link to={book.to} className={styles.bookLink}>
                  <span className={styles.coverWrap}>
                    <BookCover
                      title={book.title}
                      src={book.coverUrl}
                      srcSet={book.coverSrcSet}
                      sizes={COVER_SIZES}
                    />
                    {book.savingsPercent != null && book.savingsPercent > 0 && (
                      <span className={styles.save}>−{formatPercent(book.savingsPercent)}</span>
                    )}
                  </span>
                  <span className="sr-only">{book.title}</span>
                  {book.price !== undefined && (
                    <span className={styles.price}>
                      <strong>{formatMoney(book.price, book.currency ?? 'USD')}</strong>
                      {book.oldPrice != null && book.oldPrice > book.price && (
                        <s>{formatMoney(book.oldPrice, book.currency ?? 'USD')}</s>
                      )}
                    </span>
                  )}
                </Link>
              </li>
            ))}
          </ul>
        )}
      </div>
    </div>
  );
}

/** A truck driving toward the free-shipping line. Decorative; the title says it. */
function ShippingRoad({ amount, label }: { amount: string; label: string }) {
  return (
    <div className={styles.road} aria-hidden="true">
      <span className={styles.goal}>
        <small>{label}</small>
        {amount}
      </span>
      <span className={styles.lane}>
        <span className={styles.truck}>
          <Icon name="truck" size={30} />
        </span>
      </span>
      <span className={styles.flag}>
        <Icon name="gift" size={22} />
      </span>
    </div>
  );
}