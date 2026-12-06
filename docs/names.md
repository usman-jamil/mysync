[mysync](../README.md) › [Contents](../README.md#contents) › Names

# Names

Every share has a name, like `q3-report`, so you can type `mysync clone q3-report` on a server instead of a long share ID. Anywhere mysync asks for a share (`clone`, `info`, `delete`, `push`, `pull`, `--share`), the name and the share ID both work.

- **Required and unique.** `mysync init` uses the folder's name unless you give `--name`. No two shares can have the same name; mysync says which share already has it.
- **Lowercase letters, digits and `-`**, 3 to 40 characters, starting and ending with a letter or digit. Capitals are lowercased (`Q3-Report` is `q3-report`). A name can't look like a share ID.
- **`mysync shares`** lists every name with its share ID.
- **`mysync rename <name>`** gives a share a new name (the old one is freed), or names a share created by an older version of mysync.
- **Deleting a share frees its name**, whether you deleted it by name or by ID, so the name can be used again.
- **If creating a share was interrupted**, its name is taken but the share was never finished. `mysync shares` still lists it; `mysync delete <name> --yes` removes it and frees the name.
- **Storage lifecycle rules:** names are small blobs under `aliases/` in the container. A rule such as "delete blobs 90 days after creation" deletes them too: the name disappears from `mysync shares`, stops working, and someone else could claim it, while the share itself may live on. When you write lifecycle rules, include or exclude `aliases/` on purpose.

---

← [Commands](commands.md) · [Contents](../README.md#contents) · [Compression](compression.md) →
