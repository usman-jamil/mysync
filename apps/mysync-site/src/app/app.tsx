import { useEffect, useMemo, useState } from 'react';
import { loadSiteData, type LoadResult, type SiteData } from '../contract/site-data';
import { FolderIndex } from '../lib/folder-index';
import { formatBytes, formatCount, formatDateTime } from '../lib/format';
import { Breadcrumbs } from './breadcrumbs';
import { DownloadPanel, publicationBaseUrl } from './download-panel';
import { FileList } from './file-list';
import { useDebounced, useHashFolder } from './hooks';
import { Icon, searchIcon } from '@mysync/site-icons';
import { ErrorPage, Favicon, Page, PageContent, PageFooter, PageHeader, ThemeSwitcher, Wordmark } from '@mysync/site-ui';
import { THEME_STORAGE_KEY } from './theme';

export function App({ data }: { data: unknown }) {
  const loaded: LoadResult = useMemo(() => loadSiteData(data), [data]);
  return loaded.ok ? <Publication data={loaded.data} /> : <ErrorState reason={loaded.reason} detail={loaded.detail} />;
}

function Publication({ data }: { data: SiteData }) {
  const { publication, totals } = data;
  const index = useMemo(() => new FolderIndex(data.entries), [data.entries]);
  const hashFolder = useHashFolder();
  const folder = index.has(hashFolder) ? hashFolder : '';
  const [query, setQuery] = useState('');
  const search = useDebounced(query, 150).trim();

  const rows = useMemo(() => (search === '' ? index.rows(folder) : index.search(search)), [index, folder, search]);
  const baseUrl = useMemo(() => publicationBaseUrl(window.location), []);

  useEffect(() => {
    document.title = publication.title;
  }, [publication.title]);

  return (
    <Page>
      <Favicon />
      <PageHeader
        title={publication.title}
        actions={<ThemeSwitcher storageKey={THEME_STORAGE_KEY} />}
        meta={
          <>
            <span>
              Published <time dateTime={publication.publishedUtc}>{formatDateTime(publication.publishedUtc)}</time>
            </span>
            <span aria-hidden="true">·</span>
            <span>{formatCount(totals.files, 'file', 'files')}</span>
            <span aria-hidden="true">·</span>
            <span>{formatBytes(totals.bytes)}</span>
          </>
        }
      />

      <PageContent>
        <DownloadPanel downloads={data.downloads} baseUrl={baseUrl} />

        <div className="toolbar">
          {search === '' ? (
            <Breadcrumbs folder={folder} rootLabel="All files" />
          ) : (
            <p className="search-summary" role="status">
              {formatCount(rows.length, 'match', 'matches')} for “{search}”
            </p>
          )}
          <label className="search">
            <Icon icon={searchIcon} />
            <span className="visually-hidden">Search all files</span>
            <input
              type="search"
              placeholder="Search all files"
              value={query}
              onChange={(event) => setQuery(event.target.value)}
              autoComplete="off"
              spellCheck={false}
            />
          </label>
        </div>

        <FileList
          key={search === '' ? `folder:${folder}` : 'search'}
          rows={rows}
          showFolders={search !== ''}
          emptyText={search === '' ? 'This folder is empty.' : 'No file or folder matches your search.'}
        />
      </PageContent>

      <PageFooter>
        <span>Revision {publication.revision}</span>
        <span aria-hidden="true">·</span>
        <Generator text={publication.generator} />
      </PageFooter>
    </Page>
  );
}

const errorTitles: Record<Exclude<LoadResult, { ok: true }>['reason'], string> = {
  missing: 'This publication could not be loaded',
  unsupported: 'This publication needs a newer page',
  invalid: 'This publication is damaged',
};

/** "mysync 0.19.1" as the wordmark and its version; anything else as it is. */
function Generator({ text }: { text: string }) {
  const match = /^mysync(?: (.+))?$/.exec(text);
  if (!match) return <span>{text}</span>;
  return <Wordmark size={14}>{match[1]}</Wordmark>;
}

function ErrorState({ reason, detail }: { reason: keyof typeof errorTitles; detail: string }) {
  return (
    <>
      <Favicon />
      <ErrorPage title={errorTitles[reason]} themeStorageKey={THEME_STORAGE_KEY}>
        <p>{detail}</p>
        <p className="muted">If it was just published, try again in a minute. Otherwise, ask whoever shared the link.</p>
      </ErrorPage>
    </>
  );
}

export default App;
