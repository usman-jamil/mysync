[mysync](../README.md) › [Contents](../README.md#contents) › Conflicts

# Conflicts

If both machines changed the same file since they last agreed, mysync applies neither change:

- your file stays as it is;
- the share keeps its version;
- the conflict is reported at the end of the run, in `mysync conflicts`, and in `.mysynctool.log`.

The rest of the sync goes ahead, and the run exits with code 3. Only the machine that syncs second sees the conflict, because it's the one whose change was held back.

To decide, look first, then choose: `mysync conflicts` → `mysync diff` → `mysync resolve`.

```text
$ mysync diff reports/q3.csv
reports/q3.csv  modify/modify  local 51.0 KB (you, 08:55)  ·  remote 50.9 KB (ali@SERVER01, rev 18, 07:12)
--- local/reports/q3.csv
+++ remote/reports/q3.csv
@@ -10,7 +10,7 @@
 north,q3,1200
-south,q3,980
+south,q3,1010
 east,q3,1430
Keep yours:    mysync resolve reports/q3.csv --keep local
Keep theirs:   mysync resolve reports/q3.csv --keep remote
Or edit the file to combine both, then keep yours.
```

```bash
mysync conflicts                                # what's open, with a diff command per path
mysync diff                                     # every open conflict, local against the share's version
mysync diff reports/q3.csv --base               # what each side changed since you last agreed
mysync resolve reports/q3.csv --keep local      # upload my version
mysync resolve reports/q3.csv --keep remote     # take the share's version
mysync resolve --all --keep remote              # every open conflict at once
```

- **Want both changes?** Edit your file so it holds both, then `--keep local`.
- **Prefer your own merge tool?** Save the share's version outside the folder (never inside it, or it would sync): `mysync diff reports/q3.csv --print remote > /tmp/q3.remote.csv`. `--print local` and `--print base` work too.
- **`diff` changes nothing.** It works while a sync runs, needs storage access for the share's versions, and exits 0 whether or not there are differences (scripts use `--json`).
- **Options:** `--base`; `-U, --context <n>` lines of context (default 3); `--stat` one line per path; `--print local|remote|base` (one path, nothing else on stdout).
- **A path that isn't in conflict** is compared with the share's current version: what someone else changed, or what your next sync would upload.
- **What you'll see:** binary files (and anything that isn't UTF-8 or UTF-16 with a BOM) as one line with sizes and hashes; "Only line endings differ (local: CRLF, remote: LF)" instead of a diff of every line; the executable bit when only that changed; files over 8 MiB (or 200,000 lines) as "too large", with the `--print` hint. Piped into a file, the output is a patch `git apply` accepts.

`resolve` touches only the paths you name. If the share's version changed again since the conflict was recorded, it stays a conflict rather than being overwritten. A conflict also clears on its own at the next sync in two cases:
- you make both sides identical;
- you put your file back as it was, and the share's version then downloads.

---

← [Compression](compression.md) · [Contents](../README.md#contents) · [Notes](notes.md) →
