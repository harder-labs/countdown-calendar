# Set up your own DayDropCal instance

DayDropCal is self-hosted open-source software. The hosted demo is free to explore, but your family calendar should run in a separate private instance with its own hostname, storage and email credentials. The following walkthrough uses Azure Container Apps and Resend.

## 1. Try it on your computer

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

## 2. Prepare a private deployment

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

## 3. Build and store the application image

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

## 4. Create private storage and an application identity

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

## 5. Create the app and connect your domain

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

## 6. Configure sending email

1. In Resend, add a sending domain you own (a dedicated subdomain such as notify.example.com is recommended).
2. Copy the DNS verification records shown by Resend into your DNS provider. Wait until Resend marks the domain verified.
3. Create an API key with **Sending access**, restricted to that domain where supported. Do not use a full-access key.
4. In the Azure portal, open the Container App → Secrets. Add a secret named `resend-api-key` containing the send-only key. Never commit it or paste it into a public issue.
5. Choose a verified From address. The display name is the part before the email address in `SENDER` (e.g. DayDropCal). Disable link tracking for sign-in emails. Inbound email is not required.

See [Resend's domain documentation](https://resend.com/docs/dashboard/domains/introduction) and [API key permissions](https://resend.com/changelog/new-api-key-permissions).

## 7. Switch to the private calendar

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

## 8. Create calendars and maintain the instance

Follow the [calendar creation guide](https://daydropcal.com/create-calendar) to add recipients, practice calendars, photos, questions and gifts, then publish.

- The administrator uses `/admin/login` on the same hostname. Recipients use the homepage; a separate admin domain is unnecessary.
- For a public brochure/demo use a separate app in Demo mode, with no family storage or email credentials. The repository's infra/demo.bicep template and infra/README.md cover that deployment.
- Enable a billing alert, monitor email delivery and Azure app health, and test an update in a disposable instance first. For updates, build and push a new image tag, resolve its digest, and run `az containerapp update -g "$RG" -n "$APP" --image "$NEW_IMAGE"`; leave existing secrets and state intact.
- Export your drafts and retain verified private backups of all three Blob containers. Photo bytes are not included in a calendar JSON export. Set retention policies appropriate for your family; never publish private content or credentials in GitHub.
- Review usage and costs after the season, and archive or remove resources when no longer needed, only after checking the backup.

[Create your first calendar](https://daydropcal.com/create-calendar) · [Explore content types](https://daydropcal.com/content-types)
