@description('Unique name for this instance (lowercase letters, digits, hyphens).')
@minLength(3)
@maxLength(24)
param name string = 'daydropcal-${uniqueString(resourceGroup().id)}'
param location string = resourceGroup().location
@description('Pinned DayDropCal container image. The default requires anonymous GitHub Container Registry access.')
param image string = 'ghcr.io/harder-labs/daydropcal@sha256:df82a36a7f348afe0ce3697521d52f32a5713bb66a4d39ee4d3ee950adeb431e'
@description('Optional name of an existing ACR in this resource group. Leave empty for a public image.')
param registryName string = ''
@description('Calendar year.')
@minValue(2000)
@maxValue(2099)
param year int = int(utcNow('yyyy'))
@description('Your administrator email address.')
param adminEmail string
@description('Verified Resend From address, e.g. Family Countdown <calendar@notify.example.com>.')
param sender string
@description('Resend sending-only API key. This is a secure parameter.')
@secure()
param resendApiKey string
@description('Empty uses the generated HTTPS hostname.')
param publicOrigin string = ''
@description('Optional existing Container Apps environment resource ID in this subscription and region. Empty creates a dedicated environment.')
param existingEnvironmentResourceId string = ''
var useExistingEnvironment = !empty(existingEnvironmentResourceId)
resource sharedEnvironment 'Microsoft.App/managedEnvironments@2024-03-01' existing = if (useExistingEnvironment) {
  scope: resourceGroup(useExistingEnvironment ? split(existingEnvironmentResourceId, '/')[4] : resourceGroup().name)
  name: useExistingEnvironment ? split(existingEnvironmentResourceId, '/')[8] : '${name}-env'
}
var environmentId = useExistingEnvironment ? sharedEnvironment!.id : environment!.id
var defaultDomain = useExistingEnvironment ? sharedEnvironment!.properties.defaultDomain : environment!.properties.defaultDomain

resource storage 'Microsoft.Storage/storageAccounts@2023-05-01' = {
  name: 'ddc${uniqueString(resourceGroup().id)}'
  location: location
  sku: { name: 'Standard_LRS' }
  kind: 'StorageV2'
  properties: {
    supportsHttpsTrafficOnly: true
    minimumTlsVersion: 'TLS1_2'
    allowBlobPublicAccess: false
    allowSharedKeyAccess: false
  }
}
resource blobs 'Microsoft.Storage/storageAccounts/blobServices@2023-05-01' = {
  parent: storage
  name: 'default'
  properties: {
    isVersioningEnabled: true
    deleteRetentionPolicy: { enabled: true, days: 7 }
  }
}
resource containers 'Microsoft.Storage/storageAccounts/blobServices/containers@2023-05-01' = [for container in ['content', 'media', 'state']: {
  parent: blobs
  name: container
  properties: { publicAccess: 'None' }
}]
resource identity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: '${name}-id'
  location: location
}
resource storageRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(storage.id, identity.id, 'blob-contributor')
  scope: storage
  properties: {
    principalId: identity.properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', 'ba92f5b4-2d11-453d-a403-e96b0029c9fe')
  }
}
resource registry 'Microsoft.ContainerRegistry/registries@2023-07-01' existing = if (!empty(registryName)) {
  name: registryName
}
resource registryRole 'Microsoft.Authorization/roleAssignments@2022-04-01' = if (!empty(registryName)) {
  name: guid(registry.id, identity.id, 'acr-pull')
  scope: registry
  properties: {
    principalId: identity.properties.principalId
    principalType: 'ServicePrincipal'
    roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '7f951dda-4ed3-4680-a7ca-43fe172d538d')
  }
}

resource environment 'Microsoft.App/managedEnvironments@2024-03-01' = if (!useExistingEnvironment) {
  name: '${name}-env'
  location: location
  properties: {
    workloadProfiles: [
      {
        name: 'Consumption'
        workloadProfileType: 'Consumption'
      }
    ]
    appLogsConfiguration: {
      // The Azure API expects a null destination for no persisted logs.
      destination: null
    }
  }
}

resource app 'Microsoft.App/containerApps@2024-03-01' = {
  name: name
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: { '${identity.id}': {} }
  }
  properties: {
    environmentId: environmentId
    workloadProfileName: 'Consumption'
    configuration: {
      activeRevisionsMode: 'Single'
      secrets: [{ name: 'resend-api-key', value: resendApiKey }]
      registries: empty(registryName) ? [] : [{
        server: registry!.properties.loginServer
        identity: identity.id
      }]
      ingress: {
        external: true
        targetPort: 8080
        allowInsecure: false
        transport: 'auto'
      }
    }
    template: {
      containers: [
        {
          name: 'web'
          image: image
          resources: {
            cpu: json('0.25')
            memory: '0.5Gi'
          }
          env: [
            { name: 'Calendar__Mode', value: 'Private' }
            { name: 'Calendar__PublicOrigin', value: empty(publicOrigin) ? 'https://${name}.${defaultDomain}' : publicOrigin }
            { name: 'Calendar__TrustAzureIngress', value: 'true' }
            { name: 'Calendar__Year', value: string(year) }
            { name: 'Calendar__AdminEmail', value: adminEmail }
            { name: 'Storage__ServiceUri', value: storage.properties.primaryEndpoints.blob }
            { name: 'Storage__ManagedIdentityClientId', value: identity.properties.clientId }
            { name: 'Email__From', value: sender }
            { name: 'Email__ApiKey', secretRef: 'resend-api-key' }
            { name: 'Notifications__Enabled', value: 'true' }
          ]
          probes: [
            {
              type: 'Startup'
              httpGet: { path: '/healthz', port: 8080, scheme: 'HTTP' }
              periodSeconds: 2
              failureThreshold: 30
            }
            {
              type: 'Readiness'
              httpGet: { path: '/healthz', port: 8080, scheme: 'HTTP' }
              periodSeconds: 10
            }
            {
              type: 'Liveness'
              httpGet: { path: '/healthz', port: 8080, scheme: 'HTTP' }
              periodSeconds: 20
            }
          ]
        }
      ]
      scale: { minReplicas: 1, maxReplicas: 1 }
    }
  }
  dependsOn: [containers, storageRole, registryRole]
}

output appName string = app.name
output defaultHostname string = app.properties.configuration.ingress.fqdn
output verificationId string = app.properties.customDomainVerificationId
output calendarUrl string = 'https://${app.properties.configuration.ingress.fqdn}'
output adminUrl string = 'https://${app.properties.configuration.ingress.fqdn}/admin/login'
