param name string
param location string
param databaseName string

resource account 'Microsoft.DocumentDB/databaseAccounts@2024-05-15' = {
  name: name
  location: location
  kind: 'GlobalDocumentDB'
  properties: {
    databaseAccountOfferType: 'Standard'
    locations: [
      {
        locationName: location
        failoverPriority: 0
      }
    ]
    consistencyPolicy: {
      defaultConsistencyLevel: 'Session'
    }
    capabilities: [
      {
        name: 'EnableServerless'
      }
    ]
    minimalTlsVersion: 'Tls12'
  }
}

resource database 'Microsoft.DocumentDB/databaseAccounts/sqlDatabases@2024-05-15' = {
  parent: account
  name: databaseName
  properties: {
    resource: {
      id: databaseName
    }
  }
}

var containers = [
  {
    name: 'AgentDefinitions'
    partitionKey: '/id'
    ttl: null
  }
  {
    name: 'Agents'
    partitionKey: '/FactoryId'
    ttl: null
  }
  {
    name: 'DeviceSessions'
    partitionKey: '/id'
    ttl: 600
  }
  {
    name: 'Factories'
    partitionKey: '/ProjectId'
    ttl: null
  }
  {
    name: 'Organisations'
    partitionKey: '/id'
    ttl: null
  }
  {
    name: 'Projects'
    partitionKey: '/OrganisationId'
    ttl: null
  }
  {
    name: 'Repos'
    partitionKey: '/ProjectId'
    ttl: null
  }
  {
    name: 'Tokens'
    partitionKey: '/userId'
    ttl: 14400
  }
  {
    name: 'Users'
    partitionKey: '/id'
    ttl: null
  }
  {
    name: 'WorkItemClaims'
    partitionKey: '/providerId'
    ttl: null
  }
  {
    name: 'WorkItemProviders'
    partitionKey: '/id'
    ttl: null
  }
]

resource container 'Microsoft.DocumentDB/databaseAccounts/sqlDatabases/containers@2024-05-15' = [for item in containers: {
  parent: database
  name: item.name
  properties: {
    resource: union({
      id: item.name
      partitionKey: {
        paths: [
          item.partitionKey
        ]
        kind: 'Hash'
      }
    }, item.ttl == null ? {} : {
      defaultTtl: item.ttl
    })
  }
}]

output endpoint string = account.properties.documentEndpoint
@secure()
output key string = account.listKeys().primaryMasterKey
