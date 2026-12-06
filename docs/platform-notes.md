[mysync](../README.md) › [Contents](../README.md#contents) › Platform notes

# Platform notes

- **Names that differ only in case** (`Foo.txt` and `foo.txt`) can't both exist on Windows or a default macOS volume. There, neither is downloaded, and both are reported. On Linux they're fine.
- **Names Windows can't hold** (`a:b`, `CON`, a trailing dot) are skipped on Windows with a warning.
- **Long paths** over 260 characters need long-path support enabled on Windows.
- **Symlinks and junctions** are not synced (v1). They are skipped with a warning.
- **The executable bit** syncs between Linux and macOS. Windows can't see it, so a Windows machine keeps what the share says and never strips it from a script.
- **File contents are synced byte for byte.** No line-ending conversion, ever.
- **Piping text into mysync from Windows PowerShell 5.1** (`notes add`, `kv set`): by default it sends text to other programs as ASCII, so every character beyond ASCII arrives as `?` (and with a code-page encoding set instead, mysync refuses the input as not UTF-8, exit 2). Run `$OutputEncoding = [Text.UTF8Encoding]::new()` first, or use `--file`. PowerShell 7 sends UTF-8; cmd passes a file's bytes through as they are.
- **File names are Unicode-normalized (NFC)**, so a name typed on a Mac matches the same name typed on Windows or Linux.

---

← [What mysync keeps in the folder](folder-state.md) · [Contents](../README.md#contents) · [Limits (v1)](limits.md) →
