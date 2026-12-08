[mysync](../README.md) › [Contents](../README.md#contents) › Commands

# Commands

| Command | What it does |
| --- | --- |
| `mysync init [--name <name>]` | Make this folder a new, empty share, named after the folder unless `--name` is given, stored [compressed](compression.md) unless `--no-compress`. Nothing is uploaded until the next `sync`. |
| `mysync clone <name> [<folder>]` | Clone a share, by its name or share ID, into a new folder named after it (or `<folder>`; `.` for this one), created for it. `--force` merges a folder that already has files. If the clone fails or is cancelled, what it created is removed again. |
| `mysync sync` | Two-way sync this folder with its share (after `init` or `clone`). |
| `mysync shares` | List every named share: its name and share ID. |
| `mysync rename <name>` | Give this folder's share a new name (or a first one, for a share from an older version). |
| `mysync compression [on\|off]` | Show the share's compression setting, or turn it on or off for files uploaded from now on. `--share <name>` for another share. |
| `mysync status` | Show what `sync` would do, plus conflicts and warnings. Changes nothing. |
| `mysync info [<name>]` | The share's names and ID, storage, this folder's revision against the share's, file count and size, open conflicts. |
| `mysync conflicts` | List open conflicts: path, kind, both versions, and who changed the share. Works offline. |
| `mysync diff [<path>...]` | Show what differs between your version of a file and the share's, ending with the `resolve` commands to paste. No paths: every open conflict. |
| `mysync resolve <path>... --keep local\|remote` | Decide conflicts. `--all` instead of paths decides every one. |
| `mysync gc` | Delete stored files no recent revision uses, and old history. |
| `mysync delete [<name>] --yes` | Delete a share for every machine: its stored files, history, publications, notes and key/value pairs, and free its name. Local files stay. |
| `mysync notes` | Short messages on the share: `notes` lists them, `notes add` / `show` / `delete`. See [Notes](notes.md). |
| `mysync kv` | Key/value pairs on the share (settings, secrets): `kv` lists the keys, `kv set` / `get` / `delete` / `export`. See [Key/value pairs](key-value-pairs.md). |
| `mysync push <name> [<path>...]` | Upload files into a new folder `<host>/<time>/` of a share, without syncing: for collecting logs and data from servers. See [Collecting from servers](collecting-from-servers.md). |
| `mysync pull <name> [<share-path>...]` | Download the share, or folders and files of it, into an ordinary folder: read-only, no sync state. `--latest` takes the newest push of each host.
| `mysync tui` | A full-screen terminal interface for this folder: every file's status, sync with live progress, conflicts, push one item to another share. See [Using the terminal interface](tui.md).
| `mysync web [--port <n>] [--no-open]` | The same in your browser, served from this machine only (`127.0.0.1`): every file's status, sync, conflicts, the share's version of a file, push, publications and notes. Runs until Ctrl+C or Quit. See [Using the browser interface](web.md).
| `mysync mcp [--allow <folder>]...` | A local connector for Claude Code and Claude Desktop: Claude lists shares, uploads, clones, syncs, pulls, pushes, and reads notes and keys when you ask in a chat. Started by the app over standard input and output, no port. `--print-config claude-code\|claude-desktop` prints the setup. See [Using mysync from Claude](claude-connector.md). |
| `mysync publish` | Publish a snapshot of the share as a read-only website anyone with the link can browse and download from. |
| `mysync publications` | List the share's publications and their links. |
| `mysync unpublish <id>` | Take a publication down; its link stops working at once. |
| `mysync update` | Update mysync itself to the latest release, verified before it replaces anything. |
| `mysync self-check` | Check this binary works on this machine. |

Options for `init`:

- `--name <name>`: the share's name. Without it, the name is made from the folder's name (`Q3 Reports` becomes `q3-reports`); if that can't be a share name, `init` asks for `--name`.
- `--no-compress`: store the share's files as they are. New shares are compressed by default; see [Compression](compression.md).
- `--force`: allow your home folder or a drive root.

Options for `sync`:

- `-n, --dry-run`: show the plan without changing anything.
- `--no-delete`: delete nothing, here or in the share; deletions wait for a later run.
- `--allow-mass-delete`: see [Safety checks](safety-checks.md).
- `-y, --yes`: don't ask before the first upload of a large folder (over 1,000 files or 1 GB).

Options for `clone`: `--force`, to clone into a folder that already has files. They are merged with the share against nothing: the same content is kept, different content is a conflict, files only here are uploaded. Nothing is overwritten, and after a failed clone every file stays.

> [!NOTE]
> **Changed in 0.14:** `mysync sync --name <name>` and `mysync sync <share>` are gone. Use `mysync init --name <name>` (then `mysync sync`) and `mysync clone <share>`. The old forms exit 2 and say what to run instead.

> [!NOTE]
> **Changed in 0.17:** new shares (`mysync init`, `mysync push --create`) are [compressed](compression.md) by default; `--no-compress` opts out. `--compress` still works but does nothing (it only warns), so existing scripts keep running. Every machine needs mysync 0.7.5 or later to use a new share: older ones refuse it with "upgrade mysync". Existing shares are left as they were.

Options for `resolve`: `--all`, `-n, --dry-run`.

Options for `notes`: `--limit <n>`, `--all`; `notes add`: `--file <path>`; every `notes` command: `--share <name|id>`. See [Notes](notes.md).

Options for `kv set`: `--file <path>`, `--exact`; `kv export`: `--format dotenv|shell|powershell|json`; every `kv` command: `--share <name|id>`. See [Key/value pairs](key-value-pairs.md).

Options for `push`: `--updated-since <duration|time|last>`, `--include <pattern>`, `--exclude <pattern>` (both repeatable), `--max-size <size>`, `--stdin <name>` (push standard input as that file: `journalctl -u app | mysync push logs --stdin journal.txt`), `--host <name>`, `--create`, `--no-compress` (with `--create`), `--no-info`, `-n, --dry-run`, `--force`. See [Collecting from servers](collecting-from-servers.md).

Options for `pull`: `--to <folder>`, `--latest`, `--host <name>` (repeatable, with `--latest`), `--overwrite`, `-n, --dry-run`. See [Getting the data back](collecting-from-servers.md#getting-the-data-back) and [Just a copy](just-a-copy.md).

Options for `gc`:

- `-n, --dry-run`: list what would be deleted, without deleting it.
- `--keep-revisions 20`: keep everything the newest 20 revisions use.
- `--grace-hours 24`: never delete anything uploaded in the last 24 hours.

Every command also takes:

- `--json`: one JSON document on stdout.
- `--verbose` / `--quiet`: more or less logging, on stderr.
- `--parallel <n>`: concurrent transfers for this run.

---

← [Quick start](quick-start.md) · [Contents](../README.md#contents) · [Names](names.md) →
