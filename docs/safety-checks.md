[mysync](../README.md) › [Contents](../README.md#contents) › Safety checks

# Safety checks

- **Mass deletes stop the sync.** If a sync would delete more than half of the files and more than 10 of them, here or in the share, it stops with exit code 7. This guards against an unmounted drive or a wrong folder. `--allow-mass-delete` lets it go ahead.
- **Large first uploads ask first.** The first `sync` after `init` of more than 1,000 files or 1 GB asks for confirmation. Without a terminal (in scripts and CI), pass `--yes` instead. `init` itself uploads nothing, so it never asks.
- **Risky folders are refused.** `mysync init` won't make a share of your home folder, a drive or volume root, or `/` without `--force`, and `clone` never clones into one.
- **Busy files are left alone.** A file that is locked, unreadable, a symlink, or changing while it's read is skipped, reported, and retried on the next run. It is never treated as deleted.
- **Interrupting is safe.** Ctrl+C (exit 130), a crash or a lost connection never leaves a half-applied change in the share, and the next `sync` carries on from where things stand.
- **Concurrent syncs merge.** Two machines syncing at once both succeed. If another machine committed first, mysync re-plans and retries.

---

← [Ignoring files](ignoring-files.md) · [Contents](../README.md#contents) · [The terminal interface (`mysync tui`)](tui.md) →
