import type { TFunction } from 'i18next';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';

import { paths } from '@/app/paths';
import { BookAbout, BookSpecs } from '@/features/book/components/BookDetails';
import { BookGallery } from '@/features/book/components/BookGallery';
import { BookPurchase, MobileBuyBar } from '@/features/book/components/BookPurchase';
import { BookReviews } from '@/features/book/components/BookReviews';
import { useBook } from '@/features/book/queries';
import { BookList } from '@/features/catalog/components/BookList';
import type { PublicBook } from '@/features/catalog/types';
import NotFoundPage from '@/pages/not-found/NotFoundPage';
import { isApiError } from '@/shared/api/ApiError';
import { errorMessage } from '@/shared/api/errorMessages';
import { cx } from '@/shared/lib/cx';
import { formatAmount, formatCount, LIST_SEPARATOR } from '@/shared/lib/format';
import { Breadcrumbs, type Crumb } from '@/shared/ui/Breadcrumbs/Breadcrumbs';
import { Button } from '@/shared/ui/Button/Button';
import { DocumentTitle } from '@/shared/ui/DocumentTitle';
import { OriginalTitle } from '@/shared/ui/OriginalTitle/OriginalTitle';
import { SectionHeader } from '@/shared/ui/SectionHeader/SectionHeader';

import styles from './BookPage.module.css';

/** Show «● N نسخة بيعت هذا الأسبوع» only above this (API §7b). */
const SOLD_THRESHOLD = 5;

function crumbs(book: PublicBook, home: string): Crumb[] {
  const items: Crumb[] = [{ label: home, to: paths.home }];
  if (book.category?.parent) {
    items.push({ label: book.category.parent.name, to: paths.category(book.category.parent.slug) });
  }
  if (book.category) {
    items.push({ label: book.category.name, to: paths.category(book.category.slug) });
  }
  items.push({ label: book.title });
  return items;
}

function BookHeading({ book, t }: { book: PublicBook; t: TFunction<'book', 'page'> }) {
  const sold = book.soldLast7Days ?? 0;
  return (
    <header className={styles.heading}>
      <p className={styles.kicker}>
        {[book.category?.name, book.publisher].filter(Boolean).join(' · ')}
      </p>
      <h1 className={styles.title}>
        {book.title}
        <OriginalTitle title={book.title} original={book.originalTitle} />
      </h1>
      {book.subtitle && <p className={styles.subtitle}>{book.subtitle}</p>}
      {/* The author first and largest; the muhaqqiqs under it, quieter. */}
      <p className={styles.author}>
        <span className={styles.authorLabel}>{t('by')}</span>{' '}
        <Link
          to={`${paths.search}?q=${encodeURIComponent(book.author)}`}
          className={styles.authorLink}
          title={t('moreByAuthor', { author: book.author })}
        >
          {book.author}
        </Link>
      </p>
      {book.muhaqqiqs.length > 0 && (
        <p className={styles.editors}>
          {t('editedBy')}{' '}
          {book.muhaqqiqs.map((muhaqqiq, index) => (
            <span key={muhaqqiq.id}>
              {index > 0 && LIST_SEPARATOR}
              <Link to={paths.muhaqqiq(muhaqqiq.slug)} className={styles.personLink}>
                {muhaqqiq.name}
              </Link>
            </span>
          ))}
        </p>
      )}
      <p className={styles.signals}>
        {book.averageRating !== null && book.reviewCount > 0 && (
          <a href="#reviews" className={styles.rating}>
            <b aria-hidden="true">★</b> {formatAmount(book.averageRating)}
            <span>
              {t('reviews', { count: book.reviewCount, n: formatCount(book.reviewCount) })}
            </span>
          </a>
        )}
        {sold >= SOLD_THRESHOLD && (
          <span className={styles.sold}>{t('sold', { count: sold, n: formatCount(sold) })}</span>
        )}
      </p>
    </header>
  );
}

export default function BookPage() {
  const { t } = useTranslation('book', { keyPrefix: 'page' });
  const { t: tc } = useTranslation();
  const { slug = '' } = useParams();
  const query = useBook(slug);

  if (query.isPending) {
    return (
      <div className={cx('wrap', styles.loading)} role="status">
        {t('loading')}
      </div>
    );
  }

  if (query.isError) {
    if (isApiError(query.error) && query.error.status === 404) return <NotFoundPage />;
    return (
      <div className={cx('wrap', styles.loading)} role="alert">
        <p>{errorMessage(query.error)}</p>
        <Button
          variant="ghost"
          size="sm"
          onClick={() => {
            void query.refetch();
          }}
        >
          {tc('ui.retry')}
        </Button>
      </div>
    );
  }

  const book = query.data;

  return (
    <div className={styles.page}>
      {/* Same as the server's title (PageMetaFactory.Book): Google reads this one. */}
      <DocumentTitle title={`${book.title} – ${book.author}`} />
      <div className="wrap">
        <Breadcrumbs items={crumbs(book, tc('ui.home'))} />

        {/* key: switching edition resets gallery index and quantity */}
        <div className={styles.top} key={book.id}>
          <BookGallery book={book} />
          <div className={styles.info}>
            <BookHeading book={book} t={t} />
            <BookPurchase book={book} />
          </div>
        </div>

        <div className={styles.block}>
          <BookSpecs book={book} />
        </div>
        <div className={styles.block}>
          <BookAbout book={book} />
        </div>
        <div className={styles.block}>
          <BookReviews bookId={book.id} />
        </div>

        {book.related && book.related.length > 0 && (
          <section className={styles.block} aria-labelledby="related-title">
            <SectionHeader
              id="related-title"
              kicker={t('relatedKicker')}
              title={t('relatedTitle')}
            />
            <BookList
              books={book.related}
              isLoading={false}
              isError={false}
              onRetry={() => undefined}
            />
          </section>
        )}
      </div>

      <MobileBuyBar book={book} />
    </div>
  );
}
