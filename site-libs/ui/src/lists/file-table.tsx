import { useWindowVirtualizer } from '@tanstack/react-virtual';
import { type ReactNode, useEffect, useLayoutEffect, useRef, useState } from 'react';

export interface FileTableProps<Row> {
  rows: readonly Row[];
  /** A stable key per row (`folder:docs`, `file:docs/a.md`). */
  rowKey: (row: Row) => string;
  /** The header row's cells (`<span role="columnheader" className="col-name">Name</span>`, …). */
  header: ReactNode;
  /** One row's cells, each `role="cell"`. */
  renderRow: (row: Row, index: number) => ReactNode;
  /** Pixels, the same for every row. */
  rowHeight: number;
  /** The table's accessible name. */
  label: string;
  /** Shown instead of the table when there are no rows. */
  emptyText: ReactNode;
  /** Extra classes on a row (`selected`). */
  rowClassName?: (row: Row, index: number) => string | undefined;
  /** A row to keep in view (the one chosen with the keyboard): scrolled to when it changes. */
  scrollToIndex?: number;
}

/**
 * The publication page's file list, shared: a header row and rows of fixed height, virtualized
 * against the window, so only the rows on screen are in the DOM (100,000 entries stay smooth).
 * Each app sets its columns with `.file-row { grid-template-columns: … }`.
 */
export function FileTable<Row>({ rows, rowKey, header, renderRow, rowHeight, label, emptyText, rowClassName, scrollToIndex }: FileTableProps<Row>) {
  const listRef = useRef<HTMLDivElement>(null);
  const [scrollMargin, setScrollMargin] = useState(0);

  useLayoutEffect(() => {
    setScrollMargin(listRef.current?.offsetTop ?? 0);
  }, []);

  const virtualizer = useWindowVirtualizer({
    count: rows.length,
    estimateSize: () => rowHeight,
    overscan: 12,
    scrollMargin,
  });

  useEffect(() => {
    if (scrollToIndex !== undefined && scrollToIndex >= 0 && scrollToIndex < rows.length) virtualizer.scrollToIndex(scrollToIndex, { align: 'auto' });
  }, [scrollToIndex, rows.length, virtualizer]);

  if (rows.length === 0) {
    return <EmptyState>{emptyText}</EmptyState>;
  }

  return (
    <div className="file-list" role="table" aria-label={label} aria-rowcount={rows.length}>
      <div className="file-row file-head" role="row">
        {header}
      </div>
      <div ref={listRef} className="file-rows" style={{ height: virtualizer.getTotalSize() }} role="rowgroup">
        {virtualizer.getVirtualItems().map((item) => {
          const row = rows[item.index];
          const extra = rowClassName?.(row, item.index);
          return (
            <div
              key={rowKey(row)}
              className={extra ? `file-row ${extra}` : 'file-row'}
              role="row"
              aria-rowindex={item.index + 1}
              style={{ height: rowHeight, transform: `translateY(${item.start - virtualizer.options.scrollMargin}px)` }}
            >
              {renderRow(row, item.index)}
            </div>
          );
        })}
      </div>
    </div>
  );
}

/** "Nothing here": a quiet, dashed box in place of a list. */
export function EmptyState({ children }: { children: ReactNode }) {
  return <p className="empty">{children}</p>;
}
