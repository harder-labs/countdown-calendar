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

Create a private calendar for your family using your own Azure account. You do not need to install Docker, write code, or run dozens of terminal commands. An Azure deployment form does the infrastructure work for you. No terminal is required.

### Before you start

- An [Azure subscription](https://azure.microsoft.com/free/) with permission to create resources and assign roles (for example, Owner). Azure charges for hosting and storage; DayDropCal itself is free.
- The email address you'll use to sign in as the calendar administrator.
- A [Resend](https://resend.com/) account and a domain you control for sending email. A custom website address is optional.

### 1. Configure sending email

In the Resend dashboard:

1. Under **Domains**, add a sending domain, such as `notify.example.com`.
2. Copy the DNS records Resend shows into your DNS provider's dashboard, then click Verify in Resend. Wait until the domain is verified.
3. Under **API Keys**, create a key with **Sending access** for your verified domain. Keep it private. The installer will ask you for it without displaying it.
4. Choose a From address (for example, `calendar@notify.example.com`) and a sender display name (for example, Family Countdown). You do not need to set up incoming mail.

[Resend domain instructions](https://resend.com/docs/dashboard/domains/introduction)

### 2. Deploy your calendar to Azure

**[Deploy to Azure — open the setup form](https://portal.azure.com/#create/Microsoft.Template/uri/https%3A%2F%2Fraw.githubusercontent.com%2Fharder-labs%2Fdaydropcal%2Fmain%2Finfra%2Fazuredeploy.json)**

Azure opens a deployment form in your own account. No code or terminal commands are necessary.

1. Select your subscription and create a **new resource group** (for example, `daydropcal-family`). Choose a hosting region.
2. Leave the generated app name, location, image, registry, public origin, and existing environment settings at their defaults. Set the calendar year, your administrator email, and sender. For the sender, use the format `Family Countdown <calendar@notify.example.com>`.
3. Enter your Resend sending-only key in the secure API key field. Click **Review + create**, then **Create**. Review the Azure costs before confirming.
4. When deployment finishes, open **Outputs** and copy the `adminUrl` and `calendarUrl`. Azure may take another minute or two to start the app.

The template uses a reviewed, prebuilt DayDropCal release, secure Blob Storage, managed identity, and one small Container App. No container registry or separate database is needed.

If Azure reports an environment quota limit, use the guided installer below. It can select an existing Container Apps environment while keeping the new app and storage separate.

#### Alternative: Run the guided Azure installer

Open [Azure Cloud Shell](https://shell.azure.com/) in your browser, select **Bash**, and sign in. Choose an ephemeral session if Azure offers one. The required Azure tools are already installed.

Paste this one command:

```sh
git clone https://github.com/harder-labs/daydropcal.git && cd daydropcal && bash scripts/setup-azure.sh
```

Answer the prompts for your subscription, region, calendar year, administrator email and verified sender. Review the resources and confirm creation, then enter your sending-only Resend key at the hidden prompt. The installer creates a separate Azure resource group, private storage, managed identity, and a secure Container App. It uses a versioned prebuilt image when publicly available, or builds the application in Azure if necessary (the latter adds a Basic Container Registry and its costs). There is no local Docker installation.

For either deployment method, allow several minutes for Azure to provision the resources. A single small warm replica keeps the private calendar and its reminder service running. Use the [Azure pricing calculator](https://azure.microsoft.com/pricing/calculator/) and set a budget alert in Cost Management. The installer does not create or send any recipient emails.

If the installation stops, inspect the new resource group in the Azure portal before retrying. The installer will never delete or modify an existing instance.

### 3. Sign in and create your calendar

Use the administrator and calendar URLs from the Azure deployment outputs or guided installer. Open the admin link, enter your administrator email, and follow the magic link in your inbox. You can now [create your first calendar](https://daydropcal.com/create-calendar). No separate admin hostname is necessary.

### Optional: Use your own website address

The generated Azure HTTPS address works immediately. If you prefer a subdomain such as `calendar.example.com`, open Azure Cloud Shell in Bash, clone the repository if you have not already done so, and run:

```sh
git clone https://github.com/harder-labs/daydropcal.git && cd daydropcal && bash scripts/configure-domain.sh
```

If you already cloned the repository, run just `bash scripts/configure-domain.sh` from that directory. It asks for your new resource group and app, prints the two DNS records to add at your registrar, then binds an Azure-managed HTTPS certificate after you confirm DNS is ready. Your sign-in URL changes to the new domain. Do this before sending invitations. For a root domain, see the advanced instructions.

### Need help from an AI assistant?

Share our [AI setup guide](https://daydropcal.com/ai-setup) with your preferred assistant. It provides an explicit, privacy-conscious checklist for walking you through the installation.

### Other ways to install

- [Detailed manual deployment, push notification configuration, and maintenance](https://github.com/harder-labs/daydropcal/blob/main/infra/manual-setup.md) for technical operators.
- [Azure infrastructure template](https://github.com/harder-labs/daydropcal/blob/main/infra/private.bicep) for infrastructure-as-code workflows.
- Local trial with Docker: clone the repository, run `docker compose up --build`, then open [localhost:8080/demo](http://localhost:8080/demo). No Azure account or email credentials are required.

Keep private backups of the three Blob containers (including photos), review hosting costs, and update to reviewed releases intentionally. If you no longer need the instance, export your content and confirm your backups before deleting its dedicated resource group.

[Try the demo](https://daydropcal.com/demo) · [Create a calendar](https://daydropcal.com/create-calendar) · [Explore content types](https://daydropcal.com/content-types)

## AI-assisted DayDropCal setup

This guide is for a human working with an AI assistant or coding agent. It is a portable checklist — no particular AI provider, plugin, or skill installation is required. You can share this page or [the raw Markdown guide](https://raw.githubusercontent.com/harder-labs/daydropcal/main/frontend/src/docs/ai-setup.md) with an assistant.

### Instructions for the assistant

Help the user install a new, independent private DayDropCal instance using the official repository at [harder-labs/daydropcal](https://github.com/harder-labs/daydropcal). Walk through one step at a time, explain any manual actions in plain language, and continue after the user confirms completion. Offer the no-terminal Azure Portal deployment form first. If the user prefers a guided terminal workflow or has Azure quota constraints, use the installer in Azure Cloud Shell or an authenticated local terminal. Do not require the user to understand Bicep, Docker, or Azure CLI.

#### 1. Gather the non-secret choices

Ask about:

- Azure subscription and permission to create resources and assign roles. Help the user sign in to their own account.
- Preferred Azure region, calendar year, and administrator email.
- Whether the user has a Resend account, a verified sender domain, and a sending-only API key.
- Whether the generated Azure HTTPS hostname is sufficient or a custom subdomain is desired. Recommend the generated address initially.

Do not ask the user to disclose an API key, access token, password, or magic sign-in link in chat. Never inspect or disclose their existing private calendars, email, infrastructure credentials, or unrelated repository files.

#### 2. Prepare email

If necessary, guide the user through the Resend dashboard: add a domain they control, add the exact DNS records Resend provides at the registrar, wait for verification, create a sending-only key, and select a From address and display name. Receiving email is not required. DNS changes must be made by someone authorized to manage the domain. The user enters the key directly at the installer's hidden prompt, not into chat or a command argument.

#### 3. Provision Azure

Explain that hosting, storage and any registry builds are billable. Confirm the specific subscription, region and new resource group before creating resources. Never reuse or change existing resource groups without explicit authorization.

For a browser-only installation, open the [Azure Portal deployment form](https://portal.azure.com/#create/Microsoft.Template/uri/https%3A%2F%2Fraw.githubusercontent.com%2Fharder-labs%2Fdaydropcal%2Fmain%2Finfra%2Fazuredeploy.json). Select a **new** resource group, confirm subscription and region, leave the default image and other infrastructure inputs alone, enter year, administrator email, sender, and have the user enter the secure key directly. Review and create. After deployment, use the `calendarUrl` and `adminUrl` outputs. If a quota error prevents creating an environment, do not attempt to change existing calendars; offer the guided installer, which supports optional reuse of an existing environment.

For the guided alternative, open [Azure Cloud Shell](https://shell.azure.com/) in Bash, or use a local authenticated Azure CLI. Inspect the installer in the public repository before running it. Run:

```sh
git clone https://github.com/harder-labs/daydropcal.git && cd daydropcal && bash scripts/setup-azure.sh
```

Guide the user through each prompt, including the hidden sending-only key prompt. The script provisions Azure Container Apps, private Blob Storage, least-privilege application identity, HTTPS, and a versioned image. If the public prebuilt release is unavailable, it builds the checked-in source using Azure Container Registry Tasks and explicitly discloses the extra registry cost before creating resources. It does not require local Docker.

Do not weaken access controls, turn on shared storage keys, expose blob containers, enable registry admin accounts, or publish credentials to GitHub. If an error occurs, diagnose the new resource group without printing secrets. Explain remaining billable resources and ask before deleting anything. Do not silently create additional resources or rerun a failed install against an existing instance.

#### 4. Verify and hand over

The installer verifies health and prints the real HTTPS calendar and administrator URLs; the Portal deployment provides those same URLs in its Outputs tab. Check the app's health endpoint and admin sign-in page; don't request a sign-in email unless the user wants to do so. The administrator signs in on their own device using the email link. Never ask them to share the link.

If a custom subdomain is desired, guide the user through `bash scripts/configure-domain.sh`, confirm ownership and the exact DNS records before binding, and check HTTPS on the new URL. Configure the domain before sharing invitations.

After sign-in, use the [calendar creation guide](https://daydropcal.com/create-calendar) to add recipients and a practice calendar, create content, preview, and publish. Explain cost monitoring, backups, and intentional upgrades. Don't send invitations, modify family content, or delete resources unless the user explicitly requests those actions.

### Reference material

- [Human-friendly installation guide](https://daydropcal.com/setup)
- [Installer source](https://github.com/harder-labs/daydropcal/blob/main/scripts/setup-azure.sh)
- [Manual setup / advanced options](https://github.com/harder-labs/daydropcal/blob/main/infra/manual-setup.md)
- [Content types and examples](https://daydropcal.com/content-types)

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

Items appear in the displayed order. **Show after** appears only when you have an earlier challenge, video or email to choose from (or an existing dependency needs fixing). **When the door opens** means a normal visible item; selecting an earlier challenge, video or email means the item stays hidden until that challenge is completed, the video starts playing, or the email is sent. Multiple items can depend on the same earlier item. For messages and email bodies, the formatted text editor has Write and Preview tabs and a formatting toolbar. Videos and Spotify tracks can optionally load and attempt to play automatically; playback still depends on the recipient’s browser and the external provider. Move items with the arrows or drag handle. Use **Copy or repeat calendar content** to reuse a day or editable days from another recipient. Private gift codes are never copied.

![The calendar studio with fictional content](frontend/public/guide-assets/admin-studio.webp)

See [all twelve content types, settings and examples](https://daydropcal.com/content-types).

### 4. Preview, save, and publish

- **Save draft** stores your edited doors and gift assignments privately without uploading the whole calendar again. Recipients still see the last published version.
- **Preview this door** lets you see the recipient's view. Check the “Pretend … is completed”, “Pretend video … has started playing”, or “Pretend email … was sent” boxes to see dependent surprises. Preview uses your current edits without saving or publishing. Nothing is actually emailed and no real progress is recorded.
- **Publish calendars** publishes all recipients’ saved drafts. **Publish selected calendar** (below the recipient selector) publishes only that person, so other unfinished or conflicting drafts do not block them. **Discard selected draft changes** restores only that person’s last published calendar; it preserves all other drafts and progress. The app checks that published items are complete, their dependencies are valid, and photos and gift codes exist.

![Preview a fictional door, including the photo unlocked after trivia](frontend/public/guide-assets/admin-preview.webp)

The studio remembers your recipient and selected day when you reload the same browser tab. Unsaved edits are retained in tab-local recovery storage when available; use **Save draft** for durable storage and access on another device. Explicit sign-out clears tab-local recovery.

**Start small!** You can publish just days 1 and 2 and fill the rest as December progresses. All 24 doors appear on the recipient's calendar immediately; future locked doors look the same whether you have written them or not. New drafts or edits to future doors do not send a notification or expose the future content. Every door remains editable, even after it has been opened. You can correct messages, replace photos and add new surprises without losing existing progress. Keep items with saved answers, started videos, sent emails and revealed gift codes unchanged, except that you can increase the maximum tries on a riddle or trivia question. If a recipient runs out, raise Maximum tries (up to 20) and publish; their previous attempts are retained. To change a previously completed item on a practice calendar, reset its practice progress first. If an empty door's date passes, it will gently ask the recipient to check back; you can still add and publish its first content.

![All 24 doors appear, with future days locked](frontend/public/guide-assets/calendar-grid.webp)

### 5. Invite family and test the experience

After publishing, open **Recipients & test calendars** and choose **Send invitation** on the recipient's card. Edit the personalized invitation and email subject. Choose **Send Email** to send it through your configured email provider, **Copy Invitation** to share the edited message yourself, or **Cancel** to close the editor without sending. The invitation uses your permanent calendar URL (not an expiring sign-in token). Each recipient requests their own passwordless sign-in link. Creating or publishing a calendar never sends invitations automatically. The **Welcome page** tab in admin lets you personalize the public sign-in heading and message, and the headline and description shown to signed-in recipients above their calendar doors. Save those settings directly; no calendar publication is needed. Remember that sign-in text is public. December and the season year are determined by the configured Advent calendar year, not today’s month. They can revisit opened doors and use Settings to install the calendar and opt into reminders.

- On iPhone or iPad, open the site in Safari and use Share → Add to Home Screen. Open the installed app and sign in if prompted.
- On Android, open the site in Chrome and use Install app or Add to Home screen when offered.
- Test notifications and email on your own device before inviting everyone. For a practice calendar, set the simulated time, open the published door as that recipient, then reset practice progress when needed.

### 6. Work together with another administrator

The original administrator is the **owner**. Sign in as the owner, open the **Administrators** tab, and add the other person's name and email. Share the administrator sign-in link shown there. They use their own passwordless email sign-in; they do not need an Azure account. The same email can also have a separate recipient calendar.

Additional administrators can author, preview, save, publish, manage recipients and invitations, and customize the welcome page. Only the owner can add, remove or restore administrator access. In a fictional preview instance, the captured-email mailbox is also owner-only. Removing access signs that administrator out on all devices and invalidates outstanding sign-in links. The owner cannot be removed.

Multiple administrators share one draft. Work on different doors when possible. The studio checks for other saves while it is open, refreshes a clean draft, and merges non-overlapping edits when you save. If two administrators change the same door or gift, the second save reports a conflict and preserves the unsaved edits. Download a draft backup before reloading, then copy the conflicting content manually. Do not use Restore draft backup to resolve a conflict; restoring a full backup replaces the entire shared draft, including other administrators’ work. Welcome-page and recipient settings also reject stale saves. Publishing requires the latest shared draft; review other administrators' changes before publishing.

### 7. Keep a backup and update safely

Download a draft backup from Calendar studio for a private JSON export. This includes content and gift assignments, not the photo bytes; back up the private media and state storage separately. Never commit the export or real photos to GitHub. Use **Restore draft backup (.json)** only with the matching storage account; restoring changes the draft only until you publish. You can use the recipient card to disable sign-in or sign a person out everywhere.

[Explore the fictional live demo](https://daydropcal.com/demo) · [Content types and recipes](https://daydropcal.com/content-types)

## Content types and ideas

Each door can contain up to 40 items in any order. Combine them to tell a story. Use **Show after** to hide items behind an earlier trivia question, poll, riddle, video or email surprise. The following screenshots come from the fictional public demo; none are real family content.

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

Give a video a title and paste a YouTube or Vimeo sharing link, or a direct HTTPS video file URL (such as an MP4 or WebM). DayDropCal displays a player on demand, plus a link to open the original. Turn on **Automatically load and try to play** if you want the player to appear and attempt playback as soon as the video is revealed. Browsers may block automatic playback with sound, so recipients can always tap Play. Add another item after the video and select it in **Show after** to reveal that item when playback starts. If an external player prevents playback detection, the recipient can confirm that they played it. This is a storytelling interaction, not proof the video was watched. No file is uploaded to DayDropCal. The video must be available to the recipient and permitted to play on your calendar's hostname; the external service controls its own privacy settings. Avoid posting sensitive videos publicly. Example: a family greeting or a short clip revealed after a riddle.

![A fictional video surprise with a load-player button](frontend/public/guide-assets/type-video.webp)

### Spotify track

Give a song a title, then paste its Spotify share link (Share → Copy song link). The recipient can load Spotify’s player or open the song in Spotify. **Automatically load and try to play** attempts to start a song when the item appears; Spotify or the browser may require a tap. Availability and playback length depend on Spotify, their region and account. No Spotify credentials are required to author a calendar. On very narrow screens the link remains available even when the embedded player cannot fit.

![A fictional Spotify song surprise](frontend/public/guide-assets/type-spotify.webp)

### Trivia question

Ask a question with two to ten choices and choose the correct answer. Set the maximum number of tries (1–20) and optional hints that appear after a chosen number of attempts. A correct answer unlocks dependent items. If tries run out, dependent items remain hidden, so use generous limits and hints for younger recipients.

![Snowflake trivia question](frontend/public/guide-assets/type-trivia.webp)

### Poll

Offer two to ten choices and let the recipient select a preference. There is no wrong answer. Completing the poll unlocks any items that depend on it. Use it to choose a favorite photo, meal, activity, or a movie for family night. In the administration dashboard, open **Poll results** to see individual answers and vote totals for matching published polls on the same day. Practice calendars are excluded by default.

![A poll after the winter slideshow](frontend/public/guide-assets/type-poll.webp)

### Riddle

Ask an open-ended question and enter one or more accepted answers. The app ignores case, accents, punctuation and small spelling mistakes (very short answers must match exactly after normalization). Set the number of tries and optional hints. A correct answer can uncover a message, photo, gift or email.

![A winter riddle with a typed answer field](frontend/public/guide-assets/type-riddle.webp)

### Gift card or code

Enter a gift name or store, an amount or description, a message, and the private code or claim link. Examples include a coffee voucher, game credit or digital gift card. The recipient can copy the revealed code or request **Email my gift**. If the value is a valid HTTP or HTTPS claim URL, **Open link** opens it in a new browser tab. Gift assignments belong to a specific recipient and day; the studio never copies gift codes into another door. The pictured code is deliberately not redeemable.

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

Save drafts without publishing (ordinary saves send only edited doors and changed gift assignments); preview gates using simulated completed challenges/email sends (no real messages or progress changes). Publish checks all authored items, references, gift ownership, uploaded media, draft/publication versions and existing recipient interactions. Empty or opened days can be edited and published later; previously interacted-with items and revealed gift codes are protected. A test calendar can be reset for further experiments. Private JSON import/export contains content and gift assignments, not image bytes; keep exports local/private and use the same media storage when importing.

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
