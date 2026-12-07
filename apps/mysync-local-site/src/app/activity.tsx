import { formatDateTime, EmptyState, Panel } from '@mysync/site-ui';
import type { ActivityDto } from '../api/types';

/** What happened in this session, newest first: jobs, downloads, notes and publications. */
export function Activity({ activity }: { activity: ActivityDto[] }) {
  return (
    <Panel className="activity" labelledBy="activity-title">
      <h2 id="activity-title">This session</h2>
      {activity.length === 0 ? (
        <EmptyState>Nothing yet. Syncs, pushes, downloads and changes to notes and publications are listed here.</EmptyState>
      ) : (
        <ol className="activity-list">
          {activity.map((line, i) => (
            <li key={`${line.time}-${i}`} className={`activity-line ${line.tone}`}>
              <time dateTime={line.time}>{formatDateTime(line.time)}</time>
              <span>{line.text}</span>
            </li>
          ))}
        </ol>
      )}
    </Panel>
  );
}
