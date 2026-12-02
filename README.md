# DayDropCal

An open-source, installable Advent-style countdown calendar for sharing little surprises, messages, and activities. Built with Vue 3, TypeScript, Vite, and ASP.NET Core on .NET 10.

**Project status:** Public demo and private-mode calendar studio. Blob-backed accounts, passwordless email sign-in, role isolation, durable progress, test clocks, visual draft/publish authoring, private photos, galleries, rich text and email-gated reveals are implemented. Gift email, in-app local-time reminders, Web Push and an authenticated fictional Azure preview are implemented. Complete real email provider and physical-device notification checks before a family launch.

## Try DayDropCal

Visit [daydropcal.com](https://daydropcal.com) for the project introduction or [open the public demo](https://daydropcal.com/demo). The hosted demo uses fictional content; the open-source software can be self-hosted for a private family calendar.

## Guides and walkthroughs

[Set up an instance](https://daydropcal.com/setup) · [Create a calendar](https://daydropcal.com/create-calendar) · [Content types and examples](https://daydropcal.com/content-types)

![Fictional calendar walkthrough](frontend/public/guide-assets/calendar-tour.gif)

![Fictional calendar studio walkthrough](frontend/public/guide-assets/admin-tour.gif)

<!-- BEGIN PUBLIC GUIDES -->

## Set up your own DayDropCal instance

DayDropCal is self-hosted open-source software. The hosted demo is free to explore, but your family calendar should run in a separate private instance with its own hostname, storage and email credentials. The following walkthrough uses Azure Container Apps and Resend.

### 1. Try it on your computer

Install Docker, Git, then run:

```sh
git clone https://github.com/harder-labs/daydropcal.git
cd daydropcal
docker compose up --build
```

Open [localhost:8080](http://localhost:8080) for the website or [localhost:8080/demo](http://localhost:8080/demo) for the demo. No Azure account or email key is needed. Stop with `docker compose down`.

To experiment with private authoring locally instead:

```sh
docker compose -f compose.private-test.yaml up --build
```

Open [localhost:8082/admin/login](http://localhost:8082/admin/login), request a sign-in link for `admin@example.test`, then inspect the captured fictional email:

```sh
docker compose -f compose.private-test.yaml exec private-test ls /tmp/daydropcal-test-mail
docker compose -f compose.private-test.yaml exec private-test cat /tmp/daydropcal-test-mail/FILE.json
```

Replace FILE.json with the newest message filename. Open its sign-in link. This mode must stay on your own computer; it intentionally captures email rather than sending it.

### 2. Prepare a private deployment

You need an Azure subscription with permission to create resources and assign roles, Docker, Azure CLI, a domain you control (optional), and a Resend account. All examples below are for Bash, from the repository directory. Choose your actual year, domain and administrator email before running them. Keep these parameters and credentials outside the public repository.

```sh
az login
az extension add --name containerapp --upgrade

LOCATION=eastus
SUFFIX=$(openssl rand -hex 4)
RG=daydropcal-$SUFFIX
APP=daydropcal-$SUFFIX
ENVIRONMENT=daydropcal-env-$SUFFIX
ACR=ddc${SUFFIX}acr
STORAGE=ddc${SUFFIX}storage
HOST=calendar.example.com
ORIGIN=https://$HOST
ADMIN_EMAIL=admin@example.com
SENDER='DayDropCal <calendar@notify.example.com>'
YEAR=2026

az group create -n "$RG" -l "$LOCATION"
```

The generated storage and registry names must be globally unique. This setup is billable. Use a small Consumption environment and a single warm replica for the private instance, so that reminders work even when nobody is browsing. Set a budget alert in Azure. A separate public demo can use scale-to-zero if cold starts and disposable progress are acceptable.

### 3. Build and store the application image

```sh
az acr create -g "$RG" -n "$ACR" --sku Basic --admin-enabled false
az acr login -n "$ACR"
REGISTRY="$ACR.azurecr.io"
docker build -t "$REGISTRY/daydropcal:initial" .
docker push "$REGISTRY/daydropcal:initial"
DIGEST=$(az acr repository show -n "$ACR" --image daydropcal:initial --query digest -o tsv)
IMAGE="$REGISTRY/daydropcal@$DIGEST"
```

Pin the image by digest rather than a moving tag so upgrades are deliberate. Use an image from a reviewed source checkout; the repository also includes CI and a release workflow.

### 4. Create private storage and an application identity

The app uses only Blob Storage — no separate database. The three containers hold calendar definitions, photos, and account/progress state. Shared keys and anonymous blob access are disabled.

```sh
az storage account create -g "$RG" -n "$STORAGE" -l "$LOCATION" \
  --sku Standard_LRS --kind StorageV2 --https-only true \
  --min-tls-version TLS1_2 --allow-blob-public-access false \
  --allow-shared-key-access false
az storage account blob-service-properties update -g "$RG" -n "$STORAGE" \
  --enable-versioning true --enable-delete-retention true --delete-retention-days 7
for CONTAINER in content media state; do
  az storage container-rm create -g "$RG" --storage-account "$STORAGE" \
    --name "$CONTAINER" --public-access off
done

az identity create -g "$RG" -n daydropcal-id -l "$LOCATION"
IDENTITY_ID=$(az identity show -g "$RG" -n daydropcal-id --query id -o tsv)
PRINCIPAL=$(az identity show -g "$RG" -n daydropcal-id --query principalId -o tsv)
CLIENT_ID=$(az identity show -g "$RG" -n daydropcal-id --query clientId -o tsv)
STORAGE_ID=$(az storage account show -g "$RG" -n "$STORAGE" --query id -o tsv)
ACR_ID=$(az acr show -g "$RG" -n "$ACR" --query id -o tsv)
az role assignment create --assignee-object-id "$PRINCIPAL" \
  --assignee-principal-type ServicePrincipal --role AcrPull --scope "$ACR_ID"
az role assignment create --assignee-object-id "$PRINCIPAL" \
  --assignee-principal-type ServicePrincipal --role "Storage Blob Data Contributor" --scope "$STORAGE_ID"
```

Azure role assignments may take a few minutes to become effective. Refer to [Azure's managed-identity image-pull guide](https://learn.microsoft.com/en-us/azure/container-apps/managed-identity-image-pull) for registry troubleshooting and [storage versioning guidance](https://learn.microsoft.com/en-us/azure/storage/blobs/versioning-enable) for recovery.

### 5. Create the app and connect your domain

Deploy a holding page first; it cannot send email or access calendar data.

```sh
az containerapp env create -g "$RG" -n "$ENVIRONMENT" -l "$LOCATION" --logs-destination none
az containerapp create -g "$RG" -n "$APP" --environment "$ENVIRONMENT" \
  --image "$IMAGE" --registry-server "$REGISTRY" --user-assigned "$IDENTITY_ID" \
  --registry-identity "$IDENTITY_ID" --target-port 8080 --ingress external \
  --cpu 0.25 --memory 0.5Gi --min-replicas 1 --max-replicas 1 \
  --env-vars Calendar__Mode=Setup
FQDN=$(az containerapp show -g "$RG" -n "$APP" --query properties.configuration.ingress.fqdn -o tsv)
VERIFY=$(az containerapp show -g "$RG" -n "$APP" --query properties.customDomainVerificationId -o tsv)
printf 'App hostname: %s\nDNS verification: %s\n' "$FQDN" "$VERIFY"
```

At your domain registrar or DNS provider, add these records for a subdomain such as calendar.example.com:

| Type | Host | Value |
| --- | --- | --- |
| CNAME | calendar | The app hostname printed above |
| TXT | asuid.calendar | The verification value printed above |

Use a direct DNS record, not a URL redirect or proxy. Wait for DNS to resolve, then bind the hostname and managed certificate:

```sh
az containerapp hostname add -g "$RG" -n "$APP" --hostname "$HOST"
az containerapp hostname bind -g "$RG" -n "$APP" --hostname "$HOST" \
  --environment "$ENVIRONMENT" --validation-method CNAME
```

For a naked/apex domain use an A record for the Container Apps environment IP and TXT `asuid`, with HTTP certificate validation instead. See [Azure's custom-domain and certificate guide](https://learn.microsoft.com/en-us/azure/container-apps/custom-domains-managed-certificates). If you do not have a custom domain, skip DNS and use `ORIGIN=https://$FQDN`. The final origin is important for sign-in cookies and email links.

### 6. Configure sending email

1. In Resend, add a sending domain you own (a dedicated subdomain such as notify.example.com is recommended).
2. Copy the DNS verification records shown by Resend into your DNS provider. Wait until Resend marks the domain verified.
3. Create an API key with **Sending access**, restricted to that domain where supported. Do not use a full-access key.
4. In the Azure portal, open the Container App → Secrets. Add a secret named `resend-api-key` containing the send-only key. Never commit it or paste it into a public issue.
5. Choose a verified From address. The display name is the part before the email address in `SENDER` (e.g. DayDropCal). Disable link tracking for sign-in emails. Inbound email is not required.

See [Resend's domain documentation](https://resend.com/docs/dashboard/domains/introduction) and [API key permissions](https://resend.com/changelog/new-api-key-permissions).

### 7. Switch to the private calendar

```sh
az containerapp update -g "$RG" -n "$APP" \
  --set-env-vars Calendar__Mode=Private "Calendar__PublicOrigin=$ORIGIN" \
  Calendar__TrustAzureIngress=true "Calendar__Year=$YEAR" \
  "Calendar__AdminEmail=$ADMIN_EMAIL" \
  "Storage__ServiceUri=https://$STORAGE.blob.core.windows.net/" \
  "Storage__ManagedIdentityClientId=$CLIENT_ID" \
  "Email__From=$SENDER" Email__ApiKey=secretref:resend-api-key \
  Notifications__Enabled=true
curl -fsS "$ORIGIN/healthz"
```

Open your own hostname followed by `/admin/login`. Request a link for the configured administrator email and confirm sign-in. On initial startup the app provisions the administrator; changing the configuration later does not replace an existing account. The app refuses to run in private mode without required settings.

Optional push notifications: configure a persistent VAPID P-256 key pair using `Push__PublicKey`, `Push__PrivateKey` (Azure secret reference), and `Push__Subject` (contact URI, such as mailto:admin@example.com). Keep keys stable across revisions. Use a standard Web Push VAPID key generator locally and do not upload the private key to a web service. Test on physical iOS and Android devices.

### 8. Create calendars and maintain the instance

Follow the [calendar creation guide](https://daydropcal.com/create-calendar) to add recipients, practice calendars, photos, questions and gifts, then publish.

- The administrator uses `/admin/login` on the same hostname. Recipients use the homepage; a separate admin domain is unnecessary.
- For a public brochure/demo use a separate app in Demo mode, with no family storage or email credentials. The repository's infra/demo.bicep template and infra/README.md cover that deployment.
- Enable a billing alert, monitor email delivery and Azure app health, and test an update in a disposable instance first. For updates, build and push a new image tag, resolve its digest, and run `az containerapp update -g "$RG" -n "$APP" --image "$NEW_IMAGE"`; leave existing secrets and state intact.
- Export your drafts and retain verified private backups of all three Blob containers. Photo bytes are not included in a calendar JSON export. Set retention policies appropriate for your family; never publish private content or credentials in GitHub.
- Review usage and costs after the season, and archive or remove resources when no longer needed, only after checking the backup.

[Create your first calendar](https://daydropcal.com/create-calendar) · [Explore content types](https://daydropcal.com/content-types)

## Create your first calendar

Once your private DayDropCal instance is running, you can build a different 24-door calendar for every person. You do not need to finish December before inviting anyone.

### 1. Sign in as the organizer

Open the `/admin/login` page on your own calendar's hostname. Enter the administrator email specified during [instance setup](https://daydropcal.com/setup). Open the email link and confirm sign-in. This is a separate administrator session; recipients use the normal home page.

### 2. Add a recipient

In **Recipients & test calendars**, choose **Create a recipient**.

- **Display name:** the name they will see on their calendar.
- **Email address:** the address where they receive sign-in links and email surprises.
- **Time Zone:** choose where they live, such as Central — Chicago or Berlin. Select a different **Time zone region** to see more cities. Doors open at midnight in the selected time zone.
- **Create a practice calendar:** enable this for a fictional test recipient only. You can simulate any date and reset their progress. The practice date and time is entered in UTC (for example, 18:00 UTC is noon in Chicago during December).

![Create a fictional recipient in the studio](frontend/public/guide-assets/admin-recipient.webp)

After creating the recipient, review the settings in their card. **Allow this person to sign in** controls access. **Send email surprises automatically** means an Email surprise item is sent as soon as the recipient opens its door or finishes the challenge that unlocks it. Turn it off if you'd prefer them to press **Send this email** themselves. It does not control daily reminders or the separate **Email my gift** button.

![Recipient settings with the automatic email explanation](frontend/public/guide-assets/admin-settings.webp)

### 3. Add the first surprises

Open **Calendar studio**, select a recipient, and click **Create 24-day calendar**. Use **Show progress** when you want to see how many doors, challenges and email surprises the recipient has completed. Pick a numbered day and choose a **Content type**, then **Add item**. Add as many as you need (up to 40 per door). For example:

1. Message: “Remember our snowy walk?”
2. Trivia question: “What did we build that day?”
3. Photo: upload the memory. On the photo, set **Show after** to the trivia question.

Items appear in the displayed order. **Show after** appears only when you have an earlier challenge or email to choose from (or an existing dependency needs fixing). **When the door opens** means a normal visible item; selecting an earlier challenge or email means the item stays hidden until that challenge is completed or that email is sent. Multiple items can depend on the same challenge. Move items with the arrows or drag handle. Use **Copy or repeat calendar content** to reuse a day or editable days from another recipient. Private gift codes are never copied.

![The calendar studio with fictional content](frontend/public/guide-assets/admin-studio.webp)

See [all twelve content types, settings and examples](https://daydropcal.com/content-types).

### 4. Preview, save, and publish

- **Save draft** stores your edited doors and gift assignments privately without uploading the whole calendar again. Recipients still see the last published version.
- **Preview this door** lets you see the recipient's view. Check the “Pretend … is completed” or “Pretend email … was sent” boxes to see dependent surprises. Preview uses your current edits without saving or publishing. Nothing is actually emailed and no real progress is recorded.
- **Publish calendars** makes the saved content visible when the appropriate dates arrive. The app checks that configured items are complete, their dependencies are valid, and photos and gift codes exist.

![Preview a fictional door, including the photo unlocked after trivia](frontend/public/guide-assets/admin-preview.webp)

The studio remembers your recipient and selected day when you reload the same browser tab. Unsaved edits are retained in tab-local recovery storage when available; use **Save draft** for durable storage and access on another device. Explicit sign-out clears tab-local recovery.

**Start small!** You can publish just days 1 and 2 and fill the rest as December progresses. All 24 doors appear on the recipient's calendar immediately; future locked doors look the same whether you have written them or not. New drafts or edits to future doors do not send a notification or expose the future content. Remember to publish each batch before those doors open. Published content for already available live doors is read-only; opened practice doors are read-only until you reset practice progress. If an empty door's date passes, it will gently ask the recipient to check back; you can still add and publish its first content.

![All 24 doors appear, with future days locked](frontend/public/guide-assets/calendar-grid.webp)

### 5. Invite family and test the experience

Share your private calendar's home-page URL with each recipient. They request a passwordless sign-in link with their own email address and confirm it. The app does not automatically invite people when you create their accounts. They can revisit opened doors and use Settings to install the calendar and opt into reminders.

- On iPhone or iPad, open the site in Safari and use Share → Add to Home Screen. Open the installed app and sign in if prompted.
- On Android, open the site in Chrome and use Install app or Add to Home screen when offered.
- Test notifications and email on your own device before inviting everyone. For a practice calendar, set the simulated time, open the published door as that recipient, then reset practice progress when needed.

### 6. Keep a backup and update safely

Download a draft backup from Calendar studio for a private JSON export. This includes content and gift assignments, not the photo bytes; back up the private media and state storage separately. Never commit the export or real photos to GitHub. Use **Restore draft backup (.json)** only with the matching storage account; restoring changes the draft only until you publish. You can use the recipient card to disable sign-in or sign a person out everywhere.

[Explore the fictional live demo](https://daydropcal.com/demo) · [Content types and recipes](https://daydropcal.com/content-types)

## Content types and ideas

Each door can contain up to 40 items in any order. Combine them to tell a story. Use **Show after** to hide items behind an earlier trivia question, poll, riddle or email surprise. The following screenshots come from the fictional public demo; none are real family content.

### Message

Write a short note, longer letter, memory, poem, greeting or instructions for a real-world activity. Plain text and formatted text are supported. Add a message first to introduce the day's surprise, or after a challenge to congratulate someone.

![A winter welcome message](frontend/public/guide-assets/type-message.webp)

### Photo

Upload a picture for the day. Add a **Photo description** so someone using a screen reader knows what it shows, and an optional visible caption. The studio resizes the photo in the browser and removes original metadata. Photos are private and only appear to the intended recipient when the associated door and item are available. Example: a photograph of a memory revealed after they answer a question about it.

![A fictional cup of cocoa with a caption](frontend/public/guide-assets/type-photo.webp)

### Photo slideshow

Add up to ten photos with individual descriptions and captions. Recipients move through the photos with Previous and Next. Arrange a mini photo album or a series of memories, then ask a poll about their favorite.

![A three-photo winter slideshow with navigation](frontend/public/guide-assets/type-slideshow.webp)

### Website link

Give a link a friendly label and an HTTPS website address. Use it to share a playlist, recipe, video, or something to read. It opens in another tab. Only link to websites you trust; linked content is hosted outside DayDropCal.

![A link to the open-source project](frontend/public/guide-assets/type-link.webp)

### Video

Give a video a title and paste a YouTube or Vimeo sharing link, or a direct HTTPS video file URL (such as an MP4 or WebM). DayDropCal displays a player on demand, plus a link to open the original. No file is uploaded to DayDropCal. The video must be available to the recipient and permitted to play on your calendar's hostname; the external service controls its own privacy settings. Avoid posting sensitive videos publicly. Example: a family greeting or a short clip revealed after a riddle.

![A fictional video surprise with a load-player button](frontend/public/guide-assets/type-video.webp)

### Spotify track

Give a song a title, then paste its Spotify share link (Share → Copy song link). The recipient can load Spotify's player or open the song in Spotify. Availability and playback length depend on Spotify, their region and account. No Spotify credentials are required to author a calendar. On very narrow screens the link remains available even when the embedded player cannot fit.

![A fictional Spotify song surprise](frontend/public/guide-assets/type-spotify.webp)

### Trivia question

Ask a question with two to ten choices and choose the correct answer. Set the maximum number of tries (1–20) and optional hints that appear after a chosen number of attempts. A correct answer unlocks dependent items. If tries run out, dependent items remain hidden, so use generous limits and hints for younger recipients.

![Snowflake trivia question](frontend/public/guide-assets/type-trivia.webp)

### Poll

Offer two to ten choices and let the recipient select a preference. There is no wrong answer. Completing the poll unlocks any items that depend on it. Use it to choose a favorite photo, meal, activity, or a movie for family night.

![A poll after the winter slideshow](frontend/public/guide-assets/type-poll.webp)

### Riddle

Ask an open-ended question and enter one or more accepted answers. The app ignores case, accents, punctuation and small spelling mistakes (very short answers must match exactly after normalization). Set the number of tries and optional hints. A correct answer can uncover a message, photo, gift or email.

![A winter riddle with a typed answer field](frontend/public/guide-assets/type-riddle.webp)

### Gift card or code

Enter a gift name or store, an amount or description, a message, and the private code or claim link. Examples include a coffee voucher, game credit or digital gift card. The recipient can copy the revealed code or request **Email my gift**. Gift assignments belong to a specific recipient and day; the studio never copies gift codes into another door. The pictured code is deliberately not redeemable.

![A fictional gift card with copy and email buttons](frontend/public/guide-assets/type-gift.webp)

### Email surprise

Write an email subject and message. Send a gift claim link, a digital letter, a shipping tracking number, or instructions that someone can keep in their inbox. This is distinct from gift cards and daily reminders. The recipient's automatic email setting determines whether it is sent as soon as the item unlocks or with a **Send this email** button. Items gated on the email unlock once it has been accepted for sending; no delivery receipt is required. The public demo only shows a simulated inbox.

![An example shipping email, never actually sent](frontend/public/guide-assets/type-email.webp)

### Surprise reveal

A prominent heading or short statement to celebrate success or reveal a clue. It does not require an answer itself. Use it to reveal where a wrapped gift is hidden, or announce an activity after a riddle or email.

![A fictional hidden gift clue](frontend/public/guide-assets/type-reveal.webp)

### Try these combinations

| Door recipe | Idea |
| --- | --- |
| Message → slideshow → poll | Share three memories and ask which was their favorite. |
| Message → trivia → photo | Ask a question about a memory; reveal the photograph after they get it right. |
| Riddle → gift card | Solve a winter riddle to reveal a gift code. |
| Message → email surprise → reveal | Send a tracking number, then reveal a congratulatory note. |
| Riddle → surprise reveal | Give a clue to a hidden present at home. |
| Poll → email surprise → trivia → gift | Mix independent and dependent surprises in a longer activity. |

Try these combinations in the [live demo](https://daydropcal.com/demo), or [create your own calendar](https://daydropcal.com/create-calendar).

<!-- END PUBLIC GUIDES -->

## Try the demo locally

The demo is entirely fictional, does not need any cloud credentials, and fixes its date at December 12, 2026. Doors 1–12 can be opened; the later doors remain locked. Try day 2 for an external video file, day 4 for a simulated shipping email, day 5 for trivia and a non-redeemable sample gift, days 6 and 9 for photo slideshows followed by a poll or trivia, day 7 for a gated photo memory, and days 8–12 for fictional gift email, copyable codes, a YouTube player, a hidden gift clue and a Spotify track gated by a multi-step challenge. All photos are original AI-generated fictional scenes, and no actual email is sent or gift code can be redeemed. Riddles tolerate capitalization, punctuation, accents, and small spelling mistakes (very short answers are matched exactly after normalization). Each browser has its own temporary progress, which can be reset in Settings. Progress expires after 24 hours or when the server restarts or scales to zero. Older demo sessions may also be evicted when the demo reaches capacity.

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

Open [http://localhost:5173](http://localhost:5173). Vite proxies API requests to .NET. For static public HTML, installation and service worker testing, use the production build via Docker rather than the development server.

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

Choose a recipient and day and assemble ordered blocks using the visual editor. Add messages, photos, galleries, links, video, Spotify tracks, trivia, polls, riddles, gifts, emails and reveal headings. Formatting controls add rich text; the preview shows the rendered result. Drag or use the move buttons to reorder, select prior-block prerequisites, copy days or whole calendars, and fill empty days with reusable content. Gift codes must be assigned independently and are never copied. The dashboard resizes uploaded photos to JPEG in-browser, removing original metadata; private Blob media is served only to an authorized administrator or a recipient who can see that exact block on an available day.

Save drafts without publishing (ordinary saves send only edited doors and changed gift assignments); preview gates using simulated completed challenges/email sends (no real messages or progress changes). Publish checks all authored items, references, gift ownership, uploaded media, draft/publication versions and frozen days. Empty days can be filled and published later. Previously available live days with published content and opened test days cannot be changed. A test calendar can be reset for further experiments. Private JSON import/export contains content and gift assignments, not image bytes; keep exports local/private and use the same media storage when importing.

## How it works

The public homepage and informational guides (`/`, `/setup`, `/create-calendar`, and `/content-types`) are static HTML generated at build time by Vite and Vue's renderer. Their complete content, page titles, descriptions, canonical URLs and Open Graph metadata are present without JavaScript or an API connection. Vue hydrates the prebuilt markup for interactive walkthroughs and SPA navigation. The production ASP.NET container serves the files directly, alongside a sitemap and robots.txt. No Node.js server or runtime SSR is required. The private calendar and interactive demo continue to use the application shell and authorized APIs, with private instances excluded from indexing.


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
