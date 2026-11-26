# Deployment

The public demo and eventual family calendar must be independent deployments with separate domains, configuration and state. Do not route family traffic to the demo or seed family content into the demo image.

## Current demo

The Docker image is self-contained. Run it with `Calendar__Mode=Demo` and `ASPNETCORE_HTTP_PORTS=8080` (the image default). The `/healthz` endpoint is suitable for container health probes. For an internet-facing deployment set `Calendar__PublicOrigin` to its exact HTTPS origin (for example, `https://demo.example.com`). Use HTTPS-only ingress. The demo does not send email or push notifications and needs no Azure Storage. The template defaults to scale-to-zero with at most one replica, because demo progress is in memory and disposable. Set `minReplicas=1` for a warm smoke test if desired.

The planned hosting is Azure Container Apps Consumption. The `demo.bicep` template creates only a Consumption environment and one demo app. Use a separate resource group for the demonstration, an OCI image from the project's GitHub Container Registry, managed HTTPS and a custom domain. The tag-based release workflow builds the image; after the first release, make the package public and pin the deployment to its image digest. Domain binding and managed certificate validation require the actual domain and its DNS provider. No resources or domains are created by the local build or CI.

Once the Azure account and image are selected, review the template with `az deployment group what-if` using `demo.bicep` and the `image` parameter, then deploy to the dedicated demo resource group. Omit `publicOrigin` for an HTTPS test deployment at the generated Container Apps hostname; supply it when the custom domain is selected. The template outputs the default hostname and DNS verification ID. `/healthz` works on the generated hostname while the UI enforces the chosen custom host. Bind the custom domain and managed TLS certificate using the [Azure Container Apps custom-domain instructions](https://learn.microsoft.com/en-us/azure/container-apps/custom-domains-managed-certificates). Confirm HTTPS, cookie persistence and the demo smoke test using the final domain.

For temporary private-image testing, pass `registryServer` and `registryIdentityResourceId` for an existing Azure Container Registry and user-assigned identity with AcrPull access. Public images don't need these parameters.

These resources are billable while deployed. For a temporary demo, remove the dedicated resource group and associated DNS records when finished.

The demo template disables persistent application log storage by setting the environment log destination to null (the representation Azure's API expects). Live log streaming is still available. The HTTPS smoke test also verifies HSTS and secure demo session cookies.

## Private family deployment (planned)

The private deployment is not supported by the current release. Before launch, implement and verify private Azure Blob Storage for all content and state, allowlisted email magic links and admin/recipient authorization, rich browser-based authoring and publication, isolated test calendars, authorized media and gifts, and notifications for iOS and Android. One warm app replica runs a lightweight background reminder service; no separate scheduled job or Table Storage is needed. Email blocks can reveal subsequent content after the app hands off the email without waiting for delivery confirmations. Deploy in its own resource group with a managed identity, storage, email and push configuration. Use a separate HTTPS domain. Keep private data out of Git and all image layers, back it up privately, and remove the seasonal resource group after the approved cutoff and verified export.
