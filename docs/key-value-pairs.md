[mysync](../README.md) › [Contents](../README.md#contents) › Key/value pairs

# Key/value pairs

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

---

← [Notes](notes.md) · [Contents](../README.md#contents) · [Deleting a share](deleting-a-share.md) →
