import { addIcon, deleteIcon, rescanIcon } from '@mysync/site-icons';
import { EmptyState, formatDateTime, Panel } from '@mysync/site-ui';
import { Banner, Button } from '@mysync/site-ui/controls';
import { useCallback, useEffect, useState } from 'react';
import type { Api } from '../api/client';
import type { ErrorDto, NoteDto } from '../api/types';
import { age, plural } from '../lib/format';
import { firstLine } from './dialogs';
import { type KeyRegistry, useScreenKeys } from './hooks';

export interface NotesProps {
  api: Pick<Api, 'notes'>;
  keys: KeyRegistry;
  share: string;
  /** Bumped when notes change: read again, keeping the highlighted note (or highlighting a new one). */
  version: number;
  highlight: string | null;
  onAdd: () => void;
  onDelete: (note: NoteDto) => void;
}

/** The share's notes (read when the screen opens, never on load), newest first; the selected one in full. */
export function Notes({ api, keys, share, version, highlight, onAdd, onDelete }: NotesProps) {
  const [notes, setNotes] = useState<NoteDto[] | null>(null);
  const [warnings, setWarnings] = useState<ErrorDto[]>([]);
  const [error, setError] = useState<ErrorDto | null>(null);
  const [loading, setLoading] = useState(false);
  const [selectedId, setSelectedId] = useState<string | null>(null);

  const load = useCallback(() => {
    setLoading(true);
    void api.notes().then((result) => {
      setLoading(false);
      if (!result.ok) {
        setError(result.error);
        return;
      }
      setError(null);
      setWarnings(result.value.warnings);
      setNotes((previous) => {
        const next = result.value.notes;
        setSelectedId((id) => {
          if (highlight && next.some((note) => note.id === highlight)) return highlight;
          if (id && next.some((note) => note.id === id)) return id;
          // The highlighted note went: its neighbour takes its place.
          const was = previous?.findIndex((note) => note.id === id) ?? -1;
          return next[Math.min(Math.max(was, 0), next.length - 1)]?.id ?? null;
        });
        return next;
      });
    });
  }, [api, highlight]);

  useEffect(load, [load, version]);

  const index = notes?.findIndex((note) => note.id === selectedId) ?? -1;
  const current = index >= 0 ? notes?.[index] : undefined;
  useScreenKeys(keys, {
    down: () => {
      if (notes && notes.length > 0) setSelectedId(notes[Math.min(notes.length - 1, index + 1)].id);
    },
    up: () => {
      if (notes && notes.length > 0) setSelectedId(notes[Math.max(0, index - 1)].id);
    },
    'add-note': onAdd,
    'delete-note': () => {
      if (current) onDelete(current);
    },
    reload: load,
  });

  return (
    <Panel className="notes" labelledBy="notes-title">
      <div className="panel-head">
        <div>
          <h2 id="notes-title">Notes</h2>
          <p className="muted">
            {notes === null ? `The notes of ${share}` : notes.length === 0 ? `${share} has no notes yet` : `${plural(notes.length, 'note')} on ${share}, newest first`} · everyone with the share sees them
          </p>
        </div>
        <div className="actions">
          <Button variant="quiet" icon={rescanIcon} onClick={load} busy={loading}>
            Reload
          </Button>
          <Button variant="primary" icon={addIcon} onClick={onAdd}>
            Add a note
          </Button>
        </div>
      </div>
      {error ? <Banner tone="error">{error.description}</Banner> : null}
      {warnings.map((warning) => (
        <Banner key={warning.code + warning.description} tone="warning">
          {warning.description}
        </Banner>
      ))}
      {notes === null && !error ? <p className="muted">Reading the notes…</p> : null}
      {notes?.length === 0 ? <EmptyState>No notes yet. Add one to tell the team something about this share.</EmptyState> : null}
      {notes && notes.length > 0 ? (
        <div className="notes-layout">
          <ul className="item-list" aria-label="Notes">
            {notes.map((note) => (
              <li key={note.id} className={note.id === selectedId ? 'item selected' : 'item'} aria-current={note.id === selectedId || undefined} onClick={() => setSelectedId(note.id)}>
                <div className="item-main">
                  <code>{note.shortId}</code>
                  <span className="muted">
                    <time dateTime={note.createdUtc} title={formatDateTime(note.createdUtc)}>
                      {age(note.createdUtc)}
                    </time>{' '}
                    · {note.author}
                  </span>
                  <span className="item-title">{firstLine(note.text)}</span>
                </div>
              </li>
            ))}
          </ul>
          {current ? (
            <article className="note-full" aria-label={`Note ${current.shortId}`}>
              <header>
                <h3>
                  <code>{current.shortId}</code>
                </h3>
                <p className="muted">
                  {current.author} · <time dateTime={current.createdUtc}>{formatDateTime(current.createdUtc)}</time> · share revision {current.revision}
                </p>
              </header>
              <p className="note-text">{current.text}</p>
              <div className="actions">
                <Button small variant="quiet" icon={deleteIcon} onClick={() => onDelete(current)}>
                  Delete
                </Button>
              </div>
            </article>
          ) : null}
        </div>
      ) : null}
    </Panel>
  );
}

