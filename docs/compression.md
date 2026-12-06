[mysync](../README.md) › [Contents](../README.md#contents) › Compression

# Compression

New shares store their files compressed, so large text files (logs, CSV, SQL scripts, JSON) move to and from servers faster. You don't have to ask for it, and you only ever see your real files: every machine decompresses as it downloads.

```bash
mysync init --name app-logs              # a new share: compressed from the start
mysync sync
#   ↑ 214 files 1.3 GB (sent 142 MB)  ↓ 0 files 0 B  ✗ 0 deleted

mysync init --name raw-data --no-compress   # opt out: files are stored as they are
mysync push app-logs /var/log/app --create --no-compress   # the same, from a server (see Collecting from servers)

mysync compression                       # show the setting (also in mysync info)
mysync compression off                   # stop compressing what is uploaded from now on
mysync compression on                    # an existing share made before 0.17, in its folder
```

- **It's a setting of the share,** recorded in the share itself, so every machine applies it and no one has to remember a flag. It is on for every new share; `--no-compress` on `init` or `push --create` makes one with it off, and `mysync compression off` turns it off later.
- **Some files are stored as they are anyway:** files under 512 bytes; types that are already compressed (`zip`, `gz`, `7z` and other archives, images such as `jpg` and `png`, audio and video, `docx`/`xlsx`/`pptx`, `pdf`, fonts); and anything that a quick test shows doesn't shrink by at least 10%.
- **Existing shares stay as they were.** A share made before 0.17 (or with `--no-compress`) keeps compression off until someone runs `mysync compression on`; `mysync info` and `mysync compression` show how. Nothing is migrated.
- **It applies to files uploaded from then on.** Files already stored stay as they are; turning it on or off never re-uploads or rewrites anything.
- **`push` into a share that exists** always follows the share's setting. Asking for the other one (`--no-compress` on a compressed share, or the old `--compress` on an uncompressed one) changes nothing and warns, pointing to `mysync compression off|on --share <name>`.
- **`--compress` is no longer needed.** It is still accepted on `init` and `push`, so older scripts keep working, and only adds a warning.
- **Every machine needs a mysync that supports it** (0.7.5 or later). An older one refuses a compressed share with "upgrade mysync" rather than misreading it. This stays true after `compression off`, because some files may still be stored compressed.
- **It costs CPU on the uploading machine.** `MYSYNC_COMPRESSION_LEVEL=optimal` compresses harder, at more CPU. Downloads cost little.
- **Publishing works the same:** published files are served compressed and every browser, `curl` and PowerShell gets the original bytes; the checksums are of the real files.
- The summary says how much was actually sent: `↑ 12 files 1.3 GB (sent 142 MB)`.

---

← [Names](names.md) · [Contents](../README.md#contents) · [Conflicts](conflicts.md) →
