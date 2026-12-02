# Deployment

The public demo and eventual family calendar must be independent deployments with separate hostnames, configuration and state. Use the apex hostname for the public introduction and demo (`/` and `/demo`), optionally a `www` alias, and a separate family subdomain. The studio uses /admin on the family hostname, with its own authenticated admin session; no third hostname is needed. Do not route family traffic to the demo or seed family content into the demo image.

## Current demo

The Docker image is self-contained. The public homepage and four documentation routes are prerendered during the frontend build and served as static HTML with page metadata, robots.txt and sitemap.xml. Interactive calendar URLs retain the Vue app shell; no Node.js server is deployed. Run it with `Calendar__Mode=Demo` and `ASPNETCORE_HTTP_PORTS=8080` (the image default). The `/healthz` endpoint is suitable for container health probes. For an internet-facing deployment set `Calendar__PublicOrigin` to its exact HTTPS origin (for example, `https://demo.example.com`). Use HTTPS-only ingress. The demo API limits requests to 120 per minute per client and 600 per minute overall by default (set Calendar__DemoRequestsPerMinute to adjust the overall capacity). The demo does not send email or push notifications and needs no Azure Storage. The template defaults to scale-to-zero with at most one replica, because demo progress is in memory and disposable. Set `minReplicas=1` for a warm smoke test if desired.

The planned hosting is Azure Container Apps Consumption. The `demo.bicep` template creates only a Consumption environment and one demo app. Use a separate resource group for the demonstration, an OCI image from the project's GitHub Container Registry, managed HTTPS and a custom domain. The tag-based release workflow runs CI, builds a locked-dependency image, and scans it for high/critical vulnerabilities and secrets before pushing; after the first release, make the package public and pin the deployment to its image digest. Domain binding and managed certificate validation require the actual domain and its DNS provider. No resources or domains are created by the local build or CI.

Once the Azure account and image are selected, review the template with `az deployment group what-if` using `demo.bicep` and the `image` parameter, then deploy to the dedicated demo resource group. Omit `publicOrigin` for an HTTPS test deployment at the generated Container Apps hostname; supply it when the custom domain is selected. The template outputs the default hostname and DNS verification ID. `/healthz` works on the generated hostname while the UI enforces the chosen custom host. Bind the custom domain and managed TLS certificate using the [Azure Container Apps custom-domain instructions](https://learn.microsoft.com/en-us/azure/container-apps/custom-domains-managed-certificates). For the apex add an A record for the environment IP and the `asuid` TXT record; for subdomains add a direct CNAME to the generated Container Apps hostname and an `asuid.<subdomain>` TXT record. Bind the apex with HTTP validation and aliases with CNAME validation. After both certificates are active, set `Calendar__PublicOrigin` to the apex and `Calendar__RedirectHosts` to a comma-separated list of public alias hostnames (e.g. `www.example.com`); safe page GET/HEAD requests redirect permanently to the canonical HTTPS host. API calls and mutations on aliases are not accepted. Confirm HTTPS, cookie persistence and the demo smoke test using the final domain.

For temporary private-image testing, pass `registryServer` and `registryIdentityResourceId` for an existing Azure Container Registry and user-assigned identity with AcrPull access. Public images don't need these parameters.

These resources are billable while deployed. For a temporary demo, remove the dedicated resource group and associated DNS records when finished.

The demo template disables persistent application log storage by setting the environment log destination to null (the representation Azure's API expects). Live log streaming is still available. The HTTPS smoke test also verifies HSTS and secure demo session cookies.

## Private family deployment

Private mode now supports Blob-backed accounts, hashed single-use email links, separate recipient/admin sessions, persistent progress, test clocks/reset, gift ownership, email-gated blocks, the visual Calendar studio, validated draft/publish, and authorized private photo/gallery access. Gift email, in-app daily reminders and compatible browser Web Push are implemented; test email and notifications on your own devices before sharing. New installs use the [guided setup](https://daydropcal.com/setup) and private.bicep template; see the [manual deployment guide](manual-setup.md) for advanced configuration. Use a separate resource group, HTTPS domain, and storage account. The eventual private deployment uses one warm app replica and a lightweight in-process reminder service, not a separate scheduled job or Table Storage.

### Reserve a family hostname before email is ready

A dedicated app may use `Calendar__Mode=Setup` to serve a non-indexed holding page and health check. This mode initializes no calendar APIs, account or storage services, and cannot send mail. It is not a real family calendar; configure the private storage account, bootstrap administrator, verified sender and Resend key as an Azure secret, then switch to `Private` only when the real configuration is ready. Set the exact HTTPS family origin.

### Private app runtime configuration

| Setting | Purpose |
| --- | --- |
| `Calendar__Mode=Private` | Enable private mode; never falls back to demo content. |
| `Calendar__PublicOrigin` | Exact HTTPS origin for links, cookie and host/origin checks. |
| `Calendar__TrustAzureIngress=true` | Enable only when reachable exclusively through Azure Container Apps managed ingress; uses its forwarded client address for rate limiting. |
| `Calendar__Year` | Active season year, explicit. |
| `Calendar__Cutoff` | Optional ISO date; defaults to Dec 31 of the active year. |
| `Calendar__AdminEmail` | Bootstrap administrator's allowlisted email (private input). |
| `Storage__ServiceUri` | HTTPS Azure Blob service endpoint. |
| `Email__From` | Resend-verified sender. |
| `Email__ApiKey` | Resend secret, supplied as an app secret. |
| `Storage__ManagedIdentityClientId` | Optional user-assigned managed identity client ID; otherwise system-assigned. |
| `Notifications__Enabled` | Set to true for background email retry and daily reminders. |
| `Push__PublicKey`, `Push__PrivateKey`, `Push__Subject` | Optional stable VAPID key pair and contact URI (private key as an app secret). |

Use an app system-assigned managed identity with Storage Blob Data Contributor access scoped to the dedicated storage account. Provision private containers named `content`, `media`, and `state` before starting the app. Disable anonymous access and shared keys; enable versioning and soft delete for recovery. Production does not accept storage connection strings or a test mailbox. The bootstrap administrator is created on first startup; changing that email in configuration does not silently replace the existing account. The private app refuses to start when required configuration or containers are missing.

Sign in through `/admin/login`, create recipients and test calendars, then use Calendar studio to author, save, preview and publish. No operator JSON editing is necessary. Draft and published snapshots are kept separately at `<year>/draft.json` and `<year>/publication.json` in the private `content` container. A published snapshot contains both season definitions and exact gift assignments in one atomic Blob write. Do not directly overwrite live content; publishing checks both versions and protects existing recipient interactions and revealed gift codes, while allowing edits to all doors. The `media` container holds immutable private raster photo IDs. Direct recipient paths resolve media from the authorized visible block, not an arbitrary Blob ID. Studio uploads re-encode photos in the browser; the API limits raster uploads to 5 MB. Account/session records, progress, and dispatch claims are maintained under `state`. No recipient can choose their own ID or clock.

After submission of an email block, dependent content unlocks without needing a delivery receipt; failures remain pending and can be retried. The in-app background worker retries pending content email and sends opted-in daily reminders from 08:00 to noon recipient-local time. Gift email uses a separate delivery claim. Web Push is optional; supported browsers must grant permission and subscribe. Each recipient can have up to 10 active subscriptions. Keep all secrets, JSON exports, personal data and backups outside Git and image layers; JSON draft export excludes photo bytes, so back up the media container separately. Remove the seasonal resource group only after the approved cutoff and verified export.


## Fictional HTTPS preview

Use a dedicated storage account and separate app, not the production family calendar. Set the same private runtime configuration, but use `Calendar__Mode=Preview`, `Calendar__AdminEmail=admin@example.test`, and omit the Resend settings. The preview restricts recipient addresses to fictional `.test` addresses and captures email in private Blob storage. Request the first admin sign-in link and read its captured message from the `state/preview-mail/` Blob prefix using your Azure CLI identity. Subsequent captured messages are available in the authenticated Calendar studio's Preview mailbox. The preview mailbox retains at most 300 recent messages for up to seven days, pruned on use. Preview links are single-use and expire after 24 hours; production links expire after 15 minutes. Never use Preview mode for a real family calendar.

Use a warm private preview replica for the timer and a separate pull-only demo identity. Optional VAPID configuration enables actual Web Push on opted-in test devices. The captured mailbox tests application submission and gating, not external email delivery. Remove preview resources when testing is finished.

### Azure Portal template

`private.bicep` is the source of `azuredeploy.json`, the ARM template used by the guided installer. Regenerate the JSON after changes with `az bicep build --file infra/private.bicep --outfile infra/azuredeploy.json`. CI checks that they match and that the email credential is a secure parameter.

Azure also supports a browser-only [Deploy to Azure button](https://learn.microsoft.com/en-us/azure/azure-resource-manager/templates/deploy-to-azure-button). The pinned GHCR package is publicly pullable, so this template can be opened directly in the Azure Portal using that facility. [Open the Azure Portal template (public image required)](https://portal.azure.com/#create/Microsoft.Template/uri/https%3A%2F%2Fraw.githubusercontent.com%2Fharder-labs%2Fdaydropcal%2Fmain%2Finfra%2Fazuredeploy.json). Select a **new** resource group, choose a region with available environment quota, enter the administrator email, verified sender and sending-only key, and keep the image and registry defaults. An existing Container Apps environment in the same subscription and region can be selected through the installer or the optional existingEnvironmentResourceId parameter, while apps, identity and storage remain separate. Never redeploy this template into an existing family resource group without reviewing the changes. If the image is ever unavailable, use the Cloud Shell installer, which automatically builds a private registry image when necessary.
