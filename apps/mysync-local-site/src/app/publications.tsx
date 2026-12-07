import { EmptyState, formatBytes, formatDateTime, Panel } from '@mysync/site-ui';
import { Banner, Button, StatusBadge } from '@mysync/site-ui/controls';
import { alertIcon, checkIcon, deleteIcon, infoIcon, rescanIcon } from '@mysync/site-icons';
import { useCallback, useEffect, useState } from 'react';
import type { Api } from '../api/client';
import type { ErrorDto, PublicationDto } from '../api/types';
import { age, plural } from '../lib/format';
import { type KeyRegistry, useScreenKeys } from './hooks';

export interface PublicationsProps {
  api: Pick<Api, 'publications'>;
  keys: KeyRegistry;
  /** Bumped when publications change (a publish or unpublish here or elsewhere): read again. */
  version: number;
  busy: boolean;
  blocked: boolean;
  onPublish: () => void;
  onOpen: (publication: PublicationDto) => void;
  onUnpublish: (publication: PublicationDto) => void;
}

const STATUS_LOOK = {
  published: { tone: 'share', icon: checkIcon, word: 'published' },
  pending: { tone: 'quiet', icon: infoIcon, word: 'pending' },
  failed: { tone: 'conflict', icon: alertIcon, word: 'failed' },
} as const;

/** The share's publications (read when the screen opens, never on load), Publish, the links, Unpublish. */
export function Publications({ api, keys, version, busy, blocked, onPublish, onOpen, onUnpublish }: PublicationsProps) {
  const [list, setList] = useState<PublicationDto[] | null>(null);
  const [error, setError] = useState<ErrorDto | null>(null);
  const [loading, setLoading] = useState(false);
  const [selected, setSelected] = useState(0);

  const load = useCallback(() => {
    setLoading(true);
    void api.publications().then((result) => {
      setLoading(false);
      if (result.ok) {
        setError(null);
        setList([...result.value.publications].sort((a, b) => (a.createdUtc < b.createdUtc ? 1 : -1)));
      } else setError(result.error);
    });
  }, [api]);

  useEffect(load, [load, version]);

  const current = list?.[Math.min(selected, (list?.length ?? 1) - 1)];
  useScreenKeys(keys, {
    down: () => setSelected((i) => Math.min((list?.length ?? 1) - 1, i + 1)),
    up: () => setSelected((i) => Math.max(0, i - 1)),
    publish: () => {
      if (!busy && !blocked) onPublish();
    },
    unpublish: () => {
      if (current && !busy) onUnpublish(current);
    },
    open: () => {
      if (current) onOpen(current);
    },
    reload: load,
  });

  return (
    <Panel className="publications" labelledBy="publications-title">
      <div className="panel-head">
        <div>
          <h2 id="publications-title">Publications</h2>
          <p className="muted">Public, read-only copies of this share: anyone with a link can browse and download.</p>
        </div>
        <div className="actions">
          <Button variant="quiet" icon={rescanIcon} onClick={load} busy={loading}>
            Reload
          </Button>
          <Button variant="primary" onClick={onPublish} disabled={busy || blocked}>
            Publish
          </Button>
        </div>
      </div>
      {error ? <Banner tone="error">{error.description}</Banner> : null}
      {list === null && !error ? <p className="muted">Reading the publications…</p> : null}
      {list?.length === 0 ? <EmptyState>Nothing published yet. Publish makes a public copy of the last synced state.</EmptyState> : null}
      {list && list.length > 0 ? (
        <ul className="item-list" aria-label="Publications">
          {list.map((publication, index) => {
            const look = STATUS_LOOK[publication.status];
            return (
              <li key={publication.id} className={index === selected ? 'item selected' : 'item'} aria-current={index === selected || undefined} onClick={() => setSelected(index)}>
                <div className="item-main">
                  <strong className="item-title">{publication.title}</strong>
                  <StatusBadge tone={look.tone} icon={look.icon}>
                    {look.word}
                  </StatusBadge>
                  <span className="muted">
                    revision {publication.revision} · {plural(publication.files, 'file')} · {formatBytes(publication.bytes)} ·{' '}
                    <time dateTime={publication.createdUtc} title={formatDateTime(publication.createdUtc)}>
                      {age(publication.createdUtc)}
                    </time>{' '}
                    by {publication.createdBy}
                  </span>
                </div>
                <div className="actions">
                  <Button small onClick={() => onOpen(publication)}>
                    {publication.status === 'published' ? 'Link and commands' : 'Details'}
                  </Button>
                  <Button small variant="quiet" icon={deleteIcon} onClick={() => onUnpublish(publication)} disabled={busy}>
                    Unpublish
                  </Button>
                </div>
              </li>
            );
          })}
        </ul>
      ) : null}
    </Panel>
  );
}
