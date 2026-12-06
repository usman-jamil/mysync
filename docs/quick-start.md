[mysync](../README.md) › [Contents](../README.md#contents) › Quick start

# Quick start

```bash
# Machine A, in the folder you want to share
cd ~/projects/report
mysync init --name q3-report         # without --name, the share is named after the folder (report)
#   Created share q3-report (0b6f3c1e-8f0a-4c43-9d3e-5a1f2b7c9e10). Nothing is uploaded yet.
#   Upload with:    mysync sync (142 files, 38.2 MB)
#   Share it with:  mysync clone q3-report
mysync sync
#   ↑ 142 files 38.2 MB (sent 21.7 MB)  ↓ 0 files 0 B  ✗ 0 deleted
#   Synced (committed revision 2)

# Machine B: a new folder is created for the share
mysync clone q3-report
#   Cloned share q3-report (0b6f3c1e-…) into ./q3-report (revision 2)
#   Next:  cd q3-report
cd q3-report

# From then on, on either machine, inside the folder
mysync sync
```

Like git, a folder starts working with a share in exactly one of two ways: **`mysync init`** makes it a new share, **`mysync clone`** gets an existing one. `mysync sync` (and `status`, `tui`, …) then only run in such a folder; elsewhere they say to run one of the two.

Each `mysync sync` uploads what changed here and downloads what changed there. It runs only when you run it; there is no background process.

---

← [Configure](configure.md) · [Contents](../README.md#contents) · [Commands](commands.md) →
