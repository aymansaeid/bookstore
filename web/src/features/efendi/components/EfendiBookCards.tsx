import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';

import { paths } from '@/app/paths';
import { addToCartWithFeedback } from '@/features/catalog/addToCart';
import { BookCover } from '@/features/catalog/components/BookCover';
import type { BookSummary } from '@/features/catalog/types';
import { formatAmount, formatCount, formatMoney } from '@/shared/lib/format';
import { Icon } from '@/shared/ui/Icon/Icon';

import styles from './EfendiBookCards.module.css';

/**
 * The books under one of Efendi's replies: straight from the database, with
 * the live price and stock (spec). The only prices shown are these, never
 * any written in the reply's text. Scrolls sideways inside itself on phones.
 */
export function EfendiBookCards({ books }: { books: readonly BookSummary[] }) {
  const { t } = useTranslation('efendi', { keyPrefix: 'cards' });
  if (books.length === 0) return null;

  return (
    <ul className={styles.row} aria-label={t('label')}>
      {books.map((book) => (
        <li key={book.id} className={styles.card}>
          <BookCover
            title={book.title}
            src={book.coverImageUrl}
            srcSet={book.coverImageSrcSet}
            sizes="120px"
            className={styles.cover}
          />
          <h3 className={styles.title}>
            {/* Stretched link: the card opens the book; the button sits above it. */}
            <Link to={paths.book(book.slug)} className={styles.link}>
              {book.title}
            </Link>
          </h3>
          <p className={styles.author}>{book.author}</p>
          {book.averageRating !== null && book.reviewCount > 0 && (
            <p className={styles.rating}>
              <b aria-hidden="true">★</b>
              <span className="sr-only">{t('rating')}</span>
              {formatAmount(book.averageRating)}
              <span>({formatCount(book.reviewCount)})</span>
            </p>
          )}
          <p className={styles.price}>
            {formatMoney(book.price, book.currency)}
            {book.oldPrice !== null && (
              <s className={styles.old}>
                <span className="sr-only">{t('insteadOf')}</span>
                {formatMoney(book.oldPrice, book.currency)}
              </s>
            )}
          </p>
          {book.inStock ? (
            <button
              type="button"
              className={styles.action}
              aria-label={t('addNamed', { title: book.title })}
              onClick={() => {
                addToCartWithFeedback(book);
              }}
            >
              <Icon name="cart" size={16} />
              {t('add')}
            </button>
          ) : (
            <>
              <p className={styles.soldOut}>{t('soldOut')}</p>
              <Link
                to={paths.book(book.slug)}
                className={styles.action}
                aria-label={t('notifyNamed', { title: book.title })}
              >
                <Icon name="bell" size={16} />
                {t('notify')}
              </Link>
            </>
          )}
        </li>
      ))}
    </ul>
  );
}
