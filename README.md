<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="site-libs/icons/assets/logo/mark-dark.svg">
    <img src="site-libs/icons/assets/logo/mark-light.svg" width="112" height="112" alt="mysync logo: a folder with an up and a down arrow">
  </picture>
</p>

<h1 align="center">mysync</h1>

[![Release](https://img.shields.io/github/v/release/usman-jamil/mysync?display_name=release&label=release)](https://github.com/usman-jamil/mysync/releases/latest)
[![CI](https://github.com/usman-jamil/mysync/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/usman-jamil/mysync/actions/workflows/ci.yml)
[![Release build](https://github.com/usman-jamil/mysync/actions/workflows/release-mysync.yml/badge.svg)](https://github.com/usman-jamil/mysync/actions/workflows/release-mysync.yml)
[![.NET 10](https://img.shields.io/badge/.NET-10-512BD4)](https://dotnet.microsoft.com/)
[![Platforms](https://img.shields.io/badge/platforms-Windows%20%7C%20macOS%20%7C%20Linux-informational)](docs/install.md)

```text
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
- **Notes and key/value pairs** on each share, for what the team needs beside the files: "deployed to staging", a database password. See [Notes](docs/notes.md) and [Key/value pairs](docs/key-value-pairs.md).
- **Use it from Claude.** `mysync mcp` lets Claude Code or Claude Desktop list, upload, clone, sync, pull and push shares when you ask in a chat, from your own machine, with no port open. See [Using mysync from Claude](docs/claude-connector.md).
- **A Claude skill for collecting files and logs from servers.** See [The collecting skill](docs/claude-connector.md#the-collecting-skill-mysync-collect).
- **One self-contained binary** for Windows, macOS and Linux (x64 and arm64). Credentials come from environment variables only, and mysync never prompts for them.

> [!IMPORTANT]
> **Setting up storage for the first time?** Follow a step-by-step guide that creates everything from scratch, with least-privilege credentials:
>
> - **[Azure Blob Storage setup](docs/azure.md)**: the shares account, the publishing account, connection strings or SAS, and a check that it all works.
> - **[AWS S3 setup](docs/aws.md)**: the buckets, an IAM user limited to them, and the same checks. Then see [Using AWS S3](docs/configure.md#using-aws-s3).

## Contents

**Getting started**

- [Install](docs/install.md)
  - [What the install script does](docs/install.md#what-the-install-script-does)
  - [Install options](docs/install.md#install-options)
  - [Coming from 0.3.0 or earlier](docs/install.md#coming-from-030-or-earlier)
  - [Install by hand](docs/install.md#install-by-hand)
  - [Uninstall](docs/install.md#uninstall)
- [Updating](docs/updating.md)
- [Configure](docs/configure.md)
  - [Using AWS S3](docs/configure.md#using-aws-s3)
- [Quick start](docs/quick-start.md)

**Using mysync**

- [Commands](docs/commands.md)
- [Names](docs/names.md)
- [Compression](docs/compression.md)
- [Conflicts](docs/conflicts.md)
- [Notes](docs/notes.md)
- [Key/value pairs](docs/key-value-pairs.md)
- [Deleting a share](docs/deleting-a-share.md)
- [Ignoring files](docs/ignoring-files.md)
- [Safety checks](docs/safety-checks.md)
- [The terminal interface (`mysync tui`)](docs/tui.md)
- [The browser interface (`mysync web`)](docs/web.md)
- [Using mysync from Claude (`mysync mcp`)](docs/claude-connector.md)
  - [Setting it up in Claude Code](docs/claude-connector.md#setting-it-up-in-claude-code)
  - [The collecting skill (`mysync-collect`)](docs/claude-connector.md#the-collecting-skill-mysync-collect)
  - [Setting it up in Claude Desktop](docs/claude-connector.md#setting-it-up-in-claude-desktop)
  - [Safety](docs/claude-connector.md#safety)

**Servers and sharing**

- [Collecting from servers](docs/collecting-from-servers.md)
  - [One-time transfers](docs/collecting-from-servers.md#one-time-transfers)
  - [Choosing which files](docs/collecting-from-servers.md#choosing-which-files)
  - [Getting the data back](docs/collecting-from-servers.md#getting-the-data-back)
- [Just a copy](docs/just-a-copy.md)
- [Publishing a share](docs/publishing.md)
  - [Setting up publishing (once per team)](docs/publishing.md#setting-up-publishing-once-per-team)
  - [Publishing on AWS S3](docs/publishing.md#publishing-on-aws-s3)
  - [Using it](docs/publishing.md#using-it)

**Reference**

- [Scripting: `--json` and exit codes](docs/scripting.md)
- [What mysync keeps in the folder](docs/folder-state.md)
- [Platform notes](docs/platform-notes.md)
- [Limits (v1)](docs/limits.md)

**Contributing**

- [Develop](docs/develop.md)

**Storage setup**

- [Azure Blob Storage](docs/azure.md)
- [AWS S3](docs/aws.md)
- [Test storage and CI secrets](docs/ci-storage.md)
