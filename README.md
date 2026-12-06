# mysync

[![Release](https://img.shields.io/github/v/release/usman-jamil/mysync?display_name=release&label=release)](https://github.com/usman-jamil/mysync/releases/latest)
[![CI](https://github.com/usman-jamil/mysync/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/usman-jamil/mysync/actions/workflows/ci.yml)
[![Release build](https://github.com/usman-jamil/mysync/actions/workflows/release-mysync.yml/badge.svg)](https://github.com/usman-jamil/mysync/actions/workflows/release-mysync.yml)
[![.NET 10](https://img.shields.io/badge/.NET-10-512BD4)](https://dotnet.microsoft.com/)
[![Platforms](https://img.shields.io/badge/platforms-Windows%20%7C%20macOS%20%7C%20Linux-informational)](#install)

```text
   _ __ ___   _   _  ___  _   _  _ __    ___
  | '_ ` _ \ | | | |/ __|| | | || '_ \  / __|
  | | | | | || |_| |\__ \| |_| || | | || (__
  |_| |_| |_| \__, ||___/ \__, ||_| |_| \___|
              |___/       |___/

    laptop                                                        server
   ~/report                                                      ~/report
      │               ┌──────────────────────────────┐               │
      │  mysync sync  │ Azure container or S3 bucket │  mysync sync  │
      ├── local ↑ ───▶│ shares/<id>/manifest.json    │◀─── local ↑ ──┤
      │◀─ remote ↓ ───┤ shares/<id>/objects/ab/…     ├─── remote ↓ ─▶│
      │               └──────────────────────────────┘               │

         no server · hash-based · conflicts are never overwritten
```

Sync folders between machines through an Azure Blob Storage container or an AWS S3 bucket. There is
no server: shared state lives in the container or bucket, and each folder's own state lives in a
`.mysynctool` file inside it.

```text
mysync init                    # in a folder called next-wave: make it a new, empty share named next-wave
mysync sync                    # upload the folder; from then on, two-way sync
mysync clone next-wave         # on another machine: clone it into a new folder, ./next-wave
```

- **Two-way and hash-based.** Changes are found by SHA-256, not timestamps. An executable-bit change syncs too.
- **Content-addressed storage.** Files are stored by hash, so identical files are stored once and renames cost nothing.
- **Never silently overwrites.** When both machines changed the same file, neither change is applied. mysync reports the conflict and waits for you to decide.
- **Notes and key/value pairs** on each share, for what the team needs beside the files: "deployed to staging", a database password. See [Notes](#notes) and [Key/value pairs](#keyvalue-pairs).
- **One self-contained binary** for Windows, macOS and Linux (x64 and arm64). Credentials come from environment variables only, and mysync never prompts for them.

> [!IMPORTANT]
> **Setting up storage for the first time?** Follow a step-by-step guide that creates everything from scratch, with least-privilege credentials:
>
> - **[Azure Blob Storage setup](docs/azure.md)**: the shares account, the publishing account, connection strings or SAS, and a check that it all works.
> - **[AWS S3 setup](docs/aws.md)**: the buckets, an IAM user limited to them, and the same checks. Then see [Using AWS S3](#using-aws-s3).

## Install

**macOS and Linux:**

```bash
curl -fsSL https://raw.githubusercontent.com/usman-jamil/mysync/main/install.sh | sh
```

**Windows (PowerShell):**

```powershell
irm https://raw.githubusercontent.com/usman-jamil/mysync/main/install.ps1 | iex
```

Then open a new terminal and check it:

```bash
mysync --version      # e.g. 0.4.0
mysync self-check     # checks this binary works on this machine
```

### What the install script does

1. Picks the build for your system and processor: macOS, Linux (glibc or musl/Alpine) or Windows, on x64 or arm64.
2. Downloads the release's `SHA256SUMS.txt` and checks it is **signed with the mysync release key**, which is written into the script. A release that isn't signed, or is signed with another key, is refused.
3. Downloads the archive and checks it against the signed checksum.
4. Runs the new binary's `--version` and `self-check`.
5. Only then installs it, into a folder that needs no `sudo` or administrator rights:
   - macOS and Linux: `~/.local/bin/mysync`. If that folder isn't on your `PATH`, the script prints the line to add to `~/.zshrc` or `~/.bashrc`.
   - Windows: `%LOCALAPPDATA%\Programs\mysync\mysync.exe`, added to your user `PATH`.

If any check fails, nothing is installed and the script says why. The binary isn't quarantined (macOS) or flagged by SmartScreen (Windows), because it wasn't downloaded by a browser.

**Requirements:**
- **macOS and Linux:** `curl`, `tar`, `openssl`, and `sha256sum` or `shasum`. These are present by default on macOS and most Linux distributions.
- **Alpine:** run `apk add curl openssl libstdc++ libgcc` first.
- **Windows:** Windows PowerShell 5.1 or PowerShell 7. Nothing else.

### Install options

| Variable | Default | Meaning |
| --- | --- | --- |
| `MYSYNC_VERSION` | the latest release | Install this release instead, e.g. `0.4.0`. |
| `MYSYNC_INSTALL_DIR` | `~/.local/bin`, or `%LOCALAPPDATA%\Programs\mysync` on Windows | Install into this folder. |
| `GITHUB_TOKEN` | | Only needed if GitHub rate-limits you. |

Variables go to the shell that runs the script:

```bash
curl -fsSL https://raw.githubusercontent.com/usman-jamil/mysync/main/install.sh | MYSYNC_VERSION=0.4.0 sh
```

```powershell
$env:MYSYNC_VERSION = '0.4.0'; irm https://raw.githubusercontent.com/usman-jamil/mysync/main/install.ps1 | iex
```

**Read the script first?** Download it, look, then run it:

```bash
curl -fsSLO https://raw.githubusercontent.com/usman-jamil/mysync/main/install.sh && less install.sh && sh install.sh
```

0.4.0 is the first signed release, so the scripts (and `mysync update`) can't install 0.3.0 or earlier.

### Coming from 0.3.0 or earlier

Those versions have no `update` command. Run the install script once on each machine; from then on, use `mysync update`.

If you had put mysync in `/usr/local/bin` by hand, either delete that copy (`sudo rm /usr/local/bin/mysync`) or make sure `~/.local/bin` comes first on your `PATH`. Otherwise the old copy keeps running. `command -v mysync` shows which one runs.

### Install by hand

Download these from the [latest release](https://github.com/usman-jamil/mysync/releases/latest): the archive for your platform, `SHA256SUMS.txt` and `SHA256SUMS.txt.sig`.

| Platform | Archive |
| --- | --- |
| macOS (Apple silicon / Intel) | `mysync-<version>-osx-arm64.tar.gz` / `osx-x64` |
| Linux (x64 / arm64, glibc) | `mysync-<version>-linux-x64.tar.gz` / `linux-arm64` |
| Linux (x64, musl / Alpine) | `mysync-<version>-linux-musl-x64.tar.gz` |
| Windows (x64 / arm64) | `mysync-<version>-win-x64.zip` / `win-arm64` |

Check the signature and the checksum, then install:

```bash
curl -fsSLO https://raw.githubusercontent.com/usman-jamil/mysync/main/tools/release/mysync-release-signing.pub.pem
openssl dgst -sha256 -verify mysync-release-signing.pub.pem -signature SHA256SUMS.txt.sig SHA256SUMS.txt   # "Verified OK"
sha256sum -c --ignore-missing SHA256SUMS.txt          # Linux
shasum -a 256 -c --ignore-missing SHA256SUMS.txt      # macOS
tar -xzf mysync-<version>-<platform>.tar.gz && mkdir -p ~/.local/bin && mv mysync ~/.local/bin/
```

The public key is [`tools/release/mysync-release-signing.pub.pem`](tools/release/mysync-release-signing.pub.pem). The binaries themselves aren't code-signed, so a browser download triggers the OS warning:
- **macOS** quarantines it; clear that once with `xattr -d com.apple.quarantine ~/.local/bin/mysync`.
- **Windows** SmartScreen warns the first time; choose *More info* → *Run anyway*. On Windows, unzip the archive and put `mysync.exe` in a folder on your `PATH`; `(Get-FileHash mysync-<version>-win-x64.zip).Hash` should match its line in `SHA256SUMS.txt`.

### Uninstall

Delete the binary: `~/.local/bin/mysync`, or `%LOCALAPPDATA%\Programs\mysync` on Windows (and remove that folder from your user `PATH`). mysync installs nothing else. Synced folders keep their files and their `.mysynctool` state.

## Updating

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

## Configure

Environment variables only: no config file, no prompts.

> [!TIP]
> No storage yet? [docs/azure.md](docs/azure.md) and [docs/aws.md](docs/aws.md) create it from scratch and end with the exact variables to set.

`MYSYNC_PROVIDER` picks the storage: `azure-blob` (the default) or `s3`. It decides which settings mysync reads and requires; the other provider's variables are ignored, so a machine can keep both sets in its environment and switch with `MYSYNC_PROVIDER` alone.

| Variable | Required | Default | Meaning |
| --- | --- | --- | --- |
| `MYSYNC_PROVIDER` | no | `azure-blob` | `azure-blob` or `s3`. |
| `MYSYNC_PARALLELISM` | no | `min(cores × 2, 16)` | Concurrent transfers, 1–64. `--parallel <n>` overrides it for one run. |
| `MYSYNC_COMPRESSION_LEVEL` | no | `fastest` | For shares with [compression](#compression) on: `fastest` or `optimal` (smaller, slower). |

**Azure Blob Storage** (`MYSYNC_PROVIDER` unset or `azure-blob`):

| Variable | Required | Default | Meaning |
| --- | --- | --- | --- |
| `AZURE_STORAGE_CONNECTION_STRING` | yes | | The storage account. |
| `MYSYNC_CONTAINER` | no | `mysync` | Blob container (3–63 lowercase letters, digits and hyphens). Created when the first share is. Azure only. |
| `MYSYNC_PUBLISH_CONNECTION_STRING` | for publishing | | The storage account publications go to. Its static website must be on. See [Publishing](#publishing-a-share). |
| `MYSYNC_PUBLISH_BASE_URL` | for publishing | | That account's static website address, `https://<account>.z13.web.core.windows.net` (or your own domain). |

**AWS S3** (`MYSYNC_PROVIDER=s3`; see [Using AWS S3](#using-aws-s3)):

| Variable | Required | Default | Meaning |
| --- | --- | --- | --- |
| `MYSYNC_S3_BUCKET` | yes | | The bucket for shares (it must exist; mysync never creates one). |
| `MYSYNC_S3_REGION` | yes, or `AWS_REGION` | `AWS_REGION` | The bucket's region, e.g. `eu-west-1`. |
| `AWS_ACCESS_KEY_ID`, `AWS_SECRET_ACCESS_KEY`, `AWS_PROFILE`, … | yes, one way or another | | Credentials, the standard AWS way (below). |
| `MYSYNC_PUBLISH_S3_BUCKET` | for publishing | | The public bucket publications go to. See [Publishing on AWS S3](#publishing-on-aws-s3). |
| `MYSYNC_PUBLISH_S3_REGION` | no | the share's region | Its region. |
| `MYSYNC_PUBLISH_AWS_PROFILE` | no | the share's credentials | A credential profile for publishing only. |
| `MYSYNC_PUBLISH_BASE_URL` | for publishing | | Its HTTPS address, `https://<bucket>.s3.<region>.amazonaws.com`, or CloudFront in front of it. |

`MYSYNC_PUBLISH_PROVIDER` (default: `MYSYNC_PROVIDER`) sends publications to the other provider, e.g. Azure shares published to an S3 bucket. Files are then copied through your machine, since neither provider can read the other's objects directly.

```bash
# macOS / Linux (e.g. in ~/.zshrc or ~/.bashrc)
export AZURE_STORAGE_CONNECTION_STRING="DefaultEndpointsProtocol=https;AccountName=...;AccountKey=...;EndpointSuffix=core.windows.net"
```

```powershell
# Windows PowerShell, this session only
$env:AZURE_STORAGE_CONNECTION_STRING = "DefaultEndpointsProtocol=https;AccountName=...;AccountKey=..."
```

The connection string is a secret. Anyone who has it can read and change every share in the account. mysync never prints, logs or stores it, including in `--verbose` output, `--json` output and `.mysynctool`. Keep it out of scripts you commit. The same goes for AWS keys and session tokens.

### Using AWS S3

[docs/aws.md](docs/aws.md) creates the buckets and an IAM user with exactly the permissions mysync needs. Then:

```bash
export MYSYNC_PROVIDER=s3
export MYSYNC_S3_BUCKET=team-shares
export MYSYNC_S3_REGION=eu-west-1
# and credentials, any of the ways below
```

- **Credentials come from the standard AWS chain**, as for the `aws` CLI, and mysync never asks for them or stores them. In order: `AWS_ACCESS_KEY_ID` / `AWS_SECRET_ACCESS_KEY` (with `AWS_SESSION_TOKEN` for temporary keys); the profile `AWS_PROFILE` names (or `default`) in `~/.aws/config` and `~/.aws/credentials`, including **SSO** profiles (run `aws sso login` first) and assumed-role profiles; web identity (`AWS_WEB_IDENTITY_TOKEN_FILE`); the ECS task role; the **EC2 instance role**. On an EC2 server, attach a role with the policy from the guide and set no keys at all.
- **Off EC2, with no credentials anywhere,** mysync looks at the instance metadata endpoint last, which fails within about a second. Set `AWS_EC2_METADATA_DISABLED=true` to skip it.
- **The bucket must exist** and be in `MYSYNC_S3_REGION`. mysync never creates or configures buckets. The first `init` checks the bucket's region.
- **The layout is the same as on Azure:** `shares/<id>/…` and `aliases/<name>` in the bucket. `MYSYNC_CONTAINER` is Azure-only.
- **Leave versioning off** on the shares bucket, so `mysync delete` removes data for good. With versioning on, old versions stay until a lifecycle rule or you remove them, and `delete` warns how many are left.
- **Upload size:** files up to 5 TiB (S3's object limit). Compressed uploads, whose length isn't known until they end, go up to about 4.8 TiB. Beyond that the upload fails with a clear error and nothing is stored. Each upload holds one part (16 MiB, more for very large files) in memory.
- **S3-compatible services aren't supported.** mysync relies on AWS S3's conditional writes and error codes, and is tested only against AWS. Cloudflare R2, MinIO, Wasabi and the like may behave differently in ways that lose data, so there's no endpoint setting.
- **A folder belongs to its storage.** `.mysynctool` records the provider, region and bucket. A folder created on Azure is refused under `MYSYNC_PROVIDER=s3`, and the reverse, before anything is changed.

**If something's wrong on S3:**

| Message | What it means |
| --- | --- |
| `No credentials for AWS S3 were found` (exit 2) | None of the credential sources above has any. |
| `The AWS session has expired … run aws sso login` (exit 8) | An SSO or temporary session ran out. mysync never runs `aws sso login` itself. |
| `The storage rejected the request … access denied` (exit 8) | The IAM policy is missing a permission (the guide lists them). If the identity lacks `s3:ListBucket`, S3 reports a missing object as access denied too, so a share or file that doesn't exist looks like a permission problem. |
| `The bucket … is in us-west-2, not eu-west-1` (exit 2) | Set `MYSYNC_S3_REGION` to the bucket's region. |
| `… doesn't exist in eu-west-1` (exit 2) | Check `MYSYNC_S3_BUCKET` and the region. |
| `this machine's clock is off by about N minute(s)` (exit 2) | S3 refuses requests from a clock more than 15 minutes off. Turn on time sync (NTP). |
| `doesn't serve files to anonymous readers` (`publish`, exit 2) | See [Publishing on AWS S3](#publishing-on-aws-s3): usually Block Public Access, often the **account-level** setting. |

## Quick start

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

## Commands

| Command | What it does |
| --- | --- |
| `mysync init [--name <name>]` | Make this folder a new, empty share, named after the folder unless `--name` is given, stored [compressed](#compression) unless `--no-compress`. Nothing is uploaded until the next `sync`. |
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
| `mysync notes` | Short messages on the share: `notes` lists them, `notes add` / `show` / `delete`. See [Notes](#notes). |
| `mysync kv` | Key/value pairs on the share (settings, secrets): `kv` lists the keys, `kv set` / `get` / `delete` / `export`. See [Key/value pairs](#keyvalue-pairs). |
| `mysync push <name> [<path>...]` | Upload files into a new folder `<host>/<time>/` of a share, without syncing: for collecting logs and data from servers. See [Collecting from servers](#collecting-from-servers). |
| `mysync pull <name> [<share-path>...]` | Download the share, or folders and files of it, into an ordinary folder: read-only, no sync state. `--latest` takes the newest push of each host.
| `mysync tui` | A full-screen terminal interface for this folder: every file's status, sync with live progress, conflicts, push one item to another share. See [Using the terminal interface](#using-the-terminal-interface-mysync-tui).
| `mysync publish` | Publish a snapshot of the share as a read-only website anyone with the link can browse and download from. |
| `mysync publications` | List the share's publications and their links. |
| `mysync unpublish <id>` | Take a publication down; its link stops working at once. |
| `mysync update` | Update mysync itself to the latest release, verified before it replaces anything. |
| `mysync self-check` | Check this binary works on this machine. |

Options for `init`:

- `--name <name>`: the share's name. Without it, the name is made from the folder's name (`Q3 Reports` becomes `q3-reports`); if that can't be a share name, `init` asks for `--name`.
- `--no-compress`: store the share's files as they are. New shares are compressed by default; see [Compression](#compression).
- `--force`: allow your home folder or a drive root.

Options for `sync`:

- `-n, --dry-run`: show the plan without changing anything.
- `--no-delete`: delete nothing, here or in the share; deletions wait for a later run.
- `--allow-mass-delete`: see [Safety checks](#safety-checks).
- `-y, --yes`: don't ask before the first upload of a large folder (over 1,000 files or 1 GB).

Options for `clone`: `--force`, to clone into a folder that already has files. They are merged with the share against nothing: the same content is kept, different content is a conflict, files only here are uploaded. Nothing is overwritten, and after a failed clone every file stays.

> [!NOTE]
> **Changed in 0.14:** `mysync sync --name <name>` and `mysync sync <share>` are gone. Use `mysync init --name <name>` (then `mysync sync`) and `mysync clone <share>`. The old forms exit 2 and say what to run instead.

> [!NOTE]
> **Changed in 0.17:** new shares (`mysync init`, `mysync push --create`) are [compressed](#compression) by default; `--no-compress` opts out. `--compress` still works but does nothing (it only warns), so existing scripts keep running. Every machine needs mysync 0.7.5 or later to use a new share: older ones refuse it with "upgrade mysync". Existing shares are left as they were.

Options for `resolve`: `--all`, `-n, --dry-run`.

Options for `notes`: `--limit <n>`, `--all`; `notes add`: `--file <path>`; every `notes` command: `--share <name|id>`. See [Notes](#notes).

Options for `kv set`: `--file <path>`, `--exact`; `kv export`: `--format dotenv|shell|powershell|json`; every `kv` command: `--share <name|id>`. See [Key/value pairs](#keyvalue-pairs).

Options for `push`: `--updated-since <duration|time|last>`, `--include <pattern>`, `--exclude <pattern>` (both repeatable), `--max-size <size>`, `--host <name>`, `--create`, `--no-compress` (with `--create`), `--no-info`, `-n, --dry-run`, `--force`. See [Collecting from servers](#collecting-from-servers).

Options for `pull`: `--to <folder>`, `--latest`, `--host <name>` (repeatable, with `--latest`), `--overwrite`, `-n, --dry-run`. See [Getting the data back](#getting-the-data-back) and [Just a copy](#just-a-copy).

Options for `gc`:

- `-n, --dry-run`: list what would be deleted, without deleting it.
- `--keep-revisions 20`: keep everything the newest 20 revisions use.
- `--grace-hours 24`: never delete anything uploaded in the last 24 hours.

Every command also takes:

- `--json`: one JSON document on stdout.
- `--verbose` / `--quiet`: more or less logging, on stderr.
- `--parallel <n>`: concurrent transfers for this run.

## Names

Every share has a name, like `q3-report`, so you can type `mysync clone q3-report` on a server instead of a long share ID. Anywhere mysync asks for a share (`clone`, `info`, `delete`, `push`, `pull`, `--share`), the name and the share ID both work.

- **Required and unique.** `mysync init` uses the folder's name unless you give `--name`. No two shares can have the same name; mysync says which share already has it.
- **Lowercase letters, digits and `-`**, 3 to 40 characters, starting and ending with a letter or digit. Capitals are lowercased (`Q3-Report` is `q3-report`). A name can't look like a share ID.
- **`mysync shares`** lists every name with its share ID.
- **`mysync rename <name>`** gives a share a new name (the old one is freed), or names a share created by an older version of mysync.
- **Deleting a share frees its name**, whether you deleted it by name or by ID, so the name can be used again.
- **If creating a share was interrupted**, its name is taken but the share was never finished. `mysync shares` still lists it; `mysync delete <name> --yes` removes it and frees the name.
- **Storage lifecycle rules:** names are small blobs under `aliases/` in the container. A rule such as "delete blobs 90 days after creation" deletes them too: the name disappears from `mysync shares`, stops working, and someone else could claim it, while the share itself may live on. When you write lifecycle rules, include or exclude `aliases/` on purpose.

## Compression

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

## Conflicts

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

## Notes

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

## Key/value pairs

Each share can hold key/value pairs: settings and secrets the team needs next to the files (a database password, an API key, a certificate). One value per key; setting a key again replaces it (last writer wins).

```bash
mysync kv set DB_HOST db.internal                  # a value as an argument (not for secrets: it ends up in your shell history)
printf '%s' "$NEW_PASSWORD" | mysync kv set DB_PASSWORD    # piped in: the safer way
mysync kv set TLS_CERT --file cert.pem --exact     # from a file, every byte kept
mysync kv                                          # the keys and when each was set; never a value
#   DB_HOST      2 minutes ago
#   DB_PASSWORD  just now
#   TLS_CERT     just now
mysync kv get DB_PASSWORD                          # the value, and nothing else
mysync kv delete DB_HOST
mysync kv export                                   # every pair, as a .env file
```

| Command | What it does |
| --- | --- |
| `mysync kv` | The share's keys and when each was set. Never a value. |
| `mysync kv set <key> [<value>]` | Set a key: the value as an argument, piped in (or `-`), or `--file <path>`. |
| `mysync kv get <key>` | Print the value. To a file or a pipe, exactly its bytes; on a terminal, with a newline after it. |
| `mysync kv delete <key>` | Delete a key for everyone. |
| `mysync kv export [--format dotenv\|shell\|powershell\|json]` | Print every pair in that format (`dotenv` by default). |

All of them take `--share <name|id>`, to use a share from a folder that isn't its clone.

**Keys** start with a letter or `_`, then up to 127 letters, digits, `_`, `.` or `-`. They're case-sensitive, but a key that differs from an existing one only by case is refused (exit 4): Windows can't hold both as environment variables. Keys with `.` or `-` aren't valid environment variable names, so `dotenv`, `shell` and `powershell` leave them out (with a warning on stderr); `json` includes them.

**Values** are UTF-8 text, at most 64 KiB, and may be empty. A value given as an argument is stored exactly. A piped one or one from `--file` loses its trailing line endings (and the spaces before them), so `echo secret | mysync kv set K` stores `secret`. `--exact` keeps every byte.

**Using the values:**

```bash
# bash, zsh: into this shell
eval "$(mysync kv export --format shell)"
# one value
export DB_PASSWORD="$(mysync kv get DB_PASSWORD)"
# a .env file (for Docker, docker compose, or any dotenv library)
mysync kv export > .env
```

```powershell
# PowerShell: into this session
mysync kv export --format powershell | Invoke-Expression
$env:DB_PASSWORD = mysync kv get DB_PASSWORD
```

From a program, run mysync and read its output: `mysync kv get <key>` for one value (its stdout is exactly the value), `mysync kv export --format json` for all of them (one JSON object, key to value).

```csharp
// .NET
using System.Diagnostics;
var start = new ProcessStartInfo("mysync", "kv get DB_PASSWORD") { RedirectStandardOutput = true };
using var process = Process.Start(start)!;
string password = process.StandardOutput.ReadToEnd();
process.WaitForExit();
if (process.ExitCode != 0) throw new InvalidOperationException("mysync kv get failed");
```

```python
# Python
import json, subprocess
values = json.loads(subprocess.run(["mysync", "kv", "export", "--format", "json"], check=True, capture_output=True, text=True).stdout)
password = values["DB_PASSWORD"]
```

```js
// Node
const { execFileSync } = require("node:child_process");
const password = execFileSync("mysync", ["kv", "get", "DB_PASSWORD"], { encoding: "utf8" });
```

Run them in the share's folder, or add `--share <name>`. They need the same storage settings as every other mysync command.

> [!WARNING]
> **What this is not: a secrets vault.**
>
> - **Values are stored as plain text** in your storage account or bucket. Azure and AWS encrypt it at rest, but anyone who can read the storage can read every value.
> - **Anyone with the storage credentials** (the connection string, or the AWS keys) can read and change every value of every share. There are no per-key or per-person permissions.
> - **There is no encryption, history or audit** in mysync: nothing records who read a value, and a replaced value is gone from mysync's point of view.
> - **To remove someone's access,** rotate the storage credentials **and** the secrets themselves: they may have copied the values.
> - **With blob versioning or soft delete** (Azure) or **bucket versioning** (S3) turned on, old values stay recoverable in storage after a `set` or `delete`, until the retention ends.
> - **Prefer the pipe or `--file` over an argument** for a secret: an argument ends up in your shell history and is visible to other users' process lists.
>
> If you need any of these, use a real secrets manager (Azure Key Vault, AWS Secrets Manager, 1Password, Vault) and keep only non-secret settings here.

## Deleting a share

When the work is done, for example to remove sensitive data from the storage account:

```bash
mysync delete --yes                    # in the share's folder
mysync delete <shareId> --yes          # or from anywhere
```

- **Everything is removed from storage:** every stored file and the share's history, its [notes](#notes) and [key/value pairs](#keyvalue-pairs), and every [publication](#publishing-a-share) of it first. What stays is a small marker saying who deleted the share and when.
- **Publications need the publishing settings.** If the share has publications, set `MYSYNC_PUBLISH_CONNECTION_STRING` and `MYSYNC_PUBLISH_BASE_URL` first, or `delete` stops (exit code 2) before changing anything: otherwise the public copies would be left with no record of them.
- **Other machines are told.** Their next `sync` (or `status`, `info`, `resolve`, `gc`) stops with "Share … was deleted by … on …" and exit code 8. **Their files are left alone**: whoever has a copy decides what to do with it. Running `mysync delete --yes` in such a folder removes its `.mysynctool`, making it an ordinary folder again.
- **This folder keeps its files.** Its `.mysynctool` and `.mysynctool.log` are removed, so it's an ordinary folder again.
- **Interrupted?** Run it again: it finishes the job.
- `--yes` is required: deleting can't be undone, and mysync never asks.
- **Soft delete and blob versioning:** if the storage account has either turned on (or the S3 bucket has versioning), deleted data is kept until its retention period ends, old values of key/value pairs included. `mysync delete` warns when it finds such copies. Purge them in Azure, or turn those features off, if the data must be gone immediately. Clients older than 0.3 can't read the marker and stop with "upgrade mysync"; they don't delete anything either.

## Ignoring files

A `.mysyncignore` file in the share root uses [gitignore syntax](https://git-scm.com/docs/gitignore). A `.gitignore` in the share root is read the same way, so a code folder's build output stays out of the share without copying its rules:

```gitignore
*.log
build/
/secrets.env
!keep.log
```

- **With both files, a path is ignored if either one ignores it.** Each file's rules are applied on their own, so a `!` line in one can't bring back something the other ignores.
- **Only the share root's** `.gitignore` is read; one in a subfolder is synced like any other file but its rules don't apply.
- **Both are synced**, so the whole team uses the same rules.
- **Upgrading from 0.9.1 or earlier:** if a share already holds files its `.gitignore` matches, upgraded machines stop syncing them (they're left as they are, never deleted, and `mysync status` lists remote ones as ignored here).
- **Matching is checked against git itself** in the test suite. Patterns are case-sensitive on every OS.
- **Ignored paths are neither uploaded nor downloaded**, and are never deleted here.
- **Always ignored:** mysync's own `.mysynctool*` files, `.DS_Store`, `Thumbs.db`, `desktop.ini` and `._*`. These can't be re-included.

## Safety checks

- **Mass deletes stop the sync.** If a sync would delete more than half of the files and more than 10 of them, here or in the share, it stops with exit code 7. This guards against an unmounted drive or a wrong folder. `--allow-mass-delete` lets it go ahead.
- **Large first uploads ask first.** The first `sync` after `init` of more than 1,000 files or 1 GB asks for confirmation. Without a terminal (in scripts and CI), pass `--yes` instead. `init` itself uploads nothing, so it never asks.
- **Risky folders are refused.** `mysync init` won't make a share of your home folder, a drive or volume root, or `/` without `--force`, and `clone` never clones into one.
- **Busy files are left alone.** A file that is locked, unreadable, a symlink, or changing while it's read is skipped, reported, and retried on the next run. It is never treated as deleted.
- **Interrupting is safe.** Ctrl+C (exit 130), a crash or a lost connection never leaves a half-applied change in the share, and the next `sync` carries on from where things stand.
- **Concurrent syncs merge.** Two machines syncing at once both succeed. If another machine committed first, mysync re-plans and retries.

## Using the terminal interface (`mysync tui`)

`mysync tui` opens a full-screen interface for the folder you start it in: what every file's status is, and what the next sync would do with it. Sync with live progress bars, decide conflicts, push one file or folder to another share, publish the share and manage its publications, and read and write the share's notes, all from the keyboard. It works wherever mysync works, including over SSH and on Windows servers through Remote Desktop.

```bash
cd ~/work/app-config
mysync tui
```

```text
 mysync · app-config                                                         /home/usman/work/app-config
 share revision 42 · last changed by ali@SERVER01 · 3 notes                   scanned 2 minutes ago
────────────────────────────────────────────────────────────────────────────────────────────────────
  ↑ 2 to upload 9.8 KB    ↓ 2 to download 1.3 MB    − 2 to delete    ! 1 conflict    1 skipped
────────────────────────────────────────────────────────────────────────────────────────────────────
 Show:   All 13   Here 3   Share 3   Conflicts 1   Other 2   Synced 4                      / search

   Name                                    Status                    Size  Details
   ▾ config/                               2 changes
       app.staging.yml                     ↓ changed in share      4.1 KB  ali@SERVER01 · rev 42
       app.yml                             ↑ changed here          4.2 KB  today 11:02
 ▸ ▾ deploy/                               2 changes
       deploy.ps1                          ! conflict              8.8 KB  both sides changed it
       notes.md                            ↑ new here              5.6 KB  today 10:47
```

- **In a folder that's already a share,** it opens straight away and rescans once. Nothing else happens until you press a key: no background syncing, no watching.
- **In a folder that isn't a share,** it stops (exit 4) and says to run `mysync init` (a new share: your files then show as "new here", and the first `s` uploads them) or `mysync clone <name>` (an existing one) first.
- **Keys:** `↑` `↓` (or `k` `j`) move, `→` / `Enter` open a folder, `←` closes it; `r` rescans; `s` syncs; `p` pushes the highlighted file or folder to another share; `P` shows the publications; `n` shows the notes; `c` shows the conflicts (`m` keeps yours, `t` keeps theirs, `M` / `T` for all of them, `d` shows the diff); `f` / `1`–`6` filter the list; `/` searches; `?` lists every key; `Esc` goes back or cancels a running job; `q` quits. Ctrl+C cancels a running job (a second one quits).
- **Conflicts** the rescan finds are decided after a sync has recorded them (the sync leaves them as they are), exactly as with `mysync resolve`.
- **Push** (`p`) sends a copy of one item to another share, as `mysync push` does; nothing here or in this folder's share changes.
- **Publications** (`P`) lists the share's publications, newest first, as `mysync publications` does: title, status, revision, size and age, and the highlighted one's link. `n` publishes a public, read-only copy of the share as it is in the share now, as `mysync publish` does (see [Publishing](#publishing-a-share), with the same settings): type a title or keep the folder's name, then `Enter`; the dialog says how many changes here aren't synced yet (they won't be in it). When it's up, the link and the download commands are shown to copy. `Enter` shows them again for any publication, and `u` takes one down (after `y`), as `mysync unpublish` does: its link stops working at once.
- **Notes** (`n`): the share's [notes](#notes), newest first, with the highlighted one's full text below. `a` adds one (one line, up to 500 characters; for longer ones use `mysync notes add`), `d` deletes the highlighted one (after `y`), `PgUp` / `PgDn` scroll a long note, `r` reads them again, `Esc` goes back. The header says how many there are and how new the newest is, when there's room. Notes are read when you open the screen and at each rescan; nothing is fetched in the background.
- **Window size:** at least 80 × 24. Below 100 columns the Details column is left out.
- **`--ascii`** draws with plain ASCII symbols (it's automatic when the terminal's output isn't UTF-8); **`--no-color`** (or the `NO_COLOR` variable) drops colours: every status also has a word.
- **Not in it, on purpose:** [key/value pairs](#keyvalue-pairs) (their values are usually secrets, and a screen showing them is too easy to share; use `mysync kv`), pull, publishing an older revision, delete, rename, gc and compression settings (use the commands); choosing another folder or share; push filters; the mouse; watching the folder for changes. A CLI `mysync sync` in the same folder still works while it's open; only one `mysync tui` can run per folder (exit 6 otherwise). It needs a real terminal: in scripts, use `mysync sync` (exit 2 otherwise).

## Collecting from servers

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
- **A new share:** `--create` creates the share (by name) if it doesn't exist yet, with [compression](#compression) on like every new share (good for logs); add `--no-compress` to create it with compression off. For a share that already exists, the option changes nothing: the share's own setting applies, and asking for the other one warns and points to `mysync compression on|off --share <name>`. The old `--compress` is still accepted and only warns.
- **Trying it first:** `-n, --dry-run` reads the files and shows the target folder and what would be uploaded, without changing anything.
- **Refused:** pushing a folder that already syncs with that share (use `mysync sync` there), and the home folder or a drive root without `--force`.
- Files that can't be read (locked, removed meanwhile, symlinks) are skipped and listed; the rest is pushed and the exit code is 9.

### One-time transfers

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

### Choosing which files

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

### Getting the data back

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

## Just a copy

For any share, `mysync pull <share>` is the way to get a **copy**: a one-off download into an ordinary folder that keeps no link to the share. Use `mysync clone <share>` instead when you want to **keep working together**: edit, sync both ways, see conflicts.

## Publishing a share

`mysync publish` makes a **public, read-only website** from a snapshot of a share: a page where anyone with the link can browse the folders, search, and download files one at a time or all at once. No login, no server. Use it to hand files to someone who doesn't use mysync.

```text
$ mysync publish --title "Q3 reports"
Published Q3 reports: revision 18, 142 files (38.2 MB)
  https://teampublish.z13.web.core.windows.net/p/4fQ9xK2mT7bV1nR8sL3pZa/
Anyone with this link can browse and download these files. Remove it with:
  mysync unpublish 4fQ9xK2mT7bV1nR8sL3pZa
Download everything:
  curl -fsSL https://teampublish.z13.web.core.windows.net/p/4fQ9xK2mT7bV1nR8sL3pZa/download.sh | sh
  irm https://teampublish.z13.web.core.windows.net/p/4fQ9xK2mT7bV1nR8sL3pZa/download.ps1 | iex
```

### Setting up publishing (once per team)

> [!TIP]
> [docs/azure.md](docs/azure.md) sets up the publishing account together with the shares account, in one pass.

Publishing needs a storage account with Azure's **static website** hosting turned on. Use a **separate account** just for publishing: its public address then names nothing about the account that holds your shares. The steps below use the [Azure CLI](https://learn.microsoft.com/cli/azure/install-azure-cli) (`az login` first); the [Azure portal](https://portal.azure.com) equivalents are in brackets.

**1. Create the publishing account** (skip this if you already have one). It must be a general-purpose v2 account. [Portal: *Storage accounts* → *Create*, Performance *Standard*, Redundancy *LRS* is enough.]

```bash
az storage account create --name teampublish --resource-group my-rg --location westeurope \
  --kind StorageV2 --sku Standard_LRS --min-tls-version TLS1_2
```

Account names are 3–24 lowercase letters and digits, unique across Azure.

**2. Turn on static website hosting**, with exactly these document names; mysync checks them. [Portal: the account → *Data management* → *Static website* → *Enabled*, index document `index.html`, error document `404.html`.]

```bash
az storage blob service-properties update --account-name teampublish \
  --static-website --index-document index.html --404-document 404.html
```

This creates the `$web` container. Only what's in `$web` is served publicly. You don't need to allow anonymous blob access on the account, and mysync never changes these settings itself.

**3. Get the website's address.** This is `MYSYNC_PUBLISH_BASE_URL`. [Portal: *Static website* → *Primary endpoint*.]

```bash
az storage account show --name teampublish --resource-group my-rg --query primaryEndpoints.web --output tsv
# https://teampublish.z13.web.core.windows.net/
```

**4. Get the connection string.** This is `MYSYNC_PUBLISH_CONNECTION_STRING`. Use the one with the account key: mysync needs it to check the static website settings and to write the publication. [Portal: *Security + networking* → *Access keys* → *Connection string*.]

```bash
az storage account show-connection-string --name teampublish --resource-group my-rg --output tsv
```

The connection string is a secret, like `AZURE_STORAGE_CONNECTION_STRING`: anyone who has it can publish, change or remove every publication. Share it like the other one, never in a file you commit.

**5. Set both variables** on each machine that publishes, next to `AZURE_STORAGE_CONNECTION_STRING`:

```bash
# macOS / Linux (e.g. in ~/.zshrc or ~/.bashrc)
export MYSYNC_PUBLISH_CONNECTION_STRING="DefaultEndpointsProtocol=https;AccountName=teampublish;AccountKey=..."
export MYSYNC_PUBLISH_BASE_URL="https://teampublish.z13.web.core.windows.net"
```

```powershell
# Windows PowerShell, this session only
$env:MYSYNC_PUBLISH_CONNECTION_STRING = "DefaultEndpointsProtocol=https;AccountName=teampublish;AccountKey=..."
$env:MYSYNC_PUBLISH_BASE_URL = "https://teampublish.z13.web.core.windows.net"
```

**6. Try it** in a share's folder:

```bash
mysync publish --title "Test"      # prints the link; open it in a browser
mysync publications                # lists it
mysync unpublish <id>              # removes it
```

Files are copied **inside Azure**, from your share's account straight to the publishing account, when `AZURE_STORAGE_CONNECTION_STRING` contains that account's key (the usual case): mysync signs a short-lived, read-only link to each file. If it's a SAS connection string instead, files are copied through your machine, and `publish` says so.

Only the machines that publish need these two variables, plus any machine that runs `mysync delete` on a share that has publications.

**Using the share account instead:** the two publishing variables may name the same account as `AZURE_STORAGE_CONNECTION_STRING`, once static website hosting is on there (steps 2–3). Your shares stay private, since only `$web` is public, but every public link then names that account, and `publish` says so.

**If something's wrong**, `publish` stops before uploading anything and says what to fix:

| Message | What to do |
| --- | --- |
| `MYSYNC_PUBLISH_… is not set` (exit 2) | Set both variables (step 5). |
| `MYSYNC_PUBLISH_BASE_URL is not valid` (exit 2) | Use the full `https://` address from step 3, with no `?` or `#` part. |
| `Static website hosting is off` / `serves '…' as its index document` (exit 2) | Run step 2; the message shows the exact command for your account. |
| `can't read the service properties` (exit 8) | The connection string has no account key (e.g. it's a SAS). Use the one from step 4. |
| `The publishing account rejected the credentials` (exit 8) | The key in `MYSYNC_PUBLISH_CONNECTION_STRING` is wrong or was rotated; copy it again (step 4). |
| Published, but exit code 10 | The files are up, but the page couldn't be opened from the internet. `MYSYNC_PUBLISH_BASE_URL` is probably not this account's static website address; check step 3. |
| `built without its publication page` | This mysync is a development build. Install a release (see [Install](#install)). |

### Publishing on AWS S3

With `MYSYNC_PROVIDER=s3` (or `MYSYNC_PUBLISH_PROVIDER=s3`), publications go to a **dedicated public bucket**. [docs/aws.md](docs/aws.md), step 2, sets it up: a bucket policy that lets anyone read `p/*` and `robots.txt`, and nothing else.

```bash
export MYSYNC_PUBLISH_S3_BUCKET=team-publish
export MYSYNC_PUBLISH_BASE_URL=https://team-publish.s3.eu-west-1.amazonaws.com
```

- **HTTPS only.** Use the bucket's REST address (`https://<bucket>.s3.<region>.amazonaws.com`) or a CloudFront distribution in front of the bucket. The S3 *website* endpoint is plain HTTP, so mysync refuses it.
- **No dots in the bucket name.** A dotted name breaks HTTPS for `<bucket>.s3.<region>.amazonaws.com`: the certificate doesn't cover it.
- **Links end in `index.html`** (`…/p/<id>/index.html`), because the REST address serves no index pages.
- **Before anything is copied**, `publish` checks the bucket is in its region, uploads a small probe and reads it back without credentials through `MYSYNC_PUBLISH_BASE_URL`, and makes sure **nobody can list the bucket**. A listing would reveal every publication's ID, and the IDs are what keep the links private.
- **If the probe can't be read**, three things can block public reads: the bucket's Block Public Access settings, the **account-level** Block Public Access settings (`aws s3control get-public-access-block`), and an organisation policy. mysync can't tell which one it is, so the message names all three and shows the bucket policy to apply.
- **Copies stay inside S3** when the share is on S3 and the same credentials can read it (`MYSYNC_PUBLISH_AWS_PROFILE` unset). Otherwise, and for Azure shares, files are copied through your machine.

### Using it

| Command | |
| --- | --- |
| `mysync publish` | Publish this folder's share as it was last synced. `--title` names the page (default: the folder's name). `--revision <n>` publishes an older revision. `--share <id>` publishes another share. |
| `mysync publications` | The share's publications: ID, status, link, revision, when, files and size. |
| `mysync unpublish <id>` | Remove a publication. Its link stops working first, then its files are removed. |

- **A snapshot, and a copy.** The files are copied inside Azure (see above). Later syncs, `gc` or conflict resolution don't change a publication; publish again for a newer one. If this folder has changes that aren't synced, `publish` says so: it publishes the last synced state.
- **The link is the secret.** Its 22-character ID is random and never derived from the share ID. Nothing public leads back to your share. Search engines are asked to stay away (`robots.txt`, `noindex`), but anyone who has the link can open it, so treat it like the files themselves.
- **Safe to open.** Web pages, SVG, XML and scripts in a publication always download instead of opening, so a published file can't run code in the browser. Text, Markdown, CSV, JSON, PDF and images open in a new tab.
- **Download everything:** the page and the output show one command for macOS/Linux and one for Windows. Run it in an empty folder: it downloads every file and checks each SHA-256 against `SHA256SUMS.txt`, stopping at the first mismatch.
- **Exit code 10:** the publication is up, but mysync couldn't open it anonymously. Usually `MYSYNC_PUBLISH_BASE_URL` isn't the account's static website address.
- **Deleting the share removes its publications too** (see [Deleting a share](#deleting-a-share)).

## Scripting: `--json` and exit codes

With `--json`, every command prints exactly one JSON document on stdout, even when it fails, and that document ends with `exitCode`. Progress, warnings and errors always go to stderr. When output isn't a terminal it is plain text: no colours, escape codes or line wrapping.

| Exit code | Meaning |
| --- | --- |
| 0 | Success |
| 1 | Unexpected error (details with `--verbose`) |
| 2 | Usage or configuration error (bad option, a removed form such as `sync <share>` or `sync --name`, `init` in a folder whose name makes no share name and no `--name`, missing or invalid environment variable, no AWS credentials, the wrong region for the bucket, this machine's clock too far off, `resolve` on a path not in conflict, a note or value that's empty, too long or not UTF-8 text, a note ID prefix that matches several notes, a key that isn't one, the publishing account's static website is off, the S3 publishing bucket not public or publicly listable) |
| 3 | Finished, but conflicts are open (takes precedence over 9) |
| 4 | Folder precondition failed: not empty, already a share, not a share, or an unsafe root; the name is taken; `kv set` of a key that differs from an existing one only by case; `update` can't replace this binary; `push` from a folder that already syncs with that share, or the share has a file where the host's folder would go; `pull` into a folder that syncs with that share, or local files in the way; `clone` into a file, into a folder inside a share, or a folder that can't be created |
| 5 | Another machine kept committing; try again |
| 6 | Another mysync is working in this folder (or another `mysync tui` is open there) |
| 7 | The mass-delete safety check stopped the sync |
| 8 | Share not found, deleted, never finished, or no share has that name; the storage rejected the credentials (or an AWS session expired); no such release or publication; or a stored file uses an encoding this mysync can't read (upgrade mysync); `pull --latest` in a share with no pushed folders; no such note or key |
| 9 | Finished, but some paths were skipped (busy, unreadable, invalid name) |
| 10 | Published, but the publication couldn't be opened from the internet (check `MYSYNC_PUBLISH_BASE_URL`) |
| 130 | Cancelled (Ctrl+C) |

## What mysync keeps in the folder

| Path | |
| --- | --- |
| `.mysynctool` | The folder's state: which share, the last agreed version of every file, open conflicts. Don't edit or delete it. |
| `.mysynctool.lock` | Held while a command runs, so two mysync runs in one folder can't collide. |
| `.mysynctool.tmp/` | Downloads in progress, moved into place only once complete. |
| `.mysynctool.log` | Every conflict detected and resolved. Rotated at 5 MB. |

None of these is synced, and none contains credentials.

## Platform notes

- **Names that differ only in case** (`Foo.txt` and `foo.txt`) can't both exist on Windows or a default macOS volume. There, neither is downloaded, and both are reported. On Linux they're fine.
- **Names Windows can't hold** (`a:b`, `CON`, a trailing dot) are skipped on Windows with a warning.
- **Long paths** over 260 characters need long-path support enabled on Windows.
- **Symlinks and junctions** are not synced (v1). They are skipped with a warning.
- **The executable bit** syncs between Linux and macOS. Windows can't see it, so a Windows machine keeps what the share says and never strips it from a script.
- **File contents are synced byte for byte.** No line-ending conversion, ever.
- **Piping text into mysync from Windows PowerShell 5.1** (`notes add`, `kv set`): by default it sends text to other programs as ASCII, so every character beyond ASCII arrives as `?` (and with a code-page encoding set instead, mysync refuses the input as not UTF-8, exit 2). Run `$OutputEncoding = [Text.UTF8Encoding]::new()` first, or use `--file`. PowerShell 7 sends UTF-8; cmd passes a file's bytes through as they are.
- **File names are Unicode-normalized (NFC)**, so a name typed on a Mac matches the same name typed on Windows or Linux.

## Limits (v1)

- **Whole shares only.** There's no partial or selective sync; use `.mysyncignore`.
- **No delta transfer.** A changed file is uploaded again in full.
- **No per-user access control.** Anyone with the connection string (or the S3 credentials) reaches every share in the account or bucket.
- **`gc` safety:** run it when no one else is syncing. A sync that starts at the same moment can reuse a stored file that `gc` is about to delete.
- **Interrupted first uploads:** if the first `mysync sync` after `init` is interrupted, the files it had uploaded stay in the share without being part of any revision; the next `sync` reuses them, and `gc` removes any that are no longer needed.

## Develop

Contributions are welcome: [`CONTRIBUTING.md`](CONTRIBUTING.md) covers setup, tests, where a change goes, and pull requests.

Requires the .NET 10 SDK and Node (for Nx; see `.nvmrc`). `CLAUDE.md` describes the architecture and the rules for changing it.

```bash
npm install
npx nx build mysync
npx nx run-many -t test --projects=tag:type:unit-test,tag:type:architecture-test
npx nx run-many -t test --projects=tag:type:integration-test,tag:type:e2e-test   # real test storage: docs/ci-storage.md
dotnet run --project apps/mysync -- self-check --verbose
npx nx publish mysync --rid=osx-arm64          # single-file binary in out/osx-arm64
```

- **The publication page** (`apps/mysync-site`, React): `npm run site` shows it with a mocked share; `apps/mysync-site/README.md` describes it.
- **Storage tests run against real storage**, a test-only Azure account and a test-only S3 bucket; there is no emulator. CI runs them on every push to `main` with the repository secrets in [docs/ci-storage.md](docs/ci-storage.md), which also explains how to run them yourself. Without those settings, the tests that need storage skip.
- **Large shares:** the *Large share tests* workflow (manual, and weekly) runs a 300 MB file and a 5,000-file share on both providers.
- **Releases** are cut by pushing a `mysync-<version>` tag after bumping `<Version>` in `Directory.Build.props` (`CLAUDE.md` §16).
- **Forks** can publish their own releases: generate a key (`openssl ecparam -name prime256v1 -genkey -noout -out key.pem`), add its contents as the repository secret `MYSYNC_RELEASE_SIGNING_KEY`, and push a tag. Binaries built that way update from the fork and trust only its key. If you host the install scripts yourself, change the repository and public key at the top of each.
