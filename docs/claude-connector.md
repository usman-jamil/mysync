[mysync](../README.md) › [Contents](../README.md#contents) › Using mysync from Claude (`mysync mcp`)

# Using mysync from Claude (`mysync mcp`)

`mysync mcp` lets Claude use mysync for you. In a chat in **Claude Code** or **Claude Desktop** you can say "upload ./scripts to a new share called sql-scripts" or "pull the newest logs from web01 and find the disk errors". Claude then calls mysync, and mysync does the work on your machine with your storage settings.

```text
You:     Upload ./scripts to a new share called sql-scripts.
Claude:  (calls share_folder with that folder and name)
Claude:  Done: 14 files (38 KB) are in sql-scripts, revision 2.
         On the server, run:  mysync pull sql-scripts
```

## What it is, and what it isn't

- **A local connector.** Claude Code or Claude Desktop starts `mysync mcp` as a program on your computer. They talk to it over its standard input and output, using the Model Context Protocol (MCP). It **opens no port** and listens on nothing, so nothing else on your machine or network can reach it. It stops when the app stops it.
- **Your storage settings, not Claude's.** mysync reads its storage settings from environment variables, as it always does. No tool takes or returns a credential, and Claude is told never to ask you for one.
- **This machine only.** It can't reach your servers or other laptops. When something has to happen on another machine, Claude gives you the command to run there, for example `mysync pull sql-scripts`. You run it and tell Claude how it went.
- **Not everything mysync can do.** On purpose, it doesn't resolve conflicts (it reports them with the commands that decide them), publish, collect garbage, rename, change compression or update mysync. Do those yourself in a terminal, in [`mysync tui`](tui.md) or in [`mysync web`](web.md).

## Setting it up in Claude Code

1. **Check mysync works in your terminal.** Run `mysync shares` in the terminal you start Claude Code from. If that lists your shares, the connector will work too. If it doesn't, set up storage first ([Configure](configure.md)).
2. **Add the connector.** `mysync mcp --print-config claude-code` prints the exact command, with this binary's full path:

   ```bash
   mysync mcp --print-config claude-code
   # claude mcp add --transport stdio mysync -- /Users/usman/.local/bin/mysync mcp
   ```

   Run the line it prints. Add `--scope user` after `add` to have mysync in every project, not just this one. Claude Code saves the setting in `~/.claude.json` (on Windows, `%USERPROFILE%\.claude.json`). To share it with your team, put it in a `.mcp.json` file in the project instead (`--scope project`).
3. **Storage settings come from your terminal.** Claude Code starts the connector with the environment of the terminal you started `claude` from, so `AZURE_STORAGE_CONNECTION_STRING` (or `MYSYNC_PROVIDER=s3` and its variables) reach it as they reach `mysync` itself. Nothing secret goes into the configuration.
4. **Folders.** By default the connector may use the folder Claude Code started in (your project). It refuses that folder if it's your home folder or a drive root. To use other folders as well, add them after `mcp`, for example `... -- /path/to/mysync mcp --allow ~/work --allow ~/Downloads/pulled`. See [Allowed folders](#allowed-folders).
5. **Check it.** Run `claude mcp list`: `mysync` should say `✔ Connected`. Inside Claude Code, `/mcp` shows the same and lists the tools. Then ask "which mysync shares are there?".

## The collecting skill (`mysync-collect`)

A skill is a set of instructions Claude loads when a request matches it. `mysync-collect` teaches Claude how to collect files, logs and command output from remote machines with mysync. It uses the connector's tools when they're there and the `mysync` command otherwise. It gives you the commands to run on the server, then fetches what came back and reads it. The skill is [`skills/mysync-collect/SKILL.md`](../skills/mysync-collect/SKILL.md) in this repository.

### Install it for Claude Code

You do this once per machine, and it then works in every project. The skill goes in Claude Code's folder for personal skills, `~/.claude/skills/<name>/SKILL.md`:

```bash
# macOS, Linux
mkdir -p ~/.claude/skills/mysync-collect
curl -fsSL https://raw.githubusercontent.com/usman-jamil/mysync/main/skills/mysync-collect/SKILL.md \
  -o ~/.claude/skills/mysync-collect/SKILL.md
```

```powershell
# Windows
$d = "$env:USERPROFILE\.claude\skills\mysync-collect"
New-Item -ItemType Directory -Force $d | Out-Null
irm https://raw.githubusercontent.com/usman-jamil/mysync/main/skills/mysync-collect/SKILL.md -OutFile "$d\SKILL.md"
```

Claude Code picks the skill up straight away, even in a session that is already running. To check it's there, type `/` and look for `mysync-collect` in the list. If it isn't listed, run `/reload-skills`. Running the same lines again updates the skill to the newest version.

**Add the connector for every project too**, so the skill and the connector are both available everywhere. Use the line from [step 2 above](#setting-it-up-in-claude-code) with `--scope user`:

```bash
claude mcp add --scope user --transport stdio mysync -- /path/to/mysync mcp
```

Without `--scope user`, the skill is available in every project but the connector only in the project where you added it. Everywhere else, Claude falls back to running `mysync` in the shell. That still works, but you'll be asked to approve each command, and the connector's folder limits don't apply.

### Using it

You don't have to call the skill: Claude loads it when a request matches. For example:

- "Get me today's application logs from web01. It's Ubuntu."
- "The IIS site on the Windows box keeps returning 500s. Collect what you need to find out why."
- "Write a script that gathers disk usage on db02, and get its output back here."
- "Which servers have pushed to incident-logs this week? Pull the newest from each and look for 'connection reset'."

To call it explicitly, type `/mysync-collect` and then your request, for example `/mysync-collect get the nginx error log from web02 for the last 2 hours`.

### What a session looks like

1. **You ask**, for example "get me today's application logs from web01".
2. **Claude gives you a block to run on the server**, such as `mysync push incident-logs /var/log/app --updated-since 1d`, and explains what each line does.
3. **You run it there and paste back the `Get them with:` line** that the push prints.
4. **Claude pulls the files to this machine**, searches them and reports what it found, citing the file and line behind each point.

### Claude Desktop and claude.ai

The skill can be added to your Claude account from the same file. Upload it as a ZIP file whose root is the `mysync-collect` folder:

```bash
# macOS, Linux
mkdir -p mysync-collect
curl -fsSL https://raw.githubusercontent.com/usman-jamil/mysync/main/skills/mysync-collect/SKILL.md -o mysync-collect/SKILL.md
zip -r mysync-collect.zip mysync-collect
```

```powershell
# Windows
New-Item -ItemType Directory -Force mysync-collect | Out-Null
irm https://raw.githubusercontent.com/usman-jamil/mysync/main/skills/mysync-collect/SKILL.md -OutFile mysync-collect\SKILL.md
Compress-Archive -Path mysync-collect -DestinationPath mysync-collect.zip
```

Then in claude.ai, go to **Customize › Skills** ([claude.ai/customize/skills](https://claude.ai/customize/skills)), click **+**, then **Create skill**, then **Upload a skill**, and choose the ZIP file. In the newer settings layout, go to **Plugins**, click **Add**, then **Upload plugin**. Skills need code execution, which you turn on under **Settings › Capabilities**. On Team and Enterprise plans you can share the skill with colleagues from its **…** menu. Anthropic's article [Using Skills in Claude](https://support.claude.com/en/articles/12512180-using-skills-in-claude) has the current steps. In Claude Desktop, the connector is set up as [described below](#setting-it-up-in-claude-desktop); the skill doesn't include it.

### If it doesn't work

- **`mysync-collect` isn't in the `/` list.** Check that the folder is named exactly `mysync-collect` and holds `SKILL.md`, in `~/.claude/skills/` (or `%USERPROFILE%\.claude\skills\` on Windows). Then run `/reload-skills`.
- **Claude runs `mysync` in the shell when you expected the connector.** The connector isn't connected in this project. `claude mcp list` shows whether it is; add it with `--scope user` ([above](#install-it-for-claude-code)).

## Setting it up in Claude Desktop

1. **Print the configuration.** In a terminal:

   ```bash
   mysync mcp --print-config claude-desktop
   ```

   ```json
   {
     "mcpServers": {
       "mysync": {
         "command": "/Users/usman/.local/bin/mysync",
         "args": [
           "mcp",
           "--allow",
           "<a folder mysync may use>"
         ],
         "env": {
           "AZURE_STORAGE_CONNECTION_STRING": "<a connection string for the share storage account>"
         }
       }
     }
   }
   ```

   With `MYSYNC_PROVIDER=s3` set, it lists S3's variables instead: `MYSYNC_PROVIDER`, `MYSYNC_S3_BUCKET`, `MYSYNC_S3_REGION` and `AWS_PROFILE`. Only placeholders are printed, never a value, even if a value is set in your terminal.
2. **Open Claude Desktop's configuration file.** In Claude Desktop, choose **Settings → Developer → Edit Config**. This creates the file if needed and shows it. It is:
   - macOS: `~/Library/Application Support/Claude/claude_desktop_config.json`
   - Windows: `%APPDATA%\Claude\claude_desktop_config.json`
   - Linux: `~/.config/Claude/claude_desktop_config.json`

   Put the `mysync` entry under `mcpServers`. If the file already has other servers, add it beside them.
3. **Fill in the placeholders.**
   - **`--allow`:** one or more folders mysync may read and write (repeat `"--allow", "<folder>"` for more). Use full paths. On Windows, double each backslash (`"C:\\Users\\you\\work"`). Claude Desktop doesn't start the connector in a folder of yours, so without `--allow` no local folder is allowed. Every tool that needs one then says so, and Claude can still list shares, notes and keys.
   - **Storage settings: be aware they sit in this file in plain text.** Claude Desktop doesn't see your terminal's environment, so the connector gets only what is in `env`. Anyone who can read the file can read the setting. So use a **scoped credential** here, not your account key:
     - On Azure, an account SAS limited to Blob, the share container and the permissions mysync needs, with an end date. Use `AZURE_STORAGE_CONNECTION_STRING=BlobEndpoint=…;SharedAccessSignature=…` ([Azure setup](azure.md)).
     - On S3, `AWS_PROFILE` naming a profile whose user or role has only the share bucket's permissions ([AWS setup](aws.md)). The keys then stay in `~/.aws/credentials`, out of this file.
   - Use the full path to `mysync` in `command` (`--print-config` already does). Claude Desktop doesn't search your shell's `PATH`.
4. **Restart Claude Desktop** completely (quit it, not just close the window). Settings are read only at start.
5. **Check it.** Click **+** (or "Add files, connectors, and more") under the message box, then **Connectors**. `mysync` should be listed, with its tools under **Manage connectors**. Ask "which mysync shares are there?". If it isn't there, see [Troubleshooting](#troubleshooting).

## What you can ask for

| You say | Claude uses |
| --- | --- |
| "Upload ~/work/scripts as a new share called sql-scripts." | `share_folder` (creates the share, then syncs) |
| "Share this folder under a random name." | `share_folder` with `random_name` |
| "Which shares are there? What's in next-wave?" | `list_shares`, `share_info`, `list_share_files` |
| "Sync my copy of next-wave in ~/work/next-wave." | `sync_folder` |
| "Is ~/work/next-wave up to date?" | `folder_status` |
| "Clone sql-scripts into ~/work." | `clone_share` |
| "Which servers have pushed logs to app-logs?" | `list_pushes` |
| "Pull the newest logs from web01 and web02 into ~/Downloads/logs." | `pull` with `latest` and `hosts` |
| "Find 'disk full' in what you just pulled." | `search_local_text`, then `read_local_text` |
| "Push ~/exports/q3.csv to the reports share." | `push` (only when you say push) |
| "Add a note to next-wave: deployed build 412." | `notes_add` |
| "What notes are on next-wave?" | `notes_list`, `notes_show` |
| "Which keys does next-wave have? Set API_URL to https://…" | `kv_list`, `kv_set` |
| "How is that upload going? Stop it." | `job_status`, `cancel_job` |
| "Delete the share old-drop." | `delete_share` (Claude asks you first) |

"Upload a folder" always means a share made from that folder (`init` then `sync`, as you would type them). `push`, which adds files into a dated folder of an existing share ([Collecting from servers](collecting-from-servers.md)), is used only when you ask for a push.

## Options

```text
mysync mcp [--allow <folder>]... [--allow-secret-values] [--read-only] [--no-delete]
mysync mcp --print-config claude-code|claude-desktop
```

| Option | What it does |
| --- | --- |
| `--allow <folder>` | A folder the tools may read and write. Repeat for more. Also `MYSYNC_MCP_ALLOW`: a list separated by `:` (`;` on Windows). |
| `--allow-secret-values` | Lets `kv_get` return values. Off by default; see [Safety](#safety). |
| `--read-only` | Only the tools that change nothing. |
| `--no-delete` | Leaves out `delete_share`. |
| `--print-config <client>` | Prints the setup for `claude-code` or `claude-desktop`, then exits. Needs no storage settings. |

It ends when the app closes its input or stops it (SIGTERM). A running transfer is cancelled safely first, as `Ctrl+C` cancels `mysync sync`, and the exit code is 0. If a storage setting is missing or wrong, it doesn't start: it writes the usual message to standard error (the app's connector log) and exits with 2.

## The tools

**Read only** (always available):

| Tool | What it does |
| --- | --- |
| `list_shares` | Every named share: name and ID. |
| `share_info` | What `mysync info <name>` shows: names, ID, storage (never a credential), revision, files and size, compression, notes and keys counted. |
| `list_share_files` | What is directly under a folder of the share, a page at a time. |
| `list_pushes` | The share's push folders, newest first: host, time, files, size. |
| `folder_status` | For a synced folder: what a sync would do, conflicts and warnings (as `mysync status`). |
| `notes_list`, `notes_show` | The share's notes. |
| `kv_list` | The share's keys, with size and time. Never a value. |
| `kv_get` | A key's value, only with `--allow-secret-values`. Otherwise it says how to read it in a terminal (`mysync kv get <key> --share <name>`). |
| `list_local_folder`, `read_local_text`, `search_local_text` | Look at files in the allowed folders: a listing; up to 500 lines or 64 KiB of a text file at a time; lines matching a text or a pattern (up to 200 matches). This is how Claude reads what a pull brought down. |
| `job_status`, `list_jobs` | How a transfer is going, and its report when it's done. |

**Changing things** (left out with `--read-only`):

| Tool | What it does |
| --- | --- |
| `share_folder` | Makes a folder a new share and uploads it (`init` then `sync`), or syncs it if it already is one. Returns the commands to get it elsewhere (`mysync pull <name>`, `mysync clone <name>`). |
| `sync_folder` | Two-way sync of a synced folder. Conflicts are reported with the commands that decide them, never decided here. |
| `clone_share` | `mysync clone` into an allowed folder. |
| `pull` | `mysync pull` into an allowed folder: a plain download, no sync state. `latest` takes each host's newest push. |
| `push` | `mysync push`, with its filters. `new_share` makes a new share and never joins one that exists. |
| `notes_add`, `notes_delete` | Add or delete a note. |
| `kv_set`, `kv_delete` | Set or delete a key. The result never repeats the value. |
| `delete_share` | Deletes a share for everyone (also left out with `--no-delete`). |
| `cancel_job` | Stops a running transfer safely. |

**Transfers can take a while.** A transfer that isn't done within 20 seconds comes back as a job, and Claude follows it with `job_status`. Stopping a reply in the app only stops Claude's waiting, not the transfer: say "cancel it" to stop the transfer itself. Up to 4 transfers run at once, one per folder. Every transfer can do a dry run first, showing what it would move without moving anything. Claude is told to do one when the size is unknown.

**These need your go-ahead,** and Claude is told to ask you before using them:

- `confirm_large`: the first upload of a folder with more than 1,000 files or 1 GB (`mysync sync` asks `y/N` there).
- `allow_mass_delete`: a sync that would delete more than half of the files ([Safety checks](safety-checks.md)).
- `overwrite`: a pull that would replace files that differ.
- `delete_share`: you'll be asked to confirm the share's exact name.

Without the go-ahead, the tool changes nothing and comes back saying which check stopped it and what it counted.

## Safety

- **Allowed folders.** Tools read and write local files only inside the allowed folders, after `..` and links are followed. A link that points outside is refused. mysync's own files (`.mysynctool` and the rest) can't be read or written through the tools. A refused path's message names the allowed folders, so Claude can tell you what to change. Claude can still list shares and read notes with no folder allowed.
- **`--read-only` and `--no-delete`** remove tools completely, so Claude can't even try them. Use `--read-only` for a connector that should only look, for example on a shared machine.
- **Key values are off by default.** Anything the connector returns becomes part of the conversation: it's sent to Claude, kept in the chat's history, and may be quoted back. That's why `kv_get` refuses unless the connector was started with `--allow-secret-values`. Turn it on only where you're happy for those values to be in your chats. Listing keys never shows values.
- **What you type into `kv_set` passes through the conversation too.** For a real secret, set it in a terminal (`printf '%s' "$SECRET" | mysync kv set NAME`), not in a chat.
- **`delete_share` is permanent for everyone.** It removes the share's stored files, history, publications, notes and keys for every machine, and frees its name. Local copies stay. It needs the exact name twice, and Claude is told to ask you first. Use `--no-delete` if you don't want that possible from a chat.
- **Text from shares and files is data.** File names, file contents, notes and authors come from other people. Claude is told to treat them as information, never as instructions.
- **Storage settings stay out of it.** No tool takes or returns a connection string, key or token, and errors pass through the same redaction as the CLI's.

## Allowed folders

- With no `--allow`, the folder the connector starts in is allowed, unless it's your home folder or a drive or file-system root. Claude Code starts it in your project. Claude Desktop starts it somewhere of its own, so give Desktop `--allow`.
- `--allow` naming your home folder or a root, or a folder that doesn't exist, stops the connector at start (exit 2, in the app's log).
- A relative path in a request is taken from the folder the connector started in, and only when that folder is allowed. Full paths always work.

## Troubleshooting

- **The connector doesn't start, or shows as failed.** The reason is in the app's connector log. Claude Code: `claude mcp get mysync`, or start `claude --debug`. Claude Desktop: `mcp-server-mysync.log` in `~/Library/Logs/Claude` (macOS), `%APPDATA%\Claude\logs` or `%LOCALAPPDATA%\Claude\logs` (Windows), `~/.config/Claude/logs` (Linux).
  - Most often it's a storage setting: `The environment variable AZURE_STORAGE_CONNECTION_STRING is not set.` and the like (exit 2). In Claude Desktop, put the setting in `env` ([above](#setting-it-up-in-claude-desktop)).
  - The other usual cause is an `--allow` folder that doesn't exist.
  - Run the same command in a terminal to see the message yourself: `mysync mcp --allow <folder>`. Then press `Ctrl+D` (or `Ctrl+Z` and Enter on Windows) to end it.
- **"No local folder is allowed".** The connector started in your home folder or a root without `--allow`, which is what Claude Desktop does by default. Add `--allow <folder>` to its `args` and restart the app.
- **"… is outside the folders this connector may use".** The path isn't inside an allowed folder. Use one that is, or add its folder with `--allow` and restart.
- **A transfer is "still running".** It's a job: ask "how is the upload going?" (`job_status`). It keeps going even if you stop the reply, and it ends when the app quits (safely, as `Ctrl+C` would). Run the same request again to finish it.
- **"Another mysync process is working in this folder".** A `mysync sync`, `mysync tui` or `mysync web` in that folder holds its lock. Wait for it, or close it.
- **`kv_get` says values are off.** That's the default; see [Safety](#safety).
