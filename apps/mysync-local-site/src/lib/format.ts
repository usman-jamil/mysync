/** How long ago, in words: `just now`, `5 min ago`, `3 h ago`, `2 days ago`, else the date. */
export function age(iso: string, now: Date = new Date()): string {
  const then = new Date(iso);
  if (Number.isNaN(then.getTime())) return iso;
  const seconds = Math.max(0, Math.round((now.getTime() - then.getTime()) / 1000));
  if (seconds < 45) return 'just now';
  const minutes = Math.round(seconds / 60);
  if (minutes < 60) return `${minutes} min ago`;
  const hours = Math.round(minutes / 60);
  if (hours < 24) return `${hours} h ago`;
  const days = Math.round(hours / 24);
  if (days < 30) return `${days} ${days === 1 ? 'day' : 'days'} ago`;
  return new Intl.DateTimeFormat(undefined, { dateStyle: 'medium' }).format(then);
}

/** `1 file`, `2 files`. */
export function plural(count: number, one: string, many = `${one}s`): string {
  return `${count.toLocaleString()} ${count === 1 ? one : many}`;
}

/** Bytes a second, as the TUI shows it: `4.1 MB/s`. */
export function rate(bytesPerSecond: number, bytes: (n: number) => string): string {
  return bytesPerSecond > 0 ? `${bytes(bytesPerSecond)}/s` : '';
}
