#!/usr/bin/env bash
# Optional subdomain and Azure-managed HTTPS certificate for an existing instance.
set -euo pipefail
az account show --query name -o tsv
read -rp "Subscription ID (Enter for current): " sub
sub=${sub:-$(az account show --query id -o tsv)}
azure() { az "$@" --subscription "$sub" --only-show-errors; }
read -rp "DayDropCal resource group: " group
read -rp "Container App name [$group]: " app
app=${app:-$group}
read -rp "New subdomain (e.g. calendar.example.com): " domain
[[ $domain =~ ^[a-z0-9]([a-z0-9.-]*[a-z0-9])?\.[a-z0-9]+\.[a-z0-9]+$ && $domain != *..* ]] || { echo "Enter a subdomain without https:// or a path."; exit 1; }
hostname=$(azure containerapp show -g "$group" -n "$app" --query properties.configuration.ingress.fqdn -o tsv)
verify=$(azure containerapp show -g "$group" -n "$app" --query properties.customDomainVerificationId -o tsv)
environment=$(azure containerapp show -g "$group" -n "$app" --query properties.environmentId -o tsv)
echo "Add the following DNS records (full names; your DNS provider may expect the relative names):"
printf 'CNAME %s → %s\nTXT asuid.%s → %s\n' "$domain" "$hostname" "$domain" "$verify"
echo "Use direct DNS, not a proxy or redirect. Wait for propagation."
echo "This changes the calendar's primary URL, and existing sign-in links/sessions at the old hostname will no longer work."
read -rp "Records are ready; bind the domain and switch the app URL? [y/N] " yes
[[ $yes == y || $yes == Y ]] || { echo "No changes made."; exit 0; }
azure containerapp hostname add -g "$group" -n "$app" --hostname "$domain" -o none
azure containerapp hostname bind -g "$group" -n "$app" --hostname "$domain" --environment "${environment##*/}" --validation-method CNAME -o none
azure containerapp update -g "$group" -n "$app" --set-env-vars "Calendar__PublicOrigin=https://$domain" -o none
echo "New sign-in URL: https://$domain/admin/login"
