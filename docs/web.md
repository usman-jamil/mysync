[mysync](../README.md) › [Contents](../README.md#contents) › The browser interface (`mysync web`)

# Using the browser interface (`mysync web`)

`mysync web` opens the folder you start it in as a page in your browser: the same features as [`mysync tui`](tui.md), with a mouse, buttons and the keyboard. It's for anyone who'd rather not learn a terminal screen: every file's status and what the next sync would do with it, sync with live progress, conflicts with their diff, the share's version of any file, push to another share, publications and notes.

The page is served by mysync itself, from your own machine, to your own machine: it listens on `127.0.0.1` only, and nothing else can reach it. There is still no server of ours anywhere: the files go between this folder and your storage, as with `mysync sync`.

```bash
cd ~/work/app-config
mysync web
```

```text
mysync web · app-config
  Open:  http://127.0.0.1:52817/?t=Xq3…
  Press Ctrl+C to stop.
```

## Starting and stopping

- **In a folder that's already a share,** it starts a local server on a free port, prints the link, opens it in your default browser and rescans once. Nothing else happens until you press a button or key: no background syncing, no watching.
- **In a folder that isn't a share,** it stops (exit 4) before anything listens, and says to run `mysync init` (a new share) or `mysync clone <name>` (an existing one) first.
- **`--port <n>`** picks the port (1024–65535; exit 2 otherwise, or if something else uses it). **`--no-open`** prints the link without opening a browser. If a browser can't be opened, mysync says so and keeps running: open the link yourself.
- **The link holds a one-time key** (`?t=…`). Opening it gives that browser tab access and takes the key out of the address bar; a new key is made every time `mysync web` starts, so an old link doesn't work. Don't paste the link anywhere you wouldn't paste your storage settings.
- **Stop it** with `Ctrl+C` in the terminal, or **Quit** on the page. Either way a running job is cancelled safely first (nothing half-done is committed, exactly as `Ctrl+C` during `mysync sync`), then mysync exits with 0. A second `Ctrl+C` stops at once (exit 130). Closing the tab doesn't stop it: open the link again to come back. It never stops on its own.
- **One interface per folder:** while `mysync web` runs, a second `mysync web` or a `mysync tui` in the same folder stops with exit 6 and says which one is running (its process and port, where the system lets it read them). A CLI `mysync sync` in the same folder still works.
- **No terminal needed.** It can run in the background or under a service manager; stdout gets the three lines above and nothing more, warnings and logs go to stderr. With `--json` it prints one JSON document when it starts listening (`command`, `url`, `port`, `folder`, `shareId`, `shareName`) and nothing else.

### On a machine you reach over SSH

When `mysync web` runs in an SSH session (`SSH_CONNECTION` or `SSH_TTY` is set), it doesn't try to open a browser there. It prints the tunnel to type on your own machine instead:

```text
This is an SSH session. On your own machine, run:  ssh -L 52817:127.0.0.1:52817 build-server
then open the link above there.
```

Run that, then open the printed link in your own browser: the page comes through the tunnel. Use `--port` to pick a port that's free on both machines.

## The page

- **Files** (the start): a summary line (what's to upload, download and delete, conflicts, skipped), filter chips with counts (all, changes here, changes in the share, conflicts, skipped and ignored, synced), search, and the folder tree. Every status has an icon and a word, never colour alone. **Rescan** and **Sync** are at the top; while a job runs its progress replaces the summary (one bar per direction, the current file), with **Cancel**.
- **The share's version of a file:** select a file and choose **Download the share's version** (`g`). Your browser saves the version the share has now, whatever this folder holds, without syncing anything: useful to look at another machine's change before you sync, or at the other side of a conflict. It's always saved as a download, never opened as a page, and its checksum is verified while it streams (a damaged file never arrives complete). Single files only: get a folder with `mysync pull`.
- **Push** (`p`): sends a copy of the selected file or folder to another share, as `mysync push` does. Tick "create" to make the share. When it's done the page shows the command that fetches the copy elsewhere (and, for a share it made, the one that removes it).
- **Conflicts** (`c`): each conflict with both sides (size, modified, who), **Keep mine** / **Keep theirs** (or for all of them), and the **diff**. Conflicts a rescan finds are decided after a sync has recorded them, exactly as with `mysync resolve`.
- **Publications** (`P`): the share's publications, newest first. **Publish** makes a public, read-only copy of the share as it is in the share now (see [Publishing](publishing.md); same settings), and shows its link and download commands to copy. **Unpublish** takes one down: its link stops working at once.
- **Notes** (`n`): the share's [notes](notes.md), newest first, with the selected one's full text. Add one (up to 500 characters; for longer ones use `mysync notes add`) or delete one.
- **Activity** (`l`): what happened in this session, newest first.
- **Keys:** the same as the terminal interface where they mean the same thing; `?` lists them all. Nothing that changes anything happens on load, and confirmations (a mass delete, a large first upload, unpublish, deleting a note, quitting during a job) put Cancel first.
- The page follows your system's light or dark setting, or the theme you choose on it.

## Not in it, on purpose

The same as the terminal interface: [key/value pairs](key-value-pairs.md) (their values are usually secrets, and a page showing them is too easy to share or screenshot; use `mysync kv`), pull, publishing an older revision, delete, rename, gc and compression settings (use the commands); choosing another folder or share; push filters; watching the folder for changes. It isn't a way to reach a folder on another machine without a tunnel, or to share a folder with someone else's browser: one person, one machine, one folder.

## How it's kept safe

The page can do whatever `mysync` can do in this folder with your storage settings, so the server only lets that one page in. It listens on `127.0.0.1` only, never on the network. Every request must name `127.0.0.1:<port>` as its host, so a web page from elsewhere can't reach it through a DNS trick. Only a browser that opened the link (holding the one-time key) gets the session cookie, which other sites can't send. Every action also needs the page's own origin and a header other sites can't set, so another tab can't start a sync or a push. The page is served with a strict content-security policy and loads nothing from anywhere else. File names, notes and diffs from other people are always shown as text. Downloads never run in the page. The key is never written to a log, an error or the lock file (`.mysynctool.ui` holds only the process ID, which interface, and the port). Your storage settings never reach the browser at all.

---

← [The terminal interface](tui.md) · [Contents](../README.md#contents) · [Collecting from servers](collecting-from-servers.md) →
