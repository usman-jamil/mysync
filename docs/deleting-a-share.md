[mysync](../README.md) › [Contents](../README.md#contents) › Deleting a share

# Deleting a share

When the work is done, for example to remove sensitive data from the storage account:

```bash
mysync delete --yes                    # in the share's folder
mysync delete <shareId> --yes          # or from anywhere
```

- **Everything is removed from storage:** every stored file and the share's history, its [notes](notes.md) and [key/value pairs](key-value-pairs.md), and every [publication](publishing.md) of it first. What stays is a small marker saying who deleted the share and when.
- **Publications need the publishing settings.** If the share has publications, set `MYSYNC_PUBLISH_CONNECTION_STRING` and `MYSYNC_PUBLISH_BASE_URL` first, or `delete` stops (exit code 2) before changing anything: otherwise the public copies would be left with no record of them.
- **Other machines are told.** Their next `sync` (or `status`, `info`, `resolve`, `gc`) stops with "Share … was deleted by … on …" and exit code 8. **Their files are left alone**: whoever has a copy decides what to do with it. Running `mysync delete --yes` in such a folder removes its `.mysynctool`, making it an ordinary folder again.
- **This folder keeps its files.** Its `.mysynctool` and `.mysynctool.log` are removed, so it's an ordinary folder again.
- **Interrupted?** Run it again: it finishes the job.
- `--yes` is required: deleting can't be undone, and mysync never asks.
- **Soft delete and blob versioning:** if the storage account has either turned on (or the S3 bucket has versioning), deleted data is kept until its retention period ends, old values of key/value pairs included. `mysync delete` warns when it finds such copies. Purge them in Azure, or turn those features off, if the data must be gone immediately. Clients older than 0.3 can't read the marker and stop with "upgrade mysync"; they don't delete anything either.

---

← [Key/value pairs](key-value-pairs.md) · [Contents](../README.md#contents) · [Ignoring files](ignoring-files.md) →
