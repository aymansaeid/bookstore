import { describe, expect, it } from 'vitest';

import { isbnFromFileName, isExtraPhoto } from './import';

describe('cover file names', () => {
  it.each([
    ['9789953520848.jpg', '9789953520848', false],
    ['978-9953-52084-8.JPG', '9789953520848', false],
    ['9789953520848-2.jpg', '9789953520848', true],
    ['9789953520848 (2).jpeg', '9789953520848', true],
    ['9789953520848_back.png', '9789953520848', true],
    ['٩٧٨٩٩٥٣٥٢٠٨٤٨.jpg', '9789953520848', false],
    ['019852663X.webp', '019852663X', false],
  ])('%s → %s', (name, isbn, extra) => {
    expect(isbnFromFileName(name)).toBe(isbn);
    expect(isExtraPhoto(name)).toBe(extra);
  });

  it.each(['IMG_2041.jpg', 'cover.jpg', '12345.jpg'])('%s has no ISBN', (name) => {
    expect(isbnFromFileName(name)).toBeNull();
  });
});
