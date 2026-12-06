[mysync](../README.md) › [Contents](../README.md#contents) › Updating

# Updating

```bash
mysync update --check            # is there a newer release? Downloads nothing
mysync update                    # install the latest release
mysync update --version 0.4.0    # install exactly this release, newer or older, e.g. to keep a team on one version
mysync update --prerelease       # let "latest" include prereleases
```

```text
$ mysync update --check
mysync 0.4.0 is up to date (from GitHub usman-jamil/mysync)
```

- **Checked before anything is replaced.** `update` makes the same checks as the install script: the signature on `SHA256SUMS.txt`, the archive's checksum, then the new binary's `--version` and `self-check`. Only then does it swap the binary in. If anything fails, the installed mysync stays exactly as it was. mysync only accepts its own release key; no setting or environment variable can make it trust another.
- **Takes effect from the next command.**
  - macOS and Linux: the new file replaces the old one in place.
  - Windows: a running `.exe` can't be overwritten. The old one is renamed aside (`mysync.exe.old-…`) and deleted the next time mysync starts.
- **Latest never goes backwards.** `mysync update` only moves to a newer release. Going back needs an explicit `--version`.
- **Update machines together on significant changes.** When the first or second number changes (0.3 → 0.4), `update` says so. Read the release notes and update every machine that shares folders together.
- **Never automatic.** mysync contacts GitHub only when you run `mysync update`. There are no background checks and no "new version" hints.
- **Permissions.** For a binary in a folder you can't write (such as `/usr/local/bin`), `update` stops before downloading anything (exit code `4`). Run `sudo mysync update`, or reinstall into `~/.local/bin` with the install script.
- **A development build** (`dotnet run`) can't update itself (exit code `4`).
- **Rate limits.** If GitHub rate-limits you, set `GITHUB_TOKEN`. It's sent only to `api.github.com` and never printed.
- **Machines without internet access.** `MYSYNC_UPDATE_SOURCE=/path/to/releases` updates from a local folder laid out like the GitHub releases (`mysync-0.4.0/<the release's files>`). The same signature checks apply, so a mirror can't serve a binary of its own.
- **Scripts.** Add `--json` for one result document: `status` is `up-to-date`, `available` or `updated`, plus `currentVersion`, `targetVersion` and `exitCode`. An unknown version exits `8`.

---

← [Install](install.md) · [Contents](../README.md#contents) · [Configure](configure.md) →
