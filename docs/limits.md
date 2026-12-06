[mysync](../README.md) › [Contents](../README.md#contents) › Limits (v1)

# Limits (v1)

- **Whole shares only.** There's no partial or selective sync; use `.mysyncignore`.
- **No delta transfer.** A changed file is uploaded again in full.
- **No per-user access control.** Anyone with the connection string (or the S3 credentials) reaches every share in the account or bucket.
- **`gc` safety:** run it when no one else is syncing. A sync that starts at the same moment can reuse a stored file that `gc` is about to delete.
- **Interrupted first uploads:** if the first `mysync sync` after `init` is interrupted, the files it had uploaded stay in the share without being part of any revision; the next `sync` reuses them, and `gc` removes any that are no longer needed.

---

← [Platform notes](platform-notes.md) · [Contents](../README.md#contents) · [Develop](develop.md) →
