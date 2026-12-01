@description('Base name for the demonstration app and its environment.')
@minLength(3)
@maxLength(24)
param name string = 'daydropcal-demo'

param location string = resourceGroup().location

@description('OCI image with a pinned tag or digest.')
param image string

@description('Exact final HTTPS origin without a trailing slash; empty uses the default Container Apps hostname.')
param publicOrigin string = ''

@description('Optional private registry hostname for test deployments; leave empty for public GHCR images.')
param registryServer string = ''

@description('Existing user-assigned identity with pull access to the optional private registry.')
param registryIdentityResourceId string = ''

@description('Keep 0 warm replicas for the disposable public demo; set 1 for an isolated warm-replica test.')
@minValue(0)
@maxValue(1)
param minReplicas int = 0

resource environment 'Microsoft.App/managedEnvironments@2024-03-01' = {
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
  identity: empty(registryIdentityResourceId) ? { type: 'None' } : {
    type: 'UserAssigned'
    userAssignedIdentities: {
      '${registryIdentityResourceId}': {}
    }
  }
  properties: {
    environmentId: environment.id
    workloadProfileName: 'Consumption'
    configuration: {
      activeRevisionsMode: 'Single'
      registries: empty(registryServer) ? [] : [
        {
          server: registryServer
          identity: registryIdentityResourceId
        }
      ]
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
            { name: 'Calendar__Mode', value: 'Demo' }
            { name: 'Calendar__PublicOrigin', value: empty(publicOrigin) ? 'https://${name}.${environment.properties.defaultDomain}' : publicOrigin }
            { name: 'Calendar__TrustAzureIngress', value: 'true' }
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
      scale: {
        minReplicas: minReplicas
        maxReplicas: 1
      }
    }
  }
}

output appName string = app.name
output defaultHostname string = app.properties.configuration.ingress.fqdn
output verificationId string = app.properties.customDomainVerificationId
