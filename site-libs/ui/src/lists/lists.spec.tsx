import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { useState } from 'react';
import { vi } from 'vitest';
import { Breadcrumbs, EmptyState, FileTable, formatBytes, formatCount, formatDateTime, SearchBox } from '../index';

window.scrollTo = vi.fn() as unknown as typeof window.scrollTo;

describe('FileTable', () => {
  const header = <span role="columnheader">Name</span>;

  it('draws a header and only the rows on screen', () => {
    const rows = Array.from({ length: 100_000 }, (_, i) => `file-${i}`);
    render(<FileTable rows={rows} rowKey={(row) => row} rowHeight={48} label="Files" header={header} emptyText="Empty" renderRow={(row) => <span role="cell">{row}</span>} />);
    const table = screen.getByRole('table', { name: 'Files' });
    expect(table.getAttribute('aria-rowcount')).toBe('100000');
    const drawn = within(table).getAllByRole('row');
    expect(drawn.length).toBeGreaterThan(1);
    expect(drawn.length).toBeLessThan(100);
    expect(drawn[1].getAttribute('aria-rowindex')).toBe('1');
  });

  it('marks rows with the classes it is given', () => {
    render(
      <FileTable rows={['a', 'b']} rowKey={(row) => row} rowHeight={48} label="Files" header={header} emptyText="Empty" renderRow={(row) => <span role="cell">{row}</span>} rowClassName={(row) => (row === 'b' ? 'selected' : undefined)} />,
    );
    const rows = screen.getAllByRole('row');
    expect(rows[1].className).toBe('file-row');
    expect(rows[2].className).toBe('file-row selected');
  });

  it('scrolls to the row it is asked to keep in view', () => {
    const scrollTo = vi.mocked(window.scrollTo);
    scrollTo.mockClear();
    const rows = Array.from({ length: 1000 }, (_, i) => `file-${i}`);
    render(<FileTable rows={rows} rowKey={(row) => row} rowHeight={48} label="Files" header={header} emptyText="Empty" renderRow={(row) => <span role="cell">{row}</span>} scrollToIndex={500} />);
    expect(scrollTo).toHaveBeenCalled();
  });

  it('says so when there are no rows', () => {
    render(<FileTable rows={[]} rowKey={(row: string) => row} rowHeight={48} label="Files" header={header} emptyText="This folder is empty." renderRow={() => null} />);
    expect(screen.queryByRole('table')).toBeNull();
    expect(screen.getByText('This folder is empty.').className).toBe('empty');
  });

  it('has an empty state on its own', () => {
    render(<EmptyState>Nothing here</EmptyState>);
    expect(screen.getByText('Nothing here').tagName).toBe('P');
  });
});

describe('Breadcrumbs', () => {
  it('links every folder above the current one through the app’s href', () => {
    render(<Breadcrumbs folder="docs/über café" rootLabel="All files" href={(folder) => `#/${folder}`} />);
    const nav = screen.getByRole('navigation', { name: 'Folder' });
    expect(within(nav).getByRole('link', { name: 'All files' }).getAttribute('href')).toBe('#/');
    expect(within(nav).getByRole('link', { name: 'docs' }).getAttribute('href')).toBe('#/docs');
    expect(within(nav).getByText('über café').getAttribute('aria-current')).toBe('page');
  });

  it('shows only the root, current, at the top', () => {
    render(<Breadcrumbs folder="" rootLabel="This folder" href={() => '#/'} />);
    expect(screen.queryByRole('link')).toBeNull();
    expect(screen.getByText('This folder').getAttribute('aria-current')).toBe('page');
  });
});

describe('SearchBox', () => {
  it('is a labelled search field with the magnifier', async () => {
    function Host() {
      const [value, setValue] = useState('');
      return (
        <>
          <SearchBox value={value} onChange={setValue} label="Search this folder" />
          <output>{value}</output>
        </>
      );
    }
    const { container } = render(<Host />);
    const input = screen.getByRole('searchbox', { name: 'Search this folder' });
    expect(input.getAttribute('placeholder')).toBe('Search this folder');
    expect(container.querySelector('svg')?.getAttribute('data-icon')).toBe('search');
    await userEvent.type(input, 'logs');
    expect(container.querySelector('output')?.textContent).toBe('logs');
  });
});

describe('formatting', () => {
  it.each([
    [0, '0 B'],
    [1023, '1023 B'],
    [1234, '1.2 KB'],
    [1_363_148, '1.3 MB'],
    [150 * 1024 ** 3, '150 GB'],
    [-1, '—'],
    [Number.NaN, '—'],
  ])('%d bytes is %s', (bytes, text) => expect(formatBytes(bytes)).toBe(text));

  it('counts in words', () => {
    expect(formatCount(1, 'file', 'files')).toBe('1 file');
    expect(formatCount(2, 'file', 'files')).toBe('2 files');
  });

  it('shows a time in local time, or the text when it isn’t one', () => {
    expect(formatDateTime('not a date')).toBe('not a date');
    expect(formatDateTime('2026-11-18T07:30:00Z')).not.toBe('2026-11-18T07:30:00Z');
  });
});
