[mysync](../README.md) › [Contents](../README.md#contents) › Platform notes

# Platform notes

- **Names that differ only in case** (`Foo.txt` and `foo.txt`) can't both exist on Windows or a default macOS volume. There, neither is downloaded, and both are reported. On Linux they're fine.
- **Names Windows can't hold** (`a:b`, `CON`, a trailing dot) are skipped on Windows with a warning.
- **Long paths** over 260 characters need long-path support enabled on Windows.
- **Symlinks and junctions** are not synced (v1). They are skipped with a warning.
- **The executable bit** syncs between Linux and macOS. Windows can't see it, so a Windows machine keeps what the share says and never strips it from a script.
- **File contents are synced byte for byte.** No line-ending conversion, ever.
- **Piping text into mysync from Windows PowerShell 5.1** (`notes add`, `kv set`): by default it sends text to other programs as ASCII, so every character beyond ASCII arrives as `?` (and with a code-page encoding set instead, mysync refuses the input as not UTF-8, exit 2). Run `$OutputEncoding = [Text.UTF8Encoding]::new()` first, or use `--file`. PowerShell 7 sends UTF-8; cmd passes a file's bytes through as they are.
- **Piping a command's output into `mysync push --stdin` from Windows PowerShell 5.1** pushes text, not the bytes the command wrote: 5.1 decodes the output, re-encodes it (`?` beyond ASCII by default) and ends every line with CRLF, and its `>` writes UTF-16. Let cmd carry the bytes: `cmd /c "collect 2>&1 | mysync push incident-logs --stdin run.log"`, or `cmd /c "collect > run.log 2>&1"` then `mysync push incident-logs run.log`. PowerShell 7.4 and later pass bytes between programs unchanged, except with `2>&1`, which turns both streams into lines of text ([Sending a command's output](collecting-from-servers.md#sending-a-commands-output)).
- **File names are Unicode-normalized (NFC)**, so a name typed on a Mac matches the same name typed on Windows or Linux.

---

← [What mysync keeps in the folder](folder-state.md) · [Contents](../README.md#contents) · [Limits (v1)](limits.md) →
