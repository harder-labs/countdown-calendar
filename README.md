# Countdown Calendar

An open-source, installable Advent-style countdown calendar for sharing little surprises, messages, and activities. Built with Vue 3, TypeScript, Vite, and ASP.NET Core on .NET 10.

**Project status:** Initial working public demo. Private family accounts, durable cloud storage, authoring, media and reminder delivery are planned but not yet implemented. Do not use this version for real private content or gift codes.

## Try the demo locally

The demo is entirely fictional, does not need any cloud credentials, and fixes its date at December 5, 2026. Doors 1–5 can be opened; the later doors remain locked. Try day 3 for a poll and riddle, day 4 for a simulated email-gated reveal (no real email is sent), and day 5 for trivia and a non-redeemable sample gift. Riddles tolerate capitalization, punctuation, accents, and small spelling mistakes (very short answers are matched exactly after normalization). Each browser has its own temporary progress, which can be reset in Settings. Progress expires after 24 hours or when the server restarts or scales to zero.

### Docker (one command)

```sh
docker compose up --build
```

Visit [http://localhost:8080](http://localhost:8080). Stop with `docker compose down`.

### Run from source

Requirements: .NET 10 SDK and Node.js 24 (with npm).

Terminal 1:

```sh
Calendar__Mode=Demo dotnet run --project backend/Countdown.Api --urls http://localhost:5080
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
dotnet build backend/Countdown.slnx
dotnet test --project backend/Countdown.Tests/Countdown.Tests.csproj
```

With the built demo running at port 8080:

```sh
python3 scripts/smoke-test.py http://localhost:8080
```

## How it works

- `frontend/` — Vue routes, calendar and story views, installable web app shell. The service worker caches only public app assets, never API responses.
- `backend/Countdown.Core/` — typed content definitions, season validation, date availability, challenge rules and explicit safe projections.
- `backend/Countdown.Api/` — same-origin HTTP API, demo browser sessions, progress, and production static file hosting.
- `backend/Countdown.Tests/` — date, gate, retry, reward and schema tests.
- `content/` — versioned JSON Schema and the fictional, 24-door demo season. The server also validates semantic rules not expressible by the schema.
- `infra/` — deployment notes for separate public and private environments.

The browser receives only the blocks it is allowed to see. Earlier challenge completion unlocks dependent blocks. The server checks availability, accepts and records challenge responses, and returns an updated projection. Gift assignment and answer keys remain server-side. See [the example season](content/examples/demo-season.json) for the ordered block format.

## Hosting and private data

The intended hosting is Azure Container Apps with a public demo and a separately configured private family instance. The current image requires explicit `Calendar__Mode=Demo`; it will refuse to start in any other mode. For publicly hosted HTTPS demos, set `Calendar__PublicOrigin` to the final HTTPS origin so the cookie and origin checks work through the managed ingress. See [deployment notes](infra/README.md).

Only reusable source, public assets, and invented examples belong in this repository. Keep actual calendar definitions, names, emails, private photos, gifts, credentials and deployment parameters in a separate private directory. Do not put real content in the demo image or fixtures. The planned private mode will use role-scoped email magic links, private Azure Blob Storage for both content and state, a rich admin dashboard and isolated test calendars. A lightweight reminder worker in the private app will send email and Web Push for compatible iOS/iPadOS and Android devices. No separate job or database is required.

## License

[MIT](LICENSE).
