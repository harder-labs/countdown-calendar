# Deployment

The public demo and eventual family calendar must be independent deployments with separate domains, configuration and state. Do not route family traffic to the demo or seed family content into the demo image.

## Current demo

The Docker image is self-contained. Run it with `Calendar__Mode=Demo` and `ASPNETCORE_HTTP_PORTS=8080` (the image default). The `/healthz` endpoint is suitable for container health probes. For an internet-facing deployment set `Calendar__PublicOrigin` to its exact HTTPS origin (for example, `https://demo.example.com`). Use HTTPS-only ingress. The demo does not send email or push notifications and needs no Azure Storage. The template defaults to scale-to-zero with at most one replica, because demo progress is in memory and disposable. Set `minReplicas=1` for a warm smoke test if desired.

The planned hosting is Azure Container Apps Consumption. The `demo.bicep` template creates only a Consumption environment and one demo app. Use a separate resource group for the demonstration, an OCI image from the project's GitHub Container Registry, managed HTTPS and a custom domain. The tag-based release workflow builds the image; after the first release, make the package public and pin the deployment to its image digest. Domain binding and managed certificate validation require the actual domain and its DNS provider. No resources or domains are created by the local build or CI.

Once the Azure account and image are selected, review the template with `az deployment group what-if` using `demo.bicep` and the `image` parameter, then deploy to the dedicated demo resource group. Omit `publicOrigin` for an HTTPS test deployment at the generated Container Apps hostname; supply it when the custom domain is selected. The template outputs the default hostname and DNS verification ID. `/healthz` works on the generated hostname while the UI enforces the chosen custom host. Bind the custom domain and managed TLS certificate using the [Azure Container Apps custom-domain instructions](https://learn.microsoft.com/en-us/azure/container-apps/custom-domains-managed-certificates). Confirm HTTPS, cookie persistence and the demo smoke test using the final domain.

For temporary private-image testing, pass `registryServer` and `registryIdentityResourceId` for an existing Azure Container Registry and user-assigned identity with AcrPull access. Public images don't need these parameters.

These resources are billable while deployed. For a temporary demo, remove the dedicated resource group and associated DNS records when finished.

The demo template disables persistent application log storage by setting the environment log destination to null (the representation Azure's API expects). Live log streaming is still available. The HTTPS smoke test also verifies HSTS and secure demo session cookies.

## Private family deployment (foundation; not yet launch-ready)

Private mode now supports Blob-backed accounts, hashed single-use email links, separate recipient/admin sessions, persistent progress, test clocks/reset, gift ownership and email-gated blocks. The private deployment template, rich authoring, media and reminder/push delivery are still in development. Use a separate resource group, HTTPS domain, and storage account. The eventual private deployment uses one warm app replica and a lightweight in-process reminder service, not a separate scheduled job or Table Storage.

### Private app runtime configuration

| Setting | Purpose |
| --- | --- |
| `Calendar__Mode=Private` | Enable private mode; never falls back to demo content. |
| `Calendar__PublicOrigin` | Exact HTTPS origin for links, cookie and host/origin checks. |
| `Calendar__Year` | Active season year, explicit. |
| `Calendar__Cutoff` | Optional ISO date; defaults to Dec 31 of the active year. |
| `Calendar__AdminEmail` | Bootstrap administrator's allowlisted email (private input). |
| `Storage__ServiceUri` | HTTPS Azure Blob service endpoint. |
| `Email__From` | Resend-verified sender. |
| `Email__ApiKey` | Resend secret, supplied as an app secret. |

Use an app system-assigned managed identity with Storage Blob Data Contributor access scoped to the dedicated storage account. Provision private containers named `content`, `media`, and `state` before starting the app. Disable anonymous access and shared keys; enable versioning and soft delete for recovery. Production does not accept storage connection strings or a test mailbox. The bootstrap administrator is created on first startup; changing that email in configuration does not silently replace the existing account. The private app refuses to start when required configuration or containers are missing.

During the initial foundation phase, sign in through `/admin/login` and create recipients, including test calendars with their own simulated UTC clock. Use the opaque calendar IDs displayed in the dashboard as `recipientId` fields in private season JSON. An operator can initially upload a validated season to the `content` container at `<year>/published.json` and separate gifts to `<year>/gifts.json` (object mapping gift references to `{recipientId,date,blockId,code}`). Keep these files outside the public repo. For example, from a signed-in operator's shell:

```sh
az storage blob upload --auth-mode login --account-name "$STORAGE_ACCOUNT" --container-name content --name 2026/published.json --file "$PRIVATE_SEASON_FILE" --overwrite false
```

Do not overwrite live content in this foundation release; the forthcoming publishing editor will enforce draft/version and frozen-day checks. Account and session records, progress, and dispatch claims are maintained by the application under `state`. No recipient can choose their own ID or clock. After submission of an email block, the dependent content unlocks without needing any delivery receipt; failures remain pending and can be retried. The app's background retry/daily reminder service is the next delivery milestone. Keep all secrets and personal data outside Git and image layers, back up privately, and remove the seasonal resource group only after the approved cutoff and verified export.
