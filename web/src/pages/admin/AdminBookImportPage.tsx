import { useQueryClient } from '@tanstack/react-query';
import { useEffect, useId, useMemo, useRef, useState, type ChangeEvent } from 'react';

import { paths } from '@/app/paths';
import styles from '@/features/admin/components/admin.module.css';
import { AdminPageHeader } from '@/features/admin/components/AdminPageHeader';
import {
  applyImport,
  downloadImportTemplate,
  IMPORT_CHUNK,
  importErrorMessage,
  isbnFromFileName,
  isExtraPhoto,
  prepareCover,
  previewImport,
  UnreadablePhotoError,
  uploadCover,
  uploadName,
  type ImportPreview,
  type ImportPreviewRow,
  type ImportRowResult,
  type ImportStatus,
} from '@/features/admin/books/import';
import { adminBookKeys } from '@/features/admin/books/queries';
import { saveFile } from '@/features/admin/system/api';
import type { Tone } from '@/shared/api/enums';
import { cx } from '@/shared/lib/cx';
import { formatCount } from '@/shared/lib/format';
import { Button } from '@/shared/ui/Button/Button';
import { StatusBadge } from '@/shared/ui/StatusBadge/StatusBadge';
import { toast } from '@/shared/ui/toast/toastStore';

import local from './AdminBookImportPage.module.css';

const STATUS: Record<ImportStatus, { label: string; tone: Tone }> = {
  New: { label: 'جديد', tone: 'green' },
  Update: { label: 'تحديث', tone: 'blue' },
  Unchanged: { label: 'بلا تغيير', tone: 'gray' },
  Error: { label: 'خطأ', tone: 'red' },
};

type RowFilter = 'attention' | 'all' | ImportStatus;
const PAGE = 100;

/** Keeps the tab from closing while books or photos are still being sent. */
function useLeaveWarning(active: boolean) {
  useEffect(() => {
    if (!active) return undefined;
    const warn = (event: BeforeUnloadEvent) => {
      event.preventDefault();
    };
    window.addEventListener('beforeunload', warn);
    return () => {
      window.removeEventListener('beforeunload', warn);
    };
  }, [active]);
}

export default function AdminBookImportPage() {
  const queryClient = useQueryClient();
  const refreshBooks = () => void queryClient.invalidateQueries({ queryKey: adminBookKeys.all });

  return (
    <>
      <AdminPageHeader
        title="استيراد الكتب"
        meta={<span>من ملف Excel، مع صور الأغلفة</span>}
        back={{ to: paths.admin.books, label: 'الكتب والطبعات' }}
      />
      <div className={local.steps}>
        <TemplateStep />
        <SheetStep onImported={refreshBooks} />
        <CoversStep onUploaded={refreshBooks} />
      </div>
    </>
  );
}

function StepTitle({ number, children }: { number: string; children: string }) {
  return (
    <h2 className={local.stepTitle}>
      <span className={local.stepNumber} aria-hidden="true">
        {number}
      </span>
      {children}
    </h2>
  );
}

function TemplateStep() {
  const [busy, setBusy] = useState(false);

  const download = async () => {
    setBusy(true);
    try {
      saveFile(await downloadImportTemplate(), 'kitap-efendi-books.xlsx');
    } catch (error) {
      toast.error(importErrorMessage(error));
    } finally {
      setBusy(false);
    }
  };

  return (
    <section className={styles.card}>
      <StepTitle number="١">نزّل القالب واملأه</StepTitle>
      <p className={styles.muted}>
        كل كتاب في سطر. الأعمدة الحمراء مطلوبة للكتاب الجديد، وقائمة الأقسام في القالب مأخوذة من
        أقسام الموقع الحالية. الشرح الكامل في ورقة «التعليمات» داخل الملف.
      </p>
      <div className={styles.buttons}>
        <Button variant="ink" size="sm" onClick={() => void download()} disabled={busy}>
          {busy ? 'جارٍ التحضير…' : 'تنزيل قالب Excel'}
        </Button>
      </div>
    </section>
  );
}

function FilePicker({
  label,
  accept,
  multiple,
  disabled,
  onFiles,
}: {
  label: string;
  accept: string;
  multiple?: boolean;
  disabled?: boolean;
  onFiles: (files: File[]) => void;
}) {
  const id = useId();
  const input = useRef<HTMLInputElement>(null);

  const change = (event: ChangeEvent<HTMLInputElement>) => {
    const files = Array.from(event.target.files ?? []);
    // Clear it, so choosing the same (fixed) file again still fires.
    event.target.value = '';
    if (files.length > 0) onFiles(files);
  };

  return (
    <>
      <input
        ref={input}
        id={id}
        type="file"
        accept={accept}
        multiple={multiple}
        disabled={disabled}
        className={local.fileInput}
        onChange={change}
      />
      <Button variant="ink" size="sm" disabled={disabled} onClick={() => input.current?.click()}>
        {label}
      </Button>
    </>
  );
}

function Progress({ done, total, label }: { done: number; total: number; label: string }) {
  const percent = total === 0 ? 0 : Math.round((done / total) * 100);
  return (
    <div className={local.progress}>
      <div
        className={local.progressTrack}
        role="progressbar"
        aria-valuemin={0}
        aria-valuemax={total}
        aria-valuenow={done}
        aria-label={label}
      >
        <span className={local.progressBar} style={{ inlineSize: `${String(percent)}%` }} />
      </div>
      <span className={local.progressText}>
        {label}: {formatCount(done)} من {formatCount(total)}
      </span>
    </div>
  );
}

function SheetStep({ onImported }: { onImported: () => void }) {
  const [fileName, setFileName] = useState<string | null>(null);
  const [reading, setReading] = useState(false);
  const [preview, setPreview] = useState<ImportPreview | null>(null);
  const [filter, setFilter] = useState<RowFilter>('attention');
  const [shown, setShown] = useState(PAGE);
  const [progress, setProgress] = useState<{ done: number; total: number } | null>(null);
  const [results, setResults] = useState<ImportRowResult[] | null>(null);
  const importing = progress !== null && results === null;
  useLeaveWarning(importing);

  const read = async ([file]: File[]) => {
    if (!file) return;
    setFileName(file.name);
    setReading(true);
    setPreview(null);
    setResults(null);
    setProgress(null);
    try {
      const data = await previewImport(file);
      setPreview(data);
      setFilter(
        data.errors > 0 || data.rows.some((row) => row.warnings.length > 0) ? 'attention' : 'all',
      );
      setShown(PAGE);
    } catch (error) {
      toast.error(importErrorMessage(error));
    } finally {
      setReading(false);
    }
  };

  const toImport = useMemo(
    () => preview?.rows.filter((row) => row.status === 'New' || row.status === 'Update') ?? [],
    [preview],
  );

  const run = async () => {
    const collected: ImportRowResult[] = [];
    setProgress({ done: 0, total: toImport.length });
    for (let start = 0; start < toImport.length; start += IMPORT_CHUNK) {
      const chunk = toImport.slice(start, start + IMPORT_CHUNK);
      try {
        collected.push(...(await applyImport(chunk.map((row) => row.row))));
      } catch (error) {
        // The whole batch was refused (signed out, server down): say which rows.
        const message = importErrorMessage(error);
        collected.push(
          ...chunk.map((row) => ({
            rowNumber: row.rowNumber,
            outcome: 'Failed' as const,
            bookId: row.bookId,
            title: row.title,
            error: message,
          })),
        );
      }
      setProgress({
        done: Math.min(start + IMPORT_CHUNK, toImport.length),
        total: toImport.length,
      });
    }
    setResults(collected);
    onImported();
    const failed = collected.filter((result) => result.outcome === 'Failed').length;
    if (failed === 0) toast.success(`تم استيراد ${formatCount(collected.length)} كتاب.`);
    else toast.error(`لم يُحفظ ${formatCount(failed)} كتاب. التفاصيل تحت.`);
  };

  const rows = useMemo(() => {
    if (!preview) return [];
    if (filter === 'all') return preview.rows;
    if (filter === 'attention')
      return preview.rows.filter((row) => row.status === 'Error' || row.warnings.length > 0);
    return preview.rows.filter((row) => row.status === filter);
  }, [preview, filter]);

  const attention =
    preview?.rows.filter((row) => row.status === 'Error' || row.warnings.length > 0).length ?? 0;

  return (
    <section className={styles.card}>
      <StepTitle number="٢">ارفع الملف وراجع قبل الحفظ</StepTitle>
      <p className={styles.muted}>
        لن يُحفظ شيء قبل أن تضغط «استيراد». الكتاب الموجود يُعرف بالـ ISBN فيُحدَّث، والخانة الفارغة
        تُبقي قيمته الحالية، فيمكنك لاحقاً رفع ملف فيه الـ ISBN والسعر والكمية فقط.
      </p>
      <div className={local.pickRow}>
        <FilePicker
          label={preview ? 'رفع ملف آخر' : 'اختيار ملف Excel'}
          accept=".xlsx,application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
          disabled={reading || importing}
          onFiles={(files) => void read(files)}
        />
        {fileName && (
          <span className={local.fileName} dir="auto">
            {reading ? `جارٍ قراءة ${fileName}…` : fileName}
          </span>
        )}
      </div>

      {preview && (
        <>
          {preview.fileProblems.length > 0 && (
            <ul className={cx(local.notice, local.noticeRed)}>
              {preview.fileProblems.map((problem) => (
                <li key={problem}>{problem}</li>
              ))}
            </ul>
          )}

          <dl className={local.summary}>
            <SummaryItem label="في الملف" value={preview.total} />
            <SummaryItem label="جديد" value={preview.new} tone="green" />
            <SummaryItem label="تحديث" value={preview.update} tone="blue" />
            <SummaryItem label="بلا تغيير" value={preview.unchanged} />
            <SummaryItem label="أخطاء" value={preview.errors} tone="red" />
          </dl>

          {preview.newMuhaqqiqs.length > 0 && (
            <div className={cx(local.notice, local.noticeGold)}>
              <strong>محققون جدد سيُضافون ({formatCount(preview.newMuhaqqiqs.length)}):</strong>{' '}
              {preview.newMuhaqqiqs.join('، ')}
              <span className={local.noticeHint}>
                تأكّد أن كل اسم غير مكرر بكتابة مختلفة لمحقق موجود.
              </span>
            </div>
          )}

          {!results && (
            <div className={local.importBar}>
              {importing ? (
                <Progress done={progress.done} total={progress.total} label="الاستيراد" />
              ) : (
                <>
                  <Button
                    variant="red"
                    size="sm"
                    disabled={toImport.length === 0}
                    onClick={() => void run()}
                  >
                    {toImport.length === 0
                      ? 'لا شيء للاستيراد'
                      : `استيراد ${formatCount(toImport.length)} كتاب`}
                  </Button>
                  {preview.errors > 0 && toImport.length > 0 && (
                    <span className={styles.muted}>
                      الأسطر التي فيها أخطاء ({formatCount(preview.errors)}) لن تُستورد. صحّحها
                      وارفع الملف من جديد متى شئت.
                    </span>
                  )}
                </>
              )}
            </div>
          )}

          {results && <ImportResults results={results} />}

          <div className={styles.filters} role="group" aria-label="عرض الأسطر">
            {(
              [
                ['attention', `تحتاج انتباه (${formatCount(attention)})`],
                ['all', 'الكل'],
                ['New', 'جديد'],
                ['Update', 'تحديث'],
                ['Error', 'أخطاء'],
              ] as const
            ).map(([id, label]) => (
              <button
                key={id}
                type="button"
                className={cx(styles.filter, filter === id && styles.filterOn)}
                aria-pressed={filter === id}
                onClick={() => {
                  setFilter(id);
                  setShown(PAGE);
                }}
              >
                {label}
              </button>
            ))}
          </div>

          {rows.length === 0 ? (
            <p className={styles.empty}>لا أسطر هنا.</p>
          ) : (
            <table className={styles.table}>
              <thead>
                <tr>
                  <th>السطر</th>
                  <th>الكتاب</th>
                  <th>الحالة</th>
                  <th>التفاصيل</th>
                </tr>
              </thead>
              <tbody>
                {rows.slice(0, shown).map((row) => (
                  <PreviewRow key={row.rowNumber} row={row} />
                ))}
              </tbody>
            </table>
          )}
          {rows.length > shown && (
            <div className={styles.buttons}>
              <Button
                variant="ghost"
                size="sm"
                onClick={() => {
                  setShown((value) => value + PAGE);
                }}
              >
                عرض {formatCount(Math.min(PAGE, rows.length - shown))} سطر إضافي
              </Button>
            </div>
          )}
        </>
      )}
    </section>
  );
}

function SummaryItem({ label, value, tone }: { label: string; value: number; tone?: Tone }) {
  return (
    <div className={cx(local.summaryItem, tone && value > 0 && local[`tone_${tone}`])}>
      <dt>{label}</dt>
      <dd>{formatCount(value)}</dd>
    </div>
  );
}

function PreviewRow({ row }: { row: ImportPreviewRow }) {
  const status = STATUS[row.status];
  return (
    <tr>
      <td data-label="السطر" className={styles.num}>
        {formatCount(row.rowNumber)}
      </td>
      <td data-label="الكتاب">
        <span className={local.rowTitle}>{row.title || '—'}</span>
        {row.row.isbn && (
          <span className={cx(styles.sub, local.isbn)} dir="ltr">
            {row.row.isbn}
          </span>
        )}
      </td>
      <td data-label="الحالة">
        <StatusBadge label={status.label} tone={status.tone} />
      </td>
      <td data-label="التفاصيل" className={local.details}>
        {row.errors.length > 0 && (
          <ul className={local.errors}>
            {row.errors.map((error) => (
              <li key={error}>{error}</li>
            ))}
          </ul>
        )}
        {row.warnings.length > 0 && (
          <ul className={local.warnings}>
            {row.warnings.map((warning) => (
              <li key={warning}>{warning}</li>
            ))}
          </ul>
        )}
        {row.status === 'Update' && row.changes.length > 0 && (
          <span className={styles.muted}>يتغيّر: {row.changes.join('، ')}</span>
        )}
        {row.errors.length === 0 && row.warnings.length === 0 && row.changes.length === 0 && (
          <span className={styles.muted}>—</span>
        )}
      </td>
    </tr>
  );
}

function ImportResults({ results }: { results: ImportRowResult[] }) {
  const count = (outcome: ImportRowResult['outcome']) =>
    results.filter((r) => r.outcome === outcome).length;
  const failed = results.filter((result) => result.outcome === 'Failed');

  return (
    <div className={cx(local.notice, failed.length > 0 ? local.noticeGold : local.noticeGreen)}>
      <strong>
        انتهى الاستيراد: أُضيف {formatCount(count('Created'))}، وحُدِّث{' '}
        {formatCount(count('Updated'))}
        {failed.length > 0 && `، ولم يُحفظ ${formatCount(failed.length)}`}.
      </strong>
      {failed.length > 0 && (
        <ul className={local.errors}>
          {failed.map((result) => (
            <li key={result.rowNumber}>
              السطر {formatCount(result.rowNumber)} ({result.title || '—'}): {result.error}
            </li>
          ))}
        </ul>
      )}
      <span className={local.noticeHint}>الخطوة التالية: ارفع صور الأغلفة تحت.</span>
    </div>
  );
}

interface CoverItem {
  key: string;
  name: string;
  state: 'waiting' | 'sending' | 'done' | 'failed';
  message?: string;
}

/** Two photos at a time: quicker than one, and the server resizes each in turn anyway. */
const PARALLEL_UPLOADS = 2;

function CoversStep({ onUploaded }: { onUploaded: () => void }) {
  const [items, setItems] = useState<CoverItem[]>([]);
  const [running, setRunning] = useState(false);
  useLeaveWarning(running);

  const update = (key: string, change: Partial<CoverItem>) => {
    setItems((list) => list.map((item) => (item.key === key ? { ...item, ...change } : item)));
  };

  const upload = async (files: File[]) => {
    const batch = files.map((file, index) => ({
      file,
      item: {
        key: `${String(Date.now())}-${String(index)}`,
        name: file.name,
        state: 'waiting' as const,
      },
    }));
    setItems(batch.map((entry) => entry.item));
    setRunning(true);

    // One book's photos go one after another, cover first: two at once for the
    // same book would collide, and the cover should land before its extras.
    const groups = new Map<string, typeof batch>();
    for (const entry of batch) {
      const key = isbnFromFileName(entry.file.name) ?? entry.item.key;
      groups.set(key, [...(groups.get(key) ?? []), entry]);
    }
    const queue = [...groups.values()].map((group) =>
      [...group].sort(
        (a, b) => Number(isExtraPhoto(a.file.name)) - Number(isExtraPhoto(b.file.name)),
      ),
    );

    let next = 0;
    const send = async ({ file, item }: (typeof batch)[number]) => {
      if (!isbnFromFileName(file.name)) {
        update(item.key, {
          state: 'failed',
          message: 'اسم الصورة ليس رقم ISBN. سمِّها مثل 9789953520848.jpg.',
        });
        return;
      }

      update(item.key, { state: 'sending' });
      try {
        const prepared = await prepareCover(file);
        const result = await uploadCover(prepared, uploadName(file, prepared));
        update(item.key, {
          state: 'done',
          message: result.isCover ? `غلاف «${result.title}»` : `صورة إضافية لـ «${result.title}»`,
        });
      } catch (error) {
        update(item.key, {
          state: 'failed',
          message:
            error instanceof UnreadablePhotoError
              ? 'تعذّرت قراءة الصورة. إذا كانت من آيفون (HEIC) فحوّلها إلى JPEG أو اضبط الكاميرا على «الأكثر توافقاً».'
              : importErrorMessage(error),
        });
      }
    };
    const worker = async () => {
      while (next < queue.length) {
        const group = queue[next++] ?? [];
        for (const entry of group) await send(entry);
      }
    };

    await Promise.all(Array.from({ length: Math.min(PARALLEL_UPLOADS, queue.length) }, worker));
    setRunning(false);
    onUploaded();
  };

  const done = items.filter((item) => item.state === 'done').length;
  const failed = items.filter((item) => item.state === 'failed');
  const finished = done + failed.length;

  return (
    <section className={styles.card}>
      <StepTitle number="٣">ارفع صور الأغلفة دفعة واحدة</StepTitle>
      <p className={styles.muted}>
        سمِّ كل صورة برقم ISBN الكتاب: <code dir="ltr">9789953520848.jpg</code> تصبح غلافه (وتحلّ
        محلّ الغلاف السابق إن وُجد)، و<code dir="ltr">9789953520848-2.jpg</code> صورة إضافية له.
        اختر الصور كلها مرة واحدة؛ الصور الكبيرة تُصغَّر هنا قبل الرفع. استورد بيانات الكتب أولاً.
      </p>
      <div className={local.pickRow}>
        <FilePicker
          label="اختيار الصور"
          accept="image/jpeg,image/png,image/webp,image/heic,image/heif,.heic,.heif"
          multiple
          disabled={running}
          onFiles={(files) => void upload(files)}
        />
      </div>

      {items.length > 0 && (
        <>
          {running ? (
            <Progress done={finished} total={items.length} label="رفع الصور" />
          ) : (
            <div
              className={cx(local.notice, failed.length > 0 ? local.noticeGold : local.noticeGreen)}
            >
              <strong>
                رُفعت {formatCount(done)} صورة
                {failed.length > 0 && `، ولم تُرفع ${formatCount(failed.length)}`}.
              </strong>
              {failed.length > 0 && (
                <span className={local.noticeHint}>
                  صحّح أسماء الصور المرفوضة وارفعها وحدها من جديد.
                </span>
              )}
            </div>
          )}
          <ul className={local.coverList}>
            {[...failed, ...items.filter((item) => item.state !== 'failed')].map((item) => (
              <li key={item.key} className={cx(local.coverItem, local[`cover_${item.state}`])}>
                <span className={local.coverName} dir="ltr">
                  {item.name}
                </span>
                <span className={local.coverState}>
                  {item.state === 'waiting' && 'بالانتظار'}
                  {item.state === 'sending' && 'جارٍ الرفع…'}
                  {(item.state === 'done' || item.state === 'failed') && item.message}
                </span>
              </li>
            ))}
          </ul>
        </>
      )}
    </section>
  );
}
