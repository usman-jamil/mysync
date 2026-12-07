import { checkIcon, Icon } from '@mysync/site-icons';
import { formatBytes, Panel } from '@mysync/site-ui';
import { Button, ProgressBar } from '@mysync/site-ui/controls';
import type { DirectionDto, RunningDto } from '../api/types';
import { plural } from '../lib/format';

const STEPS: Record<string, string[]> = {
  sync: ['scanning', 'uploading', 'committing', 'downloading'],
  resolve: ['scanning', 'uploading', 'committing', 'downloading'],
  push: ['scanning', 'uploading', 'committing', 'downloading'],
  publish: ['uploading', 'committing'],
};

const STEP_WORDS: Record<string, string> = {
  scanning: 'looking at the files',
  uploading: 'uploading',
  committing: 'saving the new revision',
  downloading: 'downloading',
};

const PUBLISH_WORDS: Record<string, string> = { uploading: 'copying the files', committing: 'putting the page up' };

/** A job's progress, as `mysync tui` shows it: the step, one bar per direction, the current file, the items, Cancel. */
export function Progress({ running, onCancel }: { running: RunningDto; onCancel: () => void }) {
  const steps = STEPS[running.job.kind] ?? [];
  const index = running.phase ? steps.indexOf(running.phase) : -1;
  const words = running.job.kind === 'publish' ? PUBLISH_WORDS : STEP_WORDS;
  const step = index >= 0 ? `Step ${index + 1} of ${steps.length}: ${words[running.phase ?? ''] ?? running.phase}` : 'Starting…';
  const title = running.job.kind === 'push' && running.job.pushShare ? `Pushing ${running.job.pushPath ?? ''} to ${running.job.pushShare}` : `${capital(running.job.name)} in progress`;

  return (
    <Panel className="progress-view" labelledBy="progress-title">
      <div className="progress-head">
        <div>
          <h2 id="progress-title">{title}</h2>
          <p className="muted" aria-live="polite">
            {running.cancelling ? 'Cancelling… nothing half-done is committed.' : step}
          </p>
        </div>
        <Button variant="secondary" onClick={onCancel} disabled={running.cancelling}>
          Cancel
        </Button>
      </div>
      {running.upload ? <Direction label="Uploading" direction={running.upload} /> : null}
      {running.download ? <Direction label="Downloading" direction={running.download} /> : null}
      {running.finished.length === 0 ? null : (
        <details className="progress-items">
          <summary>{plural(running.finished.length, 'item')} done</summary>
          <ul>
            {running.finished.slice(-200).map((path) => (
              <li key={path}>
                <Icon icon={checkIcon} size={14} /> {path}
              </li>
            ))}
          </ul>
        </details>
      )}
      <p className="muted progress-note">Cancelling is safe: nothing half-done is committed.</p>
    </Panel>
  );
}

function Direction({ label, direction }: { label: string; direction: DirectionDto }) {
  const speed = direction.rate > 0 ? ` · ${formatBytes(direction.rate)}/s` : '';
  const detail = `${direction.filesDone.toLocaleString()} of ${plural(direction.files, 'file')} · ${formatBytes(direction.bytesDone)} of ${formatBytes(direction.bytes)}${speed}`;
  return (
    <div className="progress-direction">
      <ProgressBar label={label} value={direction.bytesDone} max={Math.max(direction.bytes, 1)} detail={detail} />
      {direction.current ? (
        <p className="progress-current" title={direction.current}>
          {direction.current}
        </p>
      ) : null}
    </div>
  );
}

function capital(text: string): string {
  return text.length === 0 ? text : text[0].toUpperCase() + text.slice(1);
}
