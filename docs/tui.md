[mysync](../README.md) › [Contents](../README.md#contents) › The terminal interface (`mysync tui`)

# Using the terminal interface (`mysync tui`)

`mysync tui` opens a full-screen interface for the folder you start it in: what every file's status is, and what the next sync would do with it. Sync with live progress bars, decide conflicts, push one file or folder to another share, publish the share and manage its publications, and read and write the share's notes, all from the keyboard. It works wherever mysync works, including over SSH and on Windows servers through Remote Desktop. Prefer a browser? [`mysync web`](web.md) is the same in a page.

```bash
cd ~/work/app-config
mysync tui
```

```text
 mysync · app-config                                                         /home/usman/work/app-config
 share revision 42 · last changed by ali@SERVER01 · 3 notes                   scanned 2 minutes ago
────────────────────────────────────────────────────────────────────────────────────────────────────
  ↑ 2 to upload 9.8 KB    ↓ 2 to download 1.3 MB    − 2 to delete    ! 1 conflict    1 skipped
────────────────────────────────────────────────────────────────────────────────────────────────────
 Show:   All 13   Here 3   Share 3   Conflicts 1   Other 2   Synced 4                      / search

   Name                                    Status                    Size  Details
   ▾ config/                               2 changes
       app.staging.yml                     ↓ changed in share      4.1 KB  ali@SERVER01 · rev 42
       app.yml                             ↑ changed here          4.2 KB  today 11:02
 ▸ ▾ deploy/                               2 changes
       deploy.ps1                          ! conflict              8.8 KB  both sides changed it
       notes.md                            ↑ new here              5.6 KB  today 10:47
```

- **In a folder that's already a share,** it opens straight away and rescans once. Nothing else happens until you press a key: no background syncing, no watching.
- **In a folder that isn't a share,** it stops (exit 4) and says to run `mysync init` (a new share: your files then show as "new here", and the first `s` uploads them) or `mysync clone <name>` (an existing one) first.
- **Keys:** `↑` `↓` (or `k` `j`) move, `→` / `Enter` open a folder, `←` closes it; `r` rescans; `s` syncs; `g` saves the share's version of the highlighted file (below); `p` pushes the highlighted file or folder to another share; `P` shows the publications; `n` shows the notes; `c` shows the conflicts (`m` keeps yours, `t` keeps theirs, `M` / `T` for all of them, `d` shows the diff); `f` / `1`–`6` filter the list; `/` searches; `?` lists every key; `Esc` goes back or cancels a running job; `q` quits. Ctrl+C cancels a running job (a second one quits).
- **Conflicts** the rescan finds are decided after a sync has recorded them (the sync leaves them as they are), exactly as with `mysync resolve`.
- **The share's version of a file** (`g`): saves the version the share has now of the highlighted file, whatever this folder holds, without syncing: into your Downloads folder (or home) unless you type another folder, never into this share's own folder. Useful to look at another machine's change, or at the other side of a conflict, before you sync. Single files only: get a folder with `mysync pull`.
- **Push** (`p`) sends a copy of one item to another share, as `mysync push` does; nothing here or in this folder's share changes.
- **Publications** (`P`) lists the share's publications, newest first, as `mysync publications` does: title, status, revision, size and age, and the highlighted one's link. `n` publishes a public, read-only copy of the share as it is in the share now, as `mysync publish` does (see [Publishing](publishing.md), with the same settings): type a title or keep the folder's name, then `Enter`; the dialog says how many changes here aren't synced yet (they won't be in it). When it's up, the link and the download commands are shown to copy. `Enter` shows them again for any publication, and `u` takes one down (after `y`), as `mysync unpublish` does: its link stops working at once.
- **Notes** (`n`): the share's [notes](notes.md), newest first, with the highlighted one's full text below. `a` adds one (one line, up to 500 characters; for longer ones use `mysync notes add`), `d` deletes the highlighted one (after `y`), `PgUp` / `PgDn` scroll a long note, `r` reads them again, `Esc` goes back. The header says how many there are and how new the newest is, when there's room. Notes are read when you open the screen and at each rescan; nothing is fetched in the background.
- **Window size:** at least 80 × 24. Below 100 columns the Details column is left out.
- **`--ascii`** draws with plain ASCII symbols (it's automatic when the terminal's output isn't UTF-8); **`--no-color`** (or the `NO_COLOR` variable) drops colours: every status also has a word.
- **Not in it, on purpose:** [key/value pairs](key-value-pairs.md) (their values are usually secrets, and a screen showing them is too easy to share; use `mysync kv`), pull, publishing an older revision, delete, rename, gc and compression settings (use the commands); choosing another folder or share; push filters; the mouse; watching the folder for changes. A CLI `mysync sync` in the same folder still works while it's open; only one interface can run per folder, `mysync tui` or [`mysync web`](web.md) (exit 6 otherwise, naming the one that runs). It needs a real terminal: in scripts, use `mysync sync` (exit 2 otherwise).

---

← [Safety checks](safety-checks.md) · [Contents](../README.md#contents) · [The browser interface](web.md) →
