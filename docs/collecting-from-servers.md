[mysync](../README.md) › [Contents](../README.md#contents) › Collecting from servers

# Collecting from servers

`mysync push` uploads files into a share **one way**: it only adds, into a folder of its own, and never downloads, deletes or raises a conflict. It keeps nothing on the server: no `.mysynctool`, no lock, no log. It's made for collecting logs and data from servers, and it ends by printing the command that fetches exactly what it pushed, to paste on your laptop.

```text
$ mysync push incident-logs /var/log/app /etc/app/config.yml
Pushed 214 files (1.3 GB; 187 uploaded, 27 already stored, sent 142 MB) to incident-logs
  folder:  web01/20261121-051207Z/
  revision 42
Get them with:  mysync pull incident-logs web01/20261121-051207Z
```

Every push lands in a new folder, `<host>/<UTC time>/`:

```text
incident-logs/
├── notes.md                         # synced as usual
├── web01/
│   ├── 20261121-051207Z/            # one push
│   │   ├── app/…                    # /var/log/app keeps its name
│   │   ├── config.yml
│   │   └── _mysync-push.json        # where it came from: host, user, OS, sources, counts, skipped files
│   └── 20261121-061207Z/            # the next one
└── db01/
    └── 20261121-051210Z/
```

- **What gets pushed:** with no paths, the contents of the current folder; a file keeps its name, and a folder keeps its own name (`/var/log/app` → `app/…`). Everything is pushed except mysync's own files and OS clutter (`.DS_Store`, `Thumbs.db`, …). A `.mysyncignore` or `.gitignore` in a pushed folder is not applied: it's pushed like any other file.
- **The host:** the machine's name, or `--host <name>`. Two pushes in the same second get `…-2`, `…-3`.
- **Many servers at once:** each writes its own folder, so twenty servers can push to one share at the same moment.
- **Getting the files:** paste the printed `mysync pull` command on the laptop, in any folder: it downloads that one push folder and nothing else, with no clone needed ([Getting the data back](#getting-the-data-back)). People who keep a clone of the share get every pushed folder with `mysync sync` (or a first `mysync clone incident-logs`); there the pushed folders are ordinary synced files: edit or delete them and sync as usual.
- **The printed command works on any OS:** the folder is written with `/`, and put in double quotes when it has anything but letters, digits, `.`, `_`, `/` and `-` (a `--host` with a space). A host name with `"`, `$`, `` ` ``, `%` or `!` in it can't be written safely for every shell: then no command is printed, only `Get them with mysync pull <share> and the folder above.` With `--json`, the command is `pullCommand`.
- **A new share:** `--create` creates the share (by name) if it doesn't exist yet, with [compression](compression.md) on like every new share (good for logs); add `--no-compress` to create it with compression off. For a share that already exists, the option changes nothing: the share's own setting applies, and asking for the other one warns and points to `mysync compression on|off --share <name>`. The old `--compress` is still accepted and only warns.
- **A command's output:** `--stdin <name>` pushes what you pipe in as one file ([Sending a command's output](#sending-a-commands-output)).
- **Trying it first:** `-n, --dry-run` reads the files and shows the target folder and what would be uploaded, without changing anything.
- **Refused:** pushing a folder that already syncs with that share (use `mysync sync` there), and the home folder or a drive root without `--force`.
- Files that can't be read (locked, removed meanwhile, symlinks) are skipped and listed; the rest is pushed and the exit code is 9.

## One-time transfers

To hand some files from a server to your laptop once, make a share just for it: `--create` on the server, then paste the two printed commands on the laptop.

```text
$ mysync push drop-4471 /var/log/app --create
Created share drop-4471 and pushed 214 files (1.3 GB; 214 uploaded, 0 already stored, sent 142 MB)
  folder:  web01/20261121-051207Z/
  revision 2
Get them with:   mysync pull drop-4471
Then remove it:  mysync delete drop-4471 --yes
```

```text
$ mysync pull drop-4471
Pulled 214 files (1.3 GB) from drop-4471, revision 2
  into:  ./
$ mysync delete drop-4471 --yes
```

- The share holds only this push, so `mysync pull <share>` takes all of it (into `./web01/20261121-051207Z/`).
- The name must be free: if a share with that name already exists, the push goes into it, and only the usual `mysync pull <share> <folder>` line is printed. A delete line is printed only for a share this push created.
- `mysync delete` removes the share **for everyone** who has it, with its name and stored files; what you pulled stays on your disk. Pick a name nobody else uses (`drop-<something random>`).
- `--json` carries both commands: `pullCommand` and `deleteCommand` (`null` unless this push created the share).

## Choosing which files

Four options narrow a push down. A file is pushed only if it passes every one given; with none, everything is pushed.

| Option | Pushes | Example |
| --- | --- | --- |
| `--updated-since <duration\|time\|last>` | files modified at or after a moment: a duration back from now (`30m`, `2h`, `1d`, `1w`), a time (`2026-11-23T04:00:00Z`; without an offset it's local time, a date alone is local midnight), or `last`: since this host's previous push to the share | `mysync push app-logs /var/log/app --updated-since 1d` |
| `--include <pattern>` | only files matching one of these patterns | `mysync push app-logs /var/log/app --include '*.log'` |
| `--exclude <pattern>` | everything except files matching one of these; wins over `--include` | `mysync push app-logs /var/log/app --exclude '*.gz' --exclude 'archive/'` |
| `--max-size <size>` | files no larger than this (`500MB`, `1.5GB`, `64K`; 1 KB = 1024 B) | `mysync push app-logs /var/log/app --max-size 500MB` |

```text
$ mysync push app-logs /var/log/app --updated-since last --exclude '*.gz' --max-size 500MB
Pushed 12 files (84.1 MB; 3 uploaded, 9 already stored, sent 9.3 MB) to app-logs
  folder:  web01/20261123-004512Z/
  changed since 2026-11-22 23:45 UTC · 203 files left out by filters (188 not changed, 14 excluded, 1 too large)
```

- Patterns are written as in `.mysyncignore` (gitignore syntax: `*.log` at any depth, `logs/` for a folder and everything in it, `/top.txt` at the top) and matched against the path the file gets **in the push folder**: for `mysync push app-logs /var/log/app` that's `app/server.log`. They're case-sensitive on every OS. Quote them, so the shell doesn't expand them. A pattern can't start with `!`: use `--include` or `--exclude` instead.
- `last` reads the start time from the name of this host's newest push folder in the share (`web01/20261123-004512Z/`), so nothing is stored on the server and other machines' clocks don't matter. With `--host`, it's that host folder's history. The first time, there's no earlier push and everything is pushed.
- Files the filters leave out aren't read at all and aren't "skipped": they don't change the exit code. A file you named on the command line that a filter leaves out gets a warning.
- With a filter, empty folders aren't pushed. If everything is filtered out, nothing is committed: `Nothing to push (203 files left out by filters).`
- `-n, --dry-run` shows the cutoff, the counts and the files that would go.

Scheduling it, e.g. hourly with cron, pushing only what changed since the last run:

```bash
0 * * * *  cd /var/log && AZURE_STORAGE_CONNECTION_STRING=… /usr/local/bin/mysync push incident-logs app --updated-since last --json >> /var/log/mysync-push.json 2>&1
```

or with Windows Task Scheduler: `mysync.exe push incident-logs C:\ProgramData\App\logs --updated-since last --json`.

Good to know:

- A push needs the same storage credentials as any other command, so a server that can push can also read the share.
- Every push adds entries to the share's manifest, so a share that collects for months grows. Remove old runs by deleting their folders in a clone and syncing, then `mysync gc`.
- A file that's being written is captured as it was when it was read: a growing log is pushed up to the length it had when mysync opened it.
- `--updated-since` goes by each file's modified time, so a file copied in with its old date kept is left out.
- A changed file is pushed whole: a log that grew is uploaded in full again, into the new folder.
- A filtered push folder holds only part of the source (its `_mysync-push.json` says which filters were used), and files deleted on the server aren't recorded anywhere.
- Pushing into a share that people sync puts the pushed folders on every one of their machines, and the share's `.mysyncignore` and `.gitignore` decide what they download (push warns when it matches pushed files). For collecting from servers, a share of its own is usually better.

## Sending a command's output

`--stdin <name>` pushes what a command writes, without a temporary file of your own: mysync reads its standard input to the end and pushes it as one file, `<name>`, in the push folder.

```text
$ journalctl -u app --since today | mysync push incident-logs --stdin journal.txt
Pushed 1 file (18.4 MB; 1 uploaded, 0 already stored, sent 2.1 MB) to incident-logs
  folder:  web01/20261208-093012Z/
  from standard input: journal.txt (18.4 MB)
  revision 43
Get them with:  mysync pull incident-logs web01/20261208-093012Z
```

The blocks below use `./collect` for the command whose output you want: `journalctl -u app`, `docker logs web`, `kubectl describe pod web-0`, a script of your own. Each block is complete for its shell, and every line in them is run by mysync's tests, as written, through that shell.

**sh, bash and zsh** (Linux, macOS):

```sh
# The output only
./collect | mysync push incident-logs --stdin run.log

# Output and errors together, in the order they were written
./collect 2>&1 | mysync push incident-logs --stdin run.log

# With a folder: one push folder, one revision
./collect 2>&1 | mysync push incident-logs --stdin run.log logs
```

A pipeline's exit code is its last command's, mysync's. To get `collect`'s, in bash and zsh:

```bash
set -o pipefail
./collect | mysync push incident-logs --stdin run.log
echo "exit code: $?"
```

(`pipefail` gives the last failing command's code; `${PIPESTATUS[0]}` in bash and `$pipestatus[1]` in zsh give `collect`'s alone.) Plain `sh` has neither, so write it down on the way:

```sh
{ ./collect; echo "$?" > collect.status; } | mysync push incident-logs --stdin run.log
echo "collect exited $(cat collect.status)"
```

Or in two steps, with output and errors in separate files:

```sh
./collect > run.log 2> errors.log
echo "collect exited $?"
mysync push incident-logs run.log errors.log
```

**PowerShell 7** (Windows, Linux, macOS; 7.4 or later, which passes bytes between programs unchanged):

```powershell
# The output only
./collect | mysync push incident-logs --stdin run.log

# With a folder
./collect | mysync push incident-logs --stdin run.log logs

# mysync's exit code (the pipeline's last command)
./collect | mysync push incident-logs --stdin run.log
"mysync exited $LASTEXITCODE"
```

`2>&1` in PowerShell turns both streams into lines of text: `./collect 2>&1 | mysync push incident-logs --stdin run.log` works, but empty lines and `\r` can change and the two streams may not keep their order. To keep the bytes, let a shell that doesn't do that merge them:

```powershell
# Linux, macOS
sh -c './collect 2>&1' | mysync push incident-logs --stdin run.log

# Windows
cmd /c "collect 2>&1" | mysync push incident-logs --stdin run.log
```

`collect`'s own exit code isn't kept by a pipeline in PowerShell; in two steps:

```powershell
./collect > run.log 2> errors.log
"collect exited $LASTEXITCODE"
mysync push incident-logs run.log errors.log
```

**Windows PowerShell 5.1** (the `powershell.exe` that comes with Windows) re-encodes everything a pipe or `>` carries: it decodes the output as text, writes it back out in its own encoding (`?` for every character outside ASCII by default, UTF-16 for `>`) and ends every line with CRLF. So `./collect | mysync push incident-logs --stdin run.log` pushes text, not the bytes `collect` wrote. These lines are safe there, because the pipe or the redirect happens in `cmd`:

```powershell
# In two steps
cmd /c "collect > run.log 2>&1"
mysync push incident-logs run.log

# Or the whole pipeline in cmd
cmd /c "collect 2>&1 | mysync push incident-logs --stdin run.log"
```

**cmd.exe:**

```bat
rem The output only
collect | mysync push incident-logs --stdin run.log

rem Output and errors together
collect 2>&1 | mysync push incident-logs --stdin run.log

rem With a folder
collect 2>&1 | mysync push incident-logs --stdin run.log logs

rem mysync's exit code (cmd has no way to get collect's from a pipeline)
collect | mysync push incident-logs --stdin run.log
echo mysync exited %ERRORLEVEL%

rem collect's exit code, in two steps
collect > run.log 2> errors.log
echo collect exited %ERRORLEVEL%
mysync push incident-logs run.log errors.log
```

Good to know:

- **The bytes are stored exactly:** no decoding, no line-ending change, nothing trimmed. What changes them is the shell in between (PowerShell's `2>&1`, Windows PowerShell 5.1's pipes), never mysync.
- **The name** is a path in the push folder: `run.log`, or `out/run.log` with folders. It can't leave the folder (`..`, an absolute path), be `_mysync-push.json` or one of mysync's own names, or collide with a file or folder the same push takes from disk (`--stdin logs/app.log logs` is refused before anything is uploaded). `--stdin` is given once: standard input is one stream.
- **With `--stdin` and no paths, only that file is pushed**, never the current folder. Add paths to push files and folders with it.
- **Filters don't apply to it:** `--updated-since`, `--include`, `--exclude` and `--max-size` choose among files on disk; the output you piped in is always pushed.
- **It's kept in the temp folder until it's uploaded** (`TMPDIR`, `TEMP` on Windows), because a file's name in the share is the hash of its whole content: that much free space is needed there, and there's no size limit beyond it. The temp file is readable by you only and removed afterwards, also after a failure or Ctrl+C. A full temp disk stops the push with a message naming the folder, and nothing is committed.
- **Empty input** pushes an empty file, with a warning (a command that printed nothing is still a result).
- **A terminal is not input:** `mysync push incident-logs --stdin run.log` with nothing piped in fails at once (exit 2) and never waits for typing.
- **The command on the left has no terminal:** many tools then drop colours (good for a log) and buffer their output, so it arrives in chunks rather than line by line; that changes nothing in what's pushed.
- `-n, --dry-run` reads the input to its end and shows its name and size, uploading nothing. `--json` has `stdin` (`name`, `bytes`), and the push record `_mysync-push.json` lists `standard input` among the sources with its name and size. The file's modified time is when the input ended.

**Two steps are better** when you're in Windows PowerShell 5.1, when the output is very large and the temp disk is small (write it where there's room, then push that file), or when you want output and errors in separate files: redirect to files, then `mysync push incident-logs run.log errors.log`.

## Getting the data back

`mysync pull` downloads from a share without syncing: nothing is uploaded, the share isn't changed, and no `.mysynctool` is written. It's the other half of `push`, and every push prints the `mysync pull` command for what it just pushed.

```text
$ mysync pull app-logs --latest
Pulled 31 files (212 MB) from app-logs, revision 57 (the newest push of 3 hosts)
  into:  ./web01/20261123-004512Z/, ./web02/20261123-004630Z/, ./db01/20261123-003015Z/

$ mysync pull app-logs web01/20261123-004512Z --to ~/incident
Pulled 12 files (84.1 MB) from app-logs, revision 57
  into:  /home/usman/incident/20261123-004512Z/
```

- **`--latest`** takes the newest pushed folder of each host, kept under its host's name; `--host web01` (repeatable) narrows it to those hosts.
- **A folder or file of the share** lands under its own name: `web01/20261123-004512Z` → `./20261123-004512Z/`, `config/app.yml` → `./app.yml`. With no path, the whole share's contents land in the folder.
- **`--to <folder>`** puts it somewhere else (created if needed); the default is the current folder.
- **Nothing local is replaced without asking:** a file that's already there with the same content is left alone (so running the same pull again after an interruption only downloads what's missing); a file with different content stops the whole pull, before anything is downloaded, unless you pass `--overwrite`. Files the pull doesn't write are never touched.
- **Everything comes from one revision**, even if someone syncs or pushes meanwhile. The share's `.mysyncignore` isn't applied: you get exactly what you asked for.
- **Refused:** pulling into a folder that syncs with the same share (use `mysync sync` there; the pulled files would be uploaded again as new files).
- `-n, --dry-run` shows what would be downloaded and writes nothing.

---

← [The browser interface (`mysync web`)](web.md) · [Contents](../README.md#contents) · [Just a copy](just-a-copy.md) →
