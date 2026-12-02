#!/usr/bin/env bash
# Run from a reviewed DayDropCal checkout in Azure Cloud Shell (Bash).
set -euo pipefail
umask 077
cd "$(dirname "${BASH_SOURCE[0]}")/.."
for tool in az python3 git curl; do
  command -v "$tool" >/dev/null || { echo "Please use Azure Cloud Shell (Bash), or install $tool."; exit 1; }
done

echo "DayDropCal — new private family calendar"
echo "You'll need a verified Resend sender, a sending-only API key, and an Azure subscription with permission to assign roles (e.g. Owner)."
echo "This creates a NEW billable resource group. It never changes an existing instance."
az account show --query name -o tsv >/dev/null || az login --output none
az account list --query "[?state=='Enabled'].{Subscription:name,Id:id}" -o table
default_sub=$(az account show --query id -o tsv)
read -rp "Subscription ID (Enter for current): " subscription
subscription=${subscription:-$default_sub}
az account show --subscription "$subscription" --query name -o tsv
existing_environment=""
# Some subscriptions limit the total number of Container Apps environments.
# Reuse is optional; it creates a separate app and storage, not a shared calendar.
if [[ $(az containerapp env list --subscription "$subscription" --query 'length(@)' -o tsv --only-show-errors 2>/dev/null || true) =~ ^[1-9][0-9]*$ ]]; then
  echo "Your subscription already has a Container Apps environment. Azure may limit how many environments you can create."
  read -rp "Use one of your existing environments for a separate new app? [y/N] " reuse
  if [[ $reuse == y || $reuse == Y ]]; then
    az containerapp env list --subscription "$subscription" --query '[].{Name:name,Group:resourceGroup,Region:location}' -o table
    read -rp "Existing environment resource group: " env_group
    read -rp "Existing environment name: " env_name
    existing_environment=$(az containerapp env show --subscription "$subscription" -g "$env_group" -n "$env_name" --query id -o tsv)
    location=$(az containerapp env show --subscription "$subscription" -g "$env_group" -n "$env_name" --query location -o tsv | tr '[:upper:]' '[:lower:]' | tr -d ' ')
    [[ -n $existing_environment && $location =~ ^[a-z0-9]+$ ]] || { echo "Could not identify the environment."; exit 1; }
    echo "The new instance will use the selected environment in $location; existing apps and settings will not be changed."
  fi
fi
while [[ -z $existing_environment ]]; do
  read -rp "Azure region [eastus]: " location
  location=${location:-eastus}
  [[ $location =~ ^[a-z0-9]+$ ]] || { echo "Enter an Azure region name, such as eastus."; continue; }
  # Check the subscription's actual quota so we don't build a paid image before
  # discovering there is no room for another Container Apps environment.
  if quota=$(az containerapp list-usages --subscription "$subscription" --location "$location" --query "value[?name.value=='ManagedEnvironmentCount'].[currentValue,limit] | [0]" -o tsv --only-show-errors 2>/dev/null); then
    read -r used limit <<< "${quota//$'\n'/ }"
    if [[ $used =~ ^[0-9]+$ && $limit =~ ^[0-9]+$ ]] && ((used >= limit)); then
      echo "No free Container Apps environment quota in $location ($used/$limit). Choose another region, such as centralus."
      continue
    fi
  else
    echo "Azure could not check regional quota yet; provisioning may require provider registration or a quota increase."
  fi
  break
done
read -rp "Calendar year [$(date +%Y)]: " year
year=${year:-$(date +%Y)}
[[ $year =~ ^20[0-9]{2}$ ]] || { echo "Use a four-digit year."; exit 1; }
read -rp "Administrator email address: " admin
read -rp "Verified Resend From email address: " from
read -rp "Sender display name [DayDropCal]: " display
display=${display:-DayDropCal}
for address in "$admin" "$from"; do
  [[ $address =~ ^[^[:space:]@\<\>]+@[^[:space:]@\<\>]+\.[^[:space:]@\<\>]+$ ]] || { echo "Please enter a valid email address."; exit 1; }
done
[[ $display != *'<'* && $display != *'>'* ]] || { echo "Enter a plain display name."; exit 1; }
sender="$display <$from>"
suffix=$(python3 -c 'import secrets; print(secrets.token_hex(4))')
group="daydropcal-$suffix"
app="$group"
registry=""

# A release may be publicly pullable. Resolve its immutable digest anonymously;
# never require a GitHub login or leak credentials to the registry.
image=$(python3 - <<'PY'
import json, urllib.request, re
try:
    with open('infra/azuredeploy.json') as template:
        pinned = json.load(template)['parameters']['image']['defaultValue']
    expected = pinned.split('@', 1)[1]
    if not re.fullmatch(r'sha256:[0-9a-f]{64}', expected):
        raise ValueError('Invalid release digest')
    token_url = 'https://ghcr.io/token?scope=repository:harder-labs/daydropcal:pull'
    with urllib.request.urlopen(token_url, timeout=10) as response:
        token = json.load(response)['token']
    request = urllib.request.Request(
        'https://ghcr.io/v2/harder-labs/daydropcal/manifests/' + expected,
        headers={'Authorization': 'Bearer ' + token,
                 'Accept': 'application/vnd.oci.image.index.v1+json, application/vnd.oci.image.manifest.v1+json, application/vnd.docker.distribution.manifest.list.v2+json, application/vnd.docker.distribution.manifest.v2+json'})
    with urllib.request.urlopen(request, timeout=10) as response:
        digest = response.headers.get('Docker-Content-Digest', '')
    if digest == expected:
        print(pinned)
except (OSError, ValueError, KeyError, IndexError):
    pass
PY
)
if [[ -z "$image" ]]; then
  registry="ddc${suffix}acr"
  echo "A public release isn't available to pull. Azure will build the checked-in source in a new Basic Container Registry (additional monthly and build costs). No Docker installation needed."
else
  echo "Using the prebuilt versioned release (no Azure registry needed)."
fi

echo
echo "New resource group: $group ($location)"
echo "Azure Container Apps: one warm 0.25 vCPU / 0.5 GiB replica; private Blob Storage; managed identity."
echo "Azure charges for usage. Review pricing and set a budget alert: https://azure.microsoft.com/pricing/calculator/"
read -rp "Create these resources in your selected subscription? [y/N] " consent
[[ $consent == y || $consent == Y ]] || { echo "Cancelled. No resources created."; exit 0; }
read -rsp "Paste your Resend sending-only key (hidden): " key
echo
[[ $key == re_* && ${#key} -gt 8 ]] || { echo "Expected a Resend API key. Nothing created."; exit 1; }

work=$(mktemp -d)
created=false
cleanup() {
  status=$?
  rm -rf -- "$work"
  unset key
  if [[ $status != 0 && $created == true ]]; then
    echo "Setup stopped. Resources may remain billable in $group."
    echo "Inspect that new resource group in Azure Portal before retrying. No resources were deleted."
  fi
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM
azure() { az "$@" --subscription "$subscription" --only-show-errors; }
[[ $(azure group exists --name "$group") == false ]] || { echo "Resource group already exists; refusing to modify it."; exit 1; }
# New subscriptions may not have used these services before. Register only
# the providers needed by this install, after the user has consented.
providers=(Microsoft.App Microsoft.Storage Microsoft.ManagedIdentity)
[[ -z $registry ]] || providers+=(Microsoft.ContainerRegistry)
for provider in "${providers[@]}"; do
  if [[ $(azure provider show --namespace "$provider" --query registrationState -o tsv) != Registered ]]; then
    echo "Registering Azure service $provider..."
    azure provider register --namespace "$provider" --wait -o none
  fi
done
echo "Creating dedicated resource group..."
azure group create -n "$group" -l "$location" -o none
created=true
echo "Checking Azure can provision the private instance before building or deploying..."
# Use a fictional credential and public placeholder image for validation only.
# It does not create resources or send email. This catches regional/global
# quota and policy errors before paying for a container build.
if ! azure deployment group validate -g "$group" --template-file infra/azuredeploy.json \
  --parameters name="$app" location="$location" image=mcr.microsoft.com/dotnet/aspnet:10.0 year="$year" \
  adminEmail=admin@example.test sender=calendar@example.test resendApiKey=re_validation_placeholder \
  "existingEnvironmentResourceId=$existing_environment" -o none; then
  echo "Azure cannot provision the requested environment or resources. Review the error above."
  echo "If the subscription's environment quota is exhausted, reuse an existing environment or request a quota increase."
  exit 1
fi
if [[ -n "$registry" ]]; then
  echo "Building application from committed source in Azure (this can take several minutes)..."
  azure acr create -g "$group" -n "$registry" -l "$location" --sku Basic --admin-enabled false --role-assignment-mode rbac -o none
  mkdir "$work/source"
  git archive HEAD | tar -x -C "$work/source"
  azure acr build -r "$registry" -t daydropcal:initial "$work/source"
  digest=$(azure acr repository show -n "$registry" --image daydropcal:initial --query digest -o tsv)
  [[ $digest =~ ^sha256:[a-f0-9]{64}$ ]] || { echo "Could not resolve the built image digest."; exit 1; }
  server=$(azure acr show -n "$registry" --query loginServer -o tsv)
  image="$server/daydropcal@$digest"
fi

# Secure template parameter: never pass the key in command arguments or echo it.
# mktemp and umask protect this temporary file; EXIT removes it on success/failure.
export DDC_SETUP_KEY="$key"
unset key
python3 - "$work/parameters.json" "$app" "$image" "$registry" "$year" "$admin" "$sender" "$location" "$existing_environment" <<'PY'
import json, os, sys
path, app, image, registry, year, admin, sender, location, environment = sys.argv[1:]
params = dict(name=app, image=image, registryName=registry, year=int(year),
              location=location, existingEnvironmentResourceId=environment,
              adminEmail=admin, sender=sender, resendApiKey=os.environ['DDC_SETUP_KEY'])
with open(path, 'w') as file:
    json.dump({'$schema': 'https://schema.management.azure.com/schemas/2019-04-01/deploymentParameters.json#',
               'contentVersion': '1.0.0.0',
               'parameters': {name: {'value': value} for name, value in params.items()}}, file)
PY
unset DDC_SETUP_KEY
echo "Provisioning private storage, identity, and Container App..."
azure deployment group create -g "$group" -n daydropcal-install --template-file infra/azuredeploy.json --parameters "@$work/parameters.json" -o none
rm -f "$work/parameters.json"
hostname=$(azure deployment group show -g "$group" -n daydropcal-install --query properties.outputs.defaultHostname.value -o tsv)
echo "Waiting for the calendar to be ready (role assignments can take a few minutes)..."
for ((attempt=0; attempt<60; attempt++)); do
  if curl -fsS --max-time 10 "https://$hostname/healthz" >/dev/null 2>&1 && curl -fsS --max-time 10 "https://$hostname/admin/login" >/dev/null 2>&1; then
    echo
    echo "Your private calendar: https://$hostname"
    echo "Sign in as administrator: https://$hostname/admin/login"
    echo "Resource group: $group | App: $app"
    echo "Optional custom domain later: bash scripts/configure-domain.sh"
    echo "Request a sign-in link yourself, then follow https://daydropcal.com/create-calendar."
    exit 0
  fi
  sleep 5
done
echo "The app has been provisioned but is not ready yet. Check its revision status in Azure Portal."
echo "Resource group: $group | App: $app | URL: https://$hostname"
exit 1
