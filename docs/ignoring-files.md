[mysync](../README.md) › [Contents](../README.md#contents) › Ignoring files

# Ignoring files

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

---

← [Deleting a share](deleting-a-share.md) · [Contents](../README.md#contents) · [Safety checks](safety-checks.md) →
