[mysync](../README.md) › [Contents](../README.md#contents) › Notes

# Notes

Notes are short messages on a share that everyone using it can read: "deployed 1.4 to staging", "web01's disk is nearly full", "don't touch config/ until Friday". They live beside the share's files, not in them: adding or deleting one makes no new revision, and `sync`, `status` and `clone` never see them.

```bash
mysync notes add "Deployed 1.4 to staging"         # in the share's folder
mysync notes                                       # the newest 20, newest first
#   7c1e9a42  usman@DEV-LAPTOP  2 minutes ago  Deployed 1.4 to staging
#   0b3f55d0  ali@SERVER01      3 hours ago    Rollback plan:
mysync notes show 0b3f                             # one note in full (its short ID, or at least 4 digits of it)
mysync notes delete 0b3f55d0                       # gone for everyone, at once
```

| Command | What it does |
| --- | --- |
| `mysync notes [--limit <n>] [--all]` | The newest notes (20 unless `--limit`; `--all` for every one): short ID, author, age and first line. |
| `mysync notes add [<text>]` | Add a note: the text as an argument, piped in (or `-`), or `--file <path>`. |
| `mysync notes show <id>` | One note in full. When its output goes to a file or a pipe, only the text. |
| `mysync notes delete <id>` | Delete a note for everyone. There is no undo. |

**Longer notes:** pipe them in, or use `--file`. Line endings become `\n`, and blank lines at the start and white space at the end are dropped.

```bash
# bash, zsh
printf 'Rollback plan:\n  1. stop web01\n  2. restore the backup\n' | mysync notes add
mysync notes add --file rollback.txt
```

```powershell
# PowerShell (in Windows PowerShell 5.1, first: $OutputEncoding = [Text.UTF8Encoding]::new())
"Rollback plan:`n  1. stop web01" | mysync notes add
mysync notes add --file rollback.txt
```

```bat
:: cmd
type rollback.txt | mysync notes add
```

**From anywhere:** every `notes` command takes `--share <name|id>`, so a server that never cloned the share can leave a note: `mysync notes add "web01 patched" --share app-config`.

**Limits and what to expect:**

- At most 16 KiB of text. Text only: no control characters (other than line breaks and tabs), no files.
- Notes can't be edited, only deleted and added again.
- **Nobody is notified.** People see a note when they look: `mysync notes`, `mysync info`, or the header of `mysync tui`.
- Times come from the clock of the machine that wrote the note, so notes from a machine whose clock is off are out of order.
- Anyone with the storage credentials can read, add and delete every note.

---

← [Conflicts](conflicts.md) · [Contents](../README.md#contents) · [Key/value pairs](key-value-pairs.md) →
