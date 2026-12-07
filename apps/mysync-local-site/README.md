# mysync-local-site

The page of `mysync web`: the same folder, the same features as `mysync tui`, in a browser on the
same machine. React 19 + TypeScript, built with Vite. The production build is embedded in the
mysync binary (`libs/mysync/local-site-assets`) and served by its local server
(`libs/mysync/local-site-host`) on `127.0.0.1`.

The page has no data of its own. It talks only to that server:

| Route | What |
|---|---|
| `GET /api/state` | Everything on screen: the share, the status (every entry), the running job, the last outcome, the activity list |
| `GET /api/events` | Server-sent events: a snapshot first, then `job`, `phase`, `planned`, `progress`, `file-started`, `file-finished`, `notes-changed`, `publications-changed` |
| `POST /api/rescan`, `sync`, `resolve`, `push`, `publish`, `unpublish`, `cancel`, `quit` | Start a job (202), or the error (409 while one runs) |
| `GET /api/diff`, `publications`, `notes`; `POST /api/notes`, `notes/delete` | Read-only lists and the notes, never on load: only when their screen opens |
| `GET /api/download?path=` | The share's version of a file: a plain link, the browser saves it |

Every POST carries `X-MySync: 1` and the page's Origin, which the server requires. The JSON shapes
are `src/api/types.ts`, mirroring `libs/mysync/local-site-host/Json/Dtos.cs`: change both together.

## How it is built

- `src/api/store.ts`: a pure reducer from the snapshot and events to the page's state; after a job
  ends (and on `*-changed`) the page reads `/api/state` again for the activity list.
- `src/lib/tree.ts`: the entries as a folder tree with rolled-up counts, built once per status, so
  100,000 entries stay smooth; the list is `site-ui`'s virtualized `FileTable`.
- `src/lib/keys.ts`: the one key table. The keyboard handler, the help dialog (`?`) and the parity
  test (`keys.spec.ts`, against `TuiParity.cs` and `LocalSiteParity.cs`) all read it, so the page
  reaches every session capability `mysync tui` does.
- Nothing starts a job except its button (or key); confirmations (mass delete, a large first upload,
  unpublish, deleting a note, quitting during a job) put Cancel first and act only on their button.

## Look

Everything visual comes from `@mysync/site-ui` (tokens, page layout, the file list, the controls
from `@mysync/site-ui/controls`) and `@mysync/site-icons`. `src/styles.css` holds layout only:
`tools/design.spec.mts` fails on any colour, radius, shadow or font literal. Every status has an
icon and a word on its side's tint (`--status-here`, `--status-share`, `--status-conflict`,
`--status-quiet`).

## Build output contract

`nx build mysync-local-site` writes `dist/apps/mysync-local-site/` with exactly `index.html`,
`assets/app.js`, `assets/app.css` and `assets/THIRD-PARTY-NOTICES.txt` (`tools/build-plugins.mts`,
over the shared `tools/site-build`). `index.html` loads the app by relative URLs and carries the
Content-Security-Policy meta, which must equal the header the server sends
(`SecurityMiddleware.ContentSecurityPolicy`; checked here and in `MySync.LocalSiteAssets.UnitTests`):
the publication page's policy plus `connect-src 'self'` and `frame-ancestors 'none'`.

## Working on it

```bash
nx run-many -t lint,typecheck,test,build -p mysync-local-site
nx build mysync          # builds both pages, then the CLI that embeds them
```

The tests (Vitest, jsdom, Testing Library) mock the server (`src/testing/server.ts`: routes for
`fetch`, an `EventSource` the test drives) and never touch a real one; the end-to-end tests of
`mysync web` run the real binary.
