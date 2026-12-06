[mysync](../README.md) › [Contents](../README.md#contents) › What mysync keeps in the folder

# What mysync keeps in the folder

| Path | |
| --- | --- |
| `.mysynctool` | The folder's state: which share, the last agreed version of every file, open conflicts. Don't edit or delete it. |
| `.mysynctool.lock` | Held while a command runs, so two mysync runs in one folder can't collide. |
| `.mysynctool.tmp/` | Downloads in progress, moved into place only once complete. |
| `.mysynctool.log` | Every conflict detected and resolved. Rotated at 5 MB. |

None of these is synced, and none contains credentials.

---

← [Scripting: `--json` and exit codes](scripting.md) · [Contents](../README.md#contents) · [Platform notes](platform-notes.md) →
