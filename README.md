# DayDropCal

An open-source, installable Advent-style countdown calendar for sharing little surprises, messages, and activities. Built with Vue 3, TypeScript, Vite, and ASP.NET Core on .NET 10.

**Project status:** Public demo and private-mode calendar studio. Blob-backed accounts, passwordless email sign-in, role isolation, durable progress, test clocks, visual draft/publish authoring, private photos, galleries, rich text and email-gated reveals are implemented. Gift email, in-app local-time reminders, Web Push and an authenticated fictional Azure preview are implemented. Complete real email provider and physical-device notification checks before a family launch.

## Try DayDropCal

Visit [daydropcal.com](https://daydropcal.com) for the project introduction or [open the public demo](https://daydropcal.com/demo). The hosted demo uses fictional content; the open-source software can be self-hosted for a private family calendar.

## Try the demo locally

The demo is entirely fictional, does not need any cloud credentials, and fixes its date at December 12, 2026. Doors 1–12 can be opened; the later doors remain locked. Try day 4 for a simulated shipping email, day 5 for trivia and a non-redeemable sample gift, days 6 and 9 for photo slideshows followed by a poll or trivia, day 7 for a gated photo memory, and days 8–12 for fictional gift email, copyable codes, a hidden gift clue and a multi-step challenge. All photos are original AI-generated fictional scenes, and no actual email is sent or gift code can be redeemed. Riddles tolerate capitalization, punctuation, accents, and small spelling mistakes (very short answers are matched exactly after normalization). Each browser has its own temporary progress, which can be reset in Settings. Progress expires after 24 hours or when the server restarts or scales to zero. Older demo sessions may also be evicted when the demo reaches capacity.

### Docker (one command)

```sh
docker compose up --build
```

Visit [http://localhost:8080](http://localhost:8080) for the introduction or [http://localhost:8080/demo](http://localhost:8080/demo) for the calendar. Stop with `docker compose down`.

### Run from source

Requirements: .NET 10 SDK and Node.js 24 (with npm).

Terminal 1:

```sh
Calendar__Mode=Demo dotnet run --project backend/DayDropCal.Api --urls http://localhost:5080
```

Terminal 2:

```sh
cd frontend
npm ci
npm run dev
```

Open [http://localhost:5173](http://localhost:5173). Vite proxies API requests to .NET. For installation and service worker testing, use the production build via Docker rather than the development server.

## Validate changes

```sh
npm ci --prefix frontend
npm run validate-content --prefix frontend
npm run build --prefix frontend
dotnet build backend/DayDropCal.slnx
dotnet test --project backend/DayDropCal.Tests/DayDropCal.Tests.csproj
```

With the built demo running at port 8080:

```sh
python3 scripts/smoke-test.py http://localhost:8080
```

### Live browser integration tests

The Playwright runner exercises the public fictional demo and an authenticated fictional Preview deployment. It creates two QA-only test recipients and 24 distinct door combinations for each, covering automatic and manual email, ordered and independent gates, wrong answers, hints, exhausted attempts, rich text, images, galleries, gifts, repeated sends, persistence, simulated dates, and browser connection recovery. It never uses a real family calendar.

Install Chromium with `npm exec --prefix frontend -- playwright install chromium`, or set `COUNTDOWN_CHROME_PATH` to an installed Chrome binary. Set `COUNTDOWN_DEMO_URL` to the demo origin. To run the private matrix as well, set `COUNTDOWN_PREVIEW_URL`, `COUNTDOWN_ADMIN_LINK_FILE` (a private file containing a fresh fictional administrator sign-in link), `COUNTDOWN_ADMIN_STATE` (a private path for captured test browser sessions), and `COUNTDOWN_PUBLISHED_SNAPSHOT` (a private local snapshot of the current published season JSON). Keep these files in an ignored directory such as `.local/`. The runner refuses to publish if the current draft differs from that snapshot. It preserves other recipients and resets its own QA calendars on repeat runs.

```sh
npm run test:e2e --prefix frontend
```

Set `COUNTDOWN_REUSE_QA=1` to rerun already-published QA fixtures without re-authoring them. `COUNTDOWN_TEST_DAYS=3,7,15` selects a subset of the private matrix. The default runs all 24 doors on both test calendars. Set `COUNTDOWN_STUDIO=1` to also create and publish a QA-only calendar through the visual editor, or add `COUNTDOWN_STUDIO_ONLY=1` to run just that authoring scenario. For additional browser engines, install them with Playwright and set `COUNTDOWN_BROWSER=webkit` or `firefox`.

### Private mode integration tests

CI starts a disposable Azurite Blob emulator and runs the private HTTP integration suite, including simultaneous magic-link exchange, role and recipient isolation, test clocks/reset, conditional progress updates, email gating and restart/revocation. To run it locally:

```sh
docker run --rm -d --name daydropcal-azurite -p 127.0.0.1:10000:10000 mcr.microsoft.com/azure-storage/azurite:3.35.0 azurite-blob --blobHost 0.0.0.0 --skipApiVersionCheck --silent
COUNTDOWN_BLOB_TEST_CONNECTION=UseDevelopmentStorage=true dotnet test --project backend/DayDropCal.Tests/DayDropCal.Tests.csproj
docker stop daydropcal-azurite
```

Use a fresh, disposable emulator for these tests. The optional live Azure adapter smoke test requires a dedicated disposable storage account and `COUNTDOWN_AZURE_BLOB_TEST_URI`; it uses Azure CLI identity rather than shared keys.

### Try private sign-in locally

```sh
docker compose -f compose.private-test.yaml up --build
```

Open [http://localhost:8082/admin/login](http://localhost:8082/admin/login) and request a link for `admin@example.test`. This explicit Development-only loopback mode writes fictional email to a local mailbox inside the container, never to the internet. Inspect it with `docker compose -f compose.private-test.yaml exec private-test ls /tmp/daydropcal-test-mail`, then read the named JSON file using `cat` through the same command. Open the captured link and confirm. Create a fictional test recipient in the Recipients tab, then open Calendar studio and create its 24 days. Stop with `docker compose -f compose.private-test.yaml down`.

### Calendar studio

Choose a recipient and day and assemble ordered blocks using the visual editor. Add messages, photos, galleries, links, trivia, polls, riddles, gifts, emails and reveal headings. Formatting controls add rich text; the preview shows the rendered result. Drag or use the move buttons to reorder, select prior-block prerequisites, copy days or whole calendars, and fill empty days with reusable content. Gift codes must be assigned independently and are never copied. The dashboard resizes uploaded photos to JPEG in-browser, removing original metadata; private Blob media is served only to an authorized administrator or a recipient who can see that exact block on an available day.

Save drafts without publishing; preview gates using simulated completed challenges/email sends (no real messages or progress changes). Publish checks all 24 days of each included calendar, references, gift ownership, uploaded media, draft/publication versions and frozen days. Previously available live days and opened test days cannot be changed. A test calendar can be reset for further experiments. Private JSON import/export contains content and gift assignments, not image bytes; keep exports local/private and use the same media storage when importing.

## How it works

- `frontend/` — Vue routes, calendar/story views, lazy-loaded visual admin studio, installable web app shell. The service worker caches only public app assets, never API responses.
- `backend/DayDropCal.Core/` — typed content definitions, season validation, date availability, challenge rules and explicit safe projections.
- `backend/DayDropCal.Api/` — same-origin HTTP API, independent demo and private modes, Blob persistence, magic links, admin account management, email sender, and static hosting.
- `backend/DayDropCal.Tests/` — core rules and private-mode integration tests.
- `content/` — versioned JSON Schema and the fictional, 24-door demo season. The server also validates semantic rules not expressible by the schema.
- `infra/` — deployment notes for separate public and private environments.

The browser receives only the blocks it is allowed to see. Earlier challenge completion unlocks dependent blocks. The server checks availability, accepts and records challenge responses, and returns an updated projection. Gift assignment and answer keys remain server-side. See [the example season](content/examples/demo-season.json) for the ordered block format.

## Hosting and private data

The intended hosting is Azure Container Apps with a public demo hostname and a separately configured private family hostname; the admin studio is available at `/admin` on the family hostname. The image requires an explicit `Calendar__Mode`: `Demo` (fictional, in-memory), `Private` (HTTPS, managed-identity Blob storage and Resend), `PrivateTest` (local-only Development, Azurite and a captured test mailbox), or `Setup` (an intentionally non-calendar placeholder for a reserved family hostname). For hosted instances, set `Calendar__PublicOrigin` to the final HTTPS origin so cookie and origin checks work through the managed ingress. See [deployment notes](infra/README.md).

Only reusable source, public assets, and invented examples belong in this repository. Keep actual calendar definitions, names, emails, private photos, gifts, credentials and deployment parameters in a separate private directory. Do not put real content in the demo image or fixtures. Private mode uses role-scoped email magic links and one private Blob account for content and state; the lightweight reminder worker sends email and Web Push for compatible iOS/iPadOS and Android devices. No separate job or database is required.

## License

[MIT](LICENSE).
