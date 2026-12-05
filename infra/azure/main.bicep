// SocialButterfly on Azure: Container Apps (API + Functions worker), ACR, Azure SQL,
// Service Bus, Blob Storage and Log Analytics. Deployed by .github/workflows/deploy.yml.
//
// The workflow runs this template twice per release:
//   1. deployApps=false  -> creates/updates the registry and data services (images don't exist yet on a first run)
//   2. deployApps=true   -> creates/updates both container apps with the freshly pushed image tags
// See docs/AZURE_CICD.md for first-time setup.

targetScope = 'resourceGroup'

@description('Short lowercase prefix for resource names (3-11 chars).')
@minLength(3)
@maxLength(11)
param namePrefix string = 'sbfly'

@allowed(['centralindia', 'southindia', 'westindia'])
param location string = 'centralindia'

@description('false on the first pass (infrastructure only), true once images are in ACR.')
param deployApps bool = false

@description('Full image reference for the API, e.g. myacr.azurecr.io/socialbutterfly-api:<sha>.')
param apiImage string = ''

@description('Full image reference for the Functions worker.')
param functionsImage string = ''

@description('Maximum API replicas. Sign-in abuse state, proof-of-work replay protection and SignalR chat delivery are shared through Redis, so values above 1 are safe.')
@minValue(1)
@maxValue(10)
param apiMaxReplicas int = 1

@description('Azure Managed Redis SKU (shared cache, sign-in abuse state, SignalR backplane). Balanced_B0 is the smallest.')
param redisSkuName string = 'Balanced_B0'

// ---------- Database ----------
param sqlAdminLogin string = 'sbflyadmin'
@secure()
param sqlAdminPassword string
@description('Azure SQL Database SKU. S0 avoids serverless auto-pause cold starts.')
param sqlSkuName string = 'S0'

// ---------- Application secrets / settings ----------
@secure()
@minLength(32)
param jwtSecret string
param adminEmail string
@secure()
param adminPassword string

@secure()
param nvidiaApiKey string = ''
param genAiModel string = ''
@description('Content-safety classifier for writing assistants, e.g. nvidia/llama-3.1-nemoguard-8b-content-safety. Empty turns the check off.')
param genAiSafetyModel string = ''
@description('Model calls one member may make per UTC day (0 = unlimited).')
param genAiDailyCallsPerUser string = '100'
@description('Model calls all members together may make per UTC day, a spending cap (0 = unlimited).')
param genAiDailyCallsTotal string = '0'

param smtpHost string = ''
param smtpPort int = 587
param smtpUsername string = ''
@secure()
param smtpPassword string = ''
param smtpFromAddress string = ''

@secure()
param giphyApiKey string = ''

// ---------- Social sign-in (each provider turns on when its values are set) and MFA ----------
param googleClientId string = ''
@secure()
param googleClientSecret string = ''
param githubClientId string = ''
@secure()
param githubClientSecret string = ''
param facebookAppId string = ''
@secure()
param facebookAppSecret string = ''
@description('Apple Services ID, e.g. com.example.web')
param appleClientId string = ''
param appleTeamId string = ''
param appleKeyId string = ''
@description('Contents of the Apple .p8 private key (PEM).')
@secure()
param applePrivateKey string = ''
@description('Key that encrypts authenticator-app secrets at rest (32+ random characters). If empty it is derived from jwtSecret, and rotating jwtSecret would then reset everyone\'s authenticator setup.')
@secure()
param mfaKey string = ''

@minLength(1)
param privacyBusinessName string
@minLength(1)
param privacyBusinessAddress string
@minLength(1)
param privacySupportEmail string
@minLength(1)
param privacyEmail string
@minLength(1)
param privacyGrievanceOfficer string

@description('Custom domain served by the API app (e.g. app.example.com). Leave empty to use the Container Apps default hostname.')
param customHostname string = ''

// ---------- Names ----------
var suffix = uniqueString(resourceGroup().id)
var acrName = take('${namePrefix}acr${suffix}', 50)
var storageName = take('${namePrefix}st${suffix}', 24)
var apiAppName = '${namePrefix}-api'
var functionsAppName = '${namePrefix}-func'
var infraSubnetPrefix = '10.10.0.0/23'
var queueNames = [
  'post-notifications'
  'friend-requests'
  'chat-messages'
  'verification-codes'
  'image-generation'
]

// ---------- Monitoring ----------
resource logs 'Microsoft.OperationalInsights/workspaces@2023-09-01' = {
  name: '${namePrefix}-logs'
  location: location
  properties: {
    sku: { name: 'PerGB2018' }
    retentionInDays: 180
  }
}

resource blobService 'Microsoft.Storage/storageAccounts/blobServices@2023-05-01' = {
  parent: storage
  name: 'default'
  properties: {
    deleteRetentionPolicy: { enabled: true, days: 180 }
  }
}

resource blobServiceDiagnostics 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = {
  name: 'security-logs'
  scope: blobService
  properties: {
    workspaceId: logs.id
    logs: [{ categoryGroup: 'allLogs', enabled: true }]
  }
}

resource acrDiagnostics 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = {
  name: 'security-logs'
  scope: acr
  properties: {
    workspaceId: logs.id
    logs: [{ categoryGroup: 'allLogs', enabled: true }]
  }
}

resource vaultDiagnostics 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = {
  name: 'security-logs'
  scope: vault
  properties: {
    workspaceId: logs.id
    logs: [{ categoryGroup: 'allLogs', enabled: true }]
  }
}

resource sqlDbDiagnostics 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = {
  name: 'security-logs'
  scope: sqlDb
  properties: {
    workspaceId: logs.id
    logs: [{ categoryGroup: 'allLogs', enabled: true }]
  }
}

resource serviceBusDiagnostics 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = {
  name: 'security-logs'
  scope: serviceBus
  properties: {
    workspaceId: logs.id
    logs: [{ categoryGroup: 'allLogs', enabled: true }]
  }
}

resource databaseAudit 'Microsoft.Sql/servers/databases/auditingSettings@2023-08-01-preview' = {
  parent: sqlDb
  name: 'default'
  properties: {
    state: 'Enabled'
    isAzureMonitorTargetEnabled: true
    auditActionsAndGroups: [
      'SUCCESSFUL_DATABASE_AUTHENTICATION_GROUP'
      'FAILED_DATABASE_AUTHENTICATION_GROUP'
    ]
  }
  dependsOn: [sqlDbDiagnostics]
}

resource redisDiagnostics 'Microsoft.Insights/diagnosticSettings@2021-05-01-preview' = {
  name: 'security-logs'
  scope: redisDb
  properties: {
    workspaceId: logs.id
    logs: [{ category: 'ConnectionEvents', enabled: true }]
  }
}

resource grievanceContacts 'Microsoft.Insights/actionGroups@2023-01-01' = {
  name: '${namePrefix}-grievances'
  location: 'global'
  properties: {
    groupShortName: 'grievances'
    enabled: true
    emailReceivers: [{ name: 'Officer', emailAddress: privacyEmail, useCommonAlertSchema: true }]
  }
}

resource grievanceAlert 'Microsoft.Insights/scheduledQueryRules@2023-12-01' = {
  name: '${namePrefix}-grievance-intake'
  location: location
  properties: {
    displayName: 'New SocialButterfly grievance'
    severity: 1
    evaluationFrequency: 'PT5M'
    windowSize: 'PT15M'
    scopes: [logs.id]
    skipQueryValidation: true
    autoMitigate: false
    criteria: {
      allOf: [{
        query: 'ContainerAppConsoleLogs_CL | where Log_s contains "Member grievance received"'
        timeAggregation: 'Count'
        operator: 'GreaterThan'
        threshold: 0
        failingPeriods: { numberOfEvaluationPeriods: 1, minFailingPeriodsToAlert: 1 }
      }]
    }
    actions: { actionGroups: [grievanceContacts.id] }
  }
}

// ---------- Network ----------
// A known infrastructure subnet lets the API trust the ingress proxy range (Security:TrustedNetworks).
resource vnet 'Microsoft.Network/virtualNetworks@2024-01-01' = {
  name: '${namePrefix}-vnet'
  location: location
  properties: {
    addressSpace: { addressPrefixes: [ '10.10.0.0/16' ] }
    subnets: [
      {
        name: 'aca-infra'
        properties: {
          addressPrefix: infraSubnetPrefix
          delegations: [
            {
              name: 'aca'
              properties: { serviceName: 'Microsoft.App/environments' }
            }
          ]
        }
      }
    ]
  }
}

// ---------- Registry and identity ----------
resource acr 'Microsoft.ContainerRegistry/registries@2023-07-01' = {
  name: acrName
  location: location
  sku: { name: 'Basic' }
  properties: {
    adminUserEnabled: false
  }
}

resource appIdentity 'Microsoft.ManagedIdentity/userAssignedIdentities@2023-01-31' = {
  name: '${namePrefix}-apps-id'
  location: location
}

var acrPullRoleId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '7f951dda-4ed3-4680-a7ca-43fe172d538d')
resource acrPull 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(acr.id, appIdentity.id, acrPullRoleId)
  scope: acr
  properties: {
    roleDefinitionId: acrPullRoleId
    principalId: appIdentity.properties.principalId
    principalType: 'ServicePrincipal'
  }
}

// ---------- Storage (media + Functions host state; must be one account, see Functions Program.cs) ----------
resource storage 'Microsoft.Storage/storageAccounts@2023-05-01' = {
  name: storageName
  location: location
  sku: { name: 'Standard_LRS' }
  kind: 'StorageV2'
  properties: {
    allowBlobPublicAccess: false
    minimumTlsVersion: 'TLS1_2'
    supportsHttpsTrafficOnly: true
  }
}
var storageConnection = 'DefaultEndpointsProtocol=https;AccountName=${storage.name};AccountKey=${storage.listKeys().keys[0].value};EndpointSuffix=${environment().suffixes.storage}'

// ---------- Service Bus ----------
resource serviceBus 'Microsoft.ServiceBus/namespaces@2022-10-01-preview' = {
  name: '${namePrefix}-sb-${suffix}'
  location: location
  sku: { name: 'Standard', tier: 'Standard' }
  properties: {
    minimumTlsVersion: '1.2'
  }
}

resource queues 'Microsoft.ServiceBus/namespaces/queues@2022-10-01-preview' = [for queue in queueNames: {
  parent: serviceBus
  name: queue
  properties: {
    maxDeliveryCount: 10
    deadLetteringOnMessageExpiration: true
    defaultMessageTimeToLive: 'P7D'
  }
}]

resource serviceBusAppRule 'Microsoft.ServiceBus/namespaces/authorizationRules@2022-10-01-preview' = {
  parent: serviceBus
  name: 'app-send-listen'
  properties: { rights: [ 'Send', 'Listen' ] }
}
var serviceBusConnection = serviceBusAppRule.listKeys().primaryConnectionString

// ---------- Azure Managed Redis ----------
// One small instance shared by every API replica: RAG cache, sign-in abuse counters, single-use
// proof-of-work claims, the privacy-job lease and the SignalR backplane. TLS only.
resource redis 'Microsoft.Cache/redisEnterprise@2025-04-01' = {
  name: take('${namePrefix}-redis-${suffix}', 60)
  location: location
  sku: { name: redisSkuName }
  properties: { minimumTlsVersion: '1.2' }
}

resource redisDb 'Microsoft.Cache/redisEnterprise/databases@2025-04-01' = {
  parent: redis
  name: 'default'
  properties: {
    clientProtocol: 'Encrypted'
    port: 10000
    // A single endpoint (no client-side cluster mode): what SignalR pub/sub and Lua scripts need.
    clusteringPolicy: 'EnterpriseCluster'
    // Every key the app writes has a TTL, so only those are ever evicted under memory pressure.
    evictionPolicy: 'VolatileLRU'
    accessKeysAuthentication: 'Enabled'
  }
}

var redisConnection = '${redis.properties.hostName}:10000,password=${redisDb.listKeys().primaryKey},ssl=True,abortConnect=False,connectTimeout=1500,syncTimeout=1500,asyncTimeout=1500'

// ---------- Azure SQL ----------
resource sqlServer 'Microsoft.Sql/servers@2023-08-01-preview' = {
  name: '${namePrefix}-sql-${suffix}'
  location: location
  properties: {
    administratorLogin: sqlAdminLogin
    administratorLoginPassword: sqlAdminPassword
    minimalTlsVersion: '1.2'
    publicNetworkAccess: 'Enabled'
  }
}

resource sqlAllowAzure 'Microsoft.Sql/servers/firewallRules@2023-08-01-preview' = {
  parent: sqlServer
  name: 'AllowAzureServices'
  properties: { startIpAddress: '0.0.0.0', endIpAddress: '0.0.0.0' }
}

resource sqlDb 'Microsoft.Sql/servers/databases@2023-08-01-preview' = {
  parent: sqlServer
  name: 'SocialMedia'
  location: location
  sku: { name: sqlSkuName }
}
var sqlConnection = 'Server=tcp:${sqlServer.properties.fullyQualifiedDomainName},1433;Initial Catalog=${sqlDb.name};User ID=${sqlAdminLogin};Password=${sqlAdminPassword};Encrypt=True;TrustServerCertificate=False;Connection Timeout=30;'

// ---------- Container Apps environment ----------
resource appEnv 'Microsoft.App/managedEnvironments@2024-03-01' = {
  name: '${namePrefix}-env'
  location: location
  properties: {
    appLogsConfiguration: {
      destination: 'log-analytics'
      logAnalyticsConfiguration: {
        customerId: logs.properties.customerId
        sharedKey: logs.listKeys().primarySharedKey
      }
    }
    vnetConfiguration: {
      infrastructureSubnetId: vnet.properties.subnets[0].id
      internal: false
    }
    workloadProfiles: [
      { name: 'Consumption', workloadProfileType: 'Consumption' }
    ]
  }
}

var publicHost = empty(customHostname) ? '${apiAppName}.${appEnv.properties.defaultDomain}' : customHostname
var publicOrigin = 'https://${publicHost}'

// ---------- Key Vault: the only place secret values are stored ----------
// The Container Apps hold Key Vault *references* (read with the apps' managed identity), never
// the values. Rotating a secret in Key Vault reaches the apps within ~30 minutes, or at once on
// a new revision. Optional secrets exist only when a value is supplied.
var secretValues = {
  'sql-connection': sqlConnection
  'storage-connection': storageConnection
  'servicebus-connection': serviceBusConnection
  'redis-connection': redisConnection
  'jwt-secret': jwtSecret
  'admin-password': adminPassword
  'nvidia-api-key': nvidiaApiKey
  'smtp-password': smtpPassword
  'giphy-api-key': giphyApiKey
  'google-client-secret': googleClientSecret
  'github-client-secret': githubClientSecret
  'facebook-app-secret': facebookAppSecret
  'apple-private-key': applePrivateKey
  'mfa-key': mfaKey
}
// Only for providers whose public id is set too; a lone secret enables nothing.
var authSecretNames = concat(
  empty(googleClientId) || empty(googleClientSecret) ? [] : [ 'google-client-secret' ],
  empty(githubClientId) || empty(githubClientSecret) ? [] : [ 'github-client-secret' ],
  empty(facebookAppId) || empty(facebookAppSecret) ? [] : [ 'facebook-app-secret' ],
  empty(appleClientId) || empty(applePrivateKey) ? [] : [ 'apple-private-key' ],
  empty(mfaKey) ? [] : [ 'mfa-key' ])
var optionalSecretNames = concat(
  empty(nvidiaApiKey) ? [] : [ 'nvidia-api-key' ],
  empty(smtpPassword) ? [] : [ 'smtp-password' ],
  empty(giphyApiKey) ? [] : [ 'giphy-api-key' ])
var sharedSecretNames = concat([ 'sql-connection', 'storage-connection', 'servicebus-connection' ], optionalSecretNames)
var apiSecretNames = concat(sharedSecretNames, [ 'jwt-secret', 'admin-password', 'redis-connection' ], authSecretNames)
var allSecretNames = apiSecretNames // The API uses every secret; Functions uses a subset.

resource vault 'Microsoft.KeyVault/vaults@2023-07-01' = {
  name: take('${namePrefix}kv${suffix}', 24)
  location: location
  properties: {
    tenantId: subscription().tenantId
    sku: { family: 'A', name: 'standard' }
    enableRbacAuthorization: true // Azure RBAC, no access policies.
    enableSoftDelete: true
    softDeleteRetentionInDays: 90
    enablePurgeProtection: true // A deleted secret or vault can be recovered, never destroyed early.
    publicNetworkAccess: 'Enabled'
  }
}

resource vaultSecrets 'Microsoft.KeyVault/vaults/secrets@2023-07-01' = [for name in allSecretNames: {
  parent: vault
  name: name
  properties: { value: secretValues[name], contentType: 'text/plain' }
}]

// Read-only access to secret values for the apps' identity; nothing else can read them by default.
var keyVaultSecretsUserRoleId = subscriptionResourceId('Microsoft.Authorization/roleDefinitions', '4633458b-17de-408a-b874-0445c86b69e6')
resource appsReadSecrets 'Microsoft.Authorization/roleAssignments@2022-04-01' = {
  name: guid(vault.id, appIdentity.id, keyVaultSecretsUserRoleId)
  scope: vault
  properties: {
    roleDefinitionId: keyVaultSecretsUserRoleId
    principalId: appIdentity.properties.principalId
    principalType: 'ServicePrincipal'
  }
}

// Versionless URLs: the apps always read the current version of each secret.
var sharedSecrets = map(sharedSecretNames, name => { name: name, keyVaultUrl: '${vault.properties.vaultUri}secrets/${name}', identity: appIdentity.id })
var apiSecrets = map(apiSecretNames, name => { name: name, keyVaultUrl: '${vault.properties.vaultUri}secrets/${name}', identity: appIdentity.id })

var smtpEnv = concat([
  { name: 'Smtp__Host', value: smtpHost }
  { name: 'Smtp__Port', value: string(smtpPort) }
  { name: 'Smtp__UseStartTls', value: 'true' }
  { name: 'Smtp__Username', value: smtpUsername }
  { name: 'Smtp__FromAddress', value: smtpFromAddress }
], empty(smtpPassword) ? [] : [ { name: 'Smtp__Password', secretRef: 'smtp-password' } ])

var aiEnv = concat([
  { name: 'ImageGeneration__Provider', value: 'Nim' }
], empty(nvidiaApiKey) ? [] : [
  { name: 'GenAI__ApiKey', secretRef: 'nvidia-api-key' }
  { name: 'ImageGeneration__Nim__ApiKey', secretRef: 'nvidia-api-key' }
  { name: 'Embeddings__ApiKey', secretRef: 'nvidia-api-key' }
], empty(genAiModel) ? [] : [ { name: 'GenAI__Model', value: genAiModel } ], [
  { name: 'GenAI__Quota__DailyCallsPerUser', value: genAiDailyCallsPerUser }
  { name: 'GenAI__Quota__DailyCallsTotal', value: genAiDailyCallsTotal }
], empty(genAiSafetyModel) ? [] : [
  { name: 'GenAI__Safety__Model', value: genAiSafetyModel }
  { name: 'GenAI__Safety__Required', value: 'true' }
])

var authEnv = concat(
  contains(authSecretNames, 'google-client-secret') ? [
    { name: 'Authentication__Google__ClientId', value: googleClientId }
    { name: 'Authentication__Google__ClientSecret', secretRef: 'google-client-secret' }
  ] : [],
  contains(authSecretNames, 'github-client-secret') ? [
    { name: 'Authentication__GitHub__ClientId', value: githubClientId }
    { name: 'Authentication__GitHub__ClientSecret', secretRef: 'github-client-secret' }
  ] : [],
  contains(authSecretNames, 'facebook-app-secret') ? [
    { name: 'Authentication__Facebook__AppId', value: facebookAppId }
    { name: 'Authentication__Facebook__AppSecret', secretRef: 'facebook-app-secret' }
  ] : [],
  contains(authSecretNames, 'apple-private-key') ? [
    { name: 'Authentication__Apple__ClientId', value: appleClientId }
    { name: 'Authentication__Apple__TeamId', value: appleTeamId }
    { name: 'Authentication__Apple__KeyId', value: appleKeyId }
    { name: 'Authentication__Apple__PrivateKey', secretRef: 'apple-private-key' }
  ] : [],
  contains(authSecretNames, 'mfa-key') ? [ { name: 'Security__MfaKey', secretRef: 'mfa-key' } ] : [])

var apiEnv = concat([
  { name: 'ASPNETCORE_ENVIRONMENT', value: 'Production' }
  { name: 'ConnectionStrings__Con', secretRef: 'sql-connection' }
  { name: 'ConnectionStrings__blobs', secretRef: 'storage-connection' }
  { name: 'ConnectionStrings__servicebus', secretRef: 'servicebus-connection' }
  { name: 'Redis__ConnectionString', secretRef: 'redis-connection' }
  { name: 'SignalR__RedisBackplane', value: 'true' }
  { name: 'Blob__PublicBaseUrl', value: '/api/PublicMedia' }
  { name: 'Database__ApplyMigrations', value: 'true' }
  { name: 'JWT__Secret', secretRef: 'jwt-secret' }
  { name: 'JWT__ValidIssuer', value: publicOrigin }
  { name: 'JWT__ValidAudience', value: publicOrigin }
  { name: 'Security__AllowedOrigins__0', value: publicOrigin }
  { name: 'Security__TrustedNetworks__0', value: infraSubnetPrefix }
  { name: 'Admin__Email', value: adminEmail }
  { name: 'Admin__Password', secretRef: 'admin-password' }
  { name: 'Privacy__BusinessName', value: privacyBusinessName }
  { name: 'Privacy__BusinessAddress', value: privacyBusinessAddress }
  { name: 'Privacy__SupportEmail', value: privacySupportEmail }
  { name: 'Privacy__PrivacyEmail', value: privacyEmail }
  { name: 'Privacy__GrievanceOfficer', value: privacyGrievanceOfficer }
  { name: 'Privacy__GuardianVerificationEnabled', value: 'false' }
], smtpEnv, aiEnv, empty(giphyApiKey) ? [] : [ { name: 'Giphy__ApiKey', secretRef: 'giphy-api-key' } ], authEnv)

var functionsEnv = concat([
  { name: 'FUNCTIONS_WORKER_RUNTIME', value: 'dotnet-isolated' }
  { name: 'AzureWebJobsStorage', secretRef: 'storage-connection' }
  { name: 'ConnectionStrings__Con', secretRef: 'sql-connection' }
  { name: 'ServiceBusConnection', secretRef: 'servicebus-connection' }
  { name: 'ChatQueueName', value: 'chat-messages' }
  { name: 'PostNotificationsQueueName', value: 'post-notifications' }
  { name: 'FriendRequestsQueueName', value: 'friend-requests' }
  { name: 'VerificationQueueName', value: 'verification-codes' }
  { name: 'ImageGenerationQueueName', value: 'image-generation' }
  { name: 'DurableTaskHubName', value: 'chatdelivery' }
  { name: 'WEBSITE_HOSTNAME', value: 'localhost:80' }
  { name: 'AzureFunctionsJobHost__logging__console__isEnabled', value: 'true' }
], smtpEnv, aiEnv)

resource apiApp 'Microsoft.App/containerApps@2024-03-01' = if (deployApps) {
  name: apiAppName
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: { '${appIdentity.id}': {} }
  }
  properties: {
    environmentId: appEnv.id
    workloadProfileName: 'Consumption'
    configuration: {
      activeRevisionsMode: 'Single'
      ingress: {
        external: true
        targetPort: 8080
        transport: 'auto'
        allowInsecure: false
      }
      registries: [ { server: acr.properties.loginServer, identity: appIdentity.id } ]
      secrets: apiSecrets
    }
    template: {
      containers: [
        {
          name: 'api'
          image: apiImage
          resources: { cpu: json('0.5'), memory: '1Gi' }
          env: apiEnv
        }
      ]
      scale: { minReplicas: 1, maxReplicas: apiMaxReplicas }
    }
  }
  dependsOn: [ acrPull, queues, sqlAllowAzure, appsReadSecrets, vaultSecrets ]
}

resource functionsApp 'Microsoft.App/containerApps@2024-03-01' = if (deployApps) {
  name: functionsAppName
  location: location
  identity: {
    type: 'UserAssigned'
    userAssignedIdentities: { '${appIdentity.id}': {} }
  }
  properties: {
    environmentId: appEnv.id
    workloadProfileName: 'Consumption'
    configuration: {
      activeRevisionsMode: 'Single'
      registries: [ { server: acr.properties.loginServer, identity: appIdentity.id } ]
      secrets: sharedSecrets
    }
    template: {
      containers: [
        {
          name: 'functions'
          image: functionsImage
          resources: { cpu: json('0.5'), memory: '1Gi' }
          env: functionsEnv
        }
      ]
      // Durable orchestrations and Service Bus triggers need an always-on host.
      scale: { minReplicas: 1, maxReplicas: 1 }
    }
  }
  dependsOn: [ acrPull, queues, sqlAllowAzure, appsReadSecrets, vaultSecrets ]
}

output acrName string = acr.name
output acrLoginServer string = acr.properties.loginServer
output apiUrl string = publicOrigin
output keyVaultName string = vault.name
