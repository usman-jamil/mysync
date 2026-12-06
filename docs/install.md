[mysync](../README.md) › [Contents](../README.md#contents) › Install

# Install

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

## What the install script does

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

## Install options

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

## Coming from 0.3.0 or earlier

Those versions have no `update` command. Run the install script once on each machine; from then on, use `mysync update`.

If you had put mysync in `/usr/local/bin` by hand, either delete that copy (`sudo rm /usr/local/bin/mysync`) or make sure `~/.local/bin` comes first on your `PATH`. Otherwise the old copy keeps running. `command -v mysync` shows which one runs.

## Install by hand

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

The public key is [`tools/release/mysync-release-signing.pub.pem`](../tools/release/mysync-release-signing.pub.pem). The binaries themselves aren't code-signed, so a browser download triggers the OS warning:
- **macOS** quarantines it; clear that once with `xattr -d com.apple.quarantine ~/.local/bin/mysync`.
- **Windows** SmartScreen warns the first time; choose *More info* → *Run anyway*. On Windows, unzip the archive and put `mysync.exe` in a folder on your `PATH`; `(Get-FileHash mysync-<version>-win-x64.zip).Hash` should match its line in `SHA256SUMS.txt`.

## Uninstall

Delete the binary: `~/.local/bin/mysync`, or `%LOCALAPPDATA%\Programs\mysync` on Windows (and remove that folder from your user `PATH`). mysync installs nothing else. Synced folders keep their files and their `.mysynctool` state.

---

[Contents](../README.md#contents) · [Updating](updating.md) →
