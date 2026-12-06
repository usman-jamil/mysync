[mysync](../README.md) › [Contents](../README.md#contents) › Develop

# Develop

Contributions are welcome: [`CONTRIBUTING.md`](../CONTRIBUTING.md) covers setup, tests, where a change goes, and pull requests.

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
- **Storage tests run against real storage**, a test-only Azure account and a test-only S3 bucket; there is no emulator. CI runs them on every push to `main` with the repository secrets in [ci-storage.md](ci-storage.md), which also explains how to run them yourself. Without those settings, the tests that need storage skip.
- **Large shares:** the *Large share tests* workflow (manual, and weekly) runs a 300 MB file and a 5,000-file share on both providers.
- **Releases** are cut by pushing a `mysync-<version>` tag after bumping `<Version>` in `Directory.Build.props` (`CLAUDE.md` §16).
- **Forks** can publish their own releases: generate a key (`openssl ecparam -name prime256v1 -genkey -noout -out key.pem`), add its contents as the repository secret `MYSYNC_RELEASE_SIGNING_KEY`, and push a tag. Binaries built that way update from the fork and trust only its key. If you host the install scripts yourself, change the repository and public key at the top of each.

---

← [Limits (v1)](limits.md) · [Contents](../README.md#contents)
