targetScope = 'resourceGroup'

var location string = resourceGroup().location
var environment string = 'dev'

@description('Prefix used for development resource names.')
@minLength(2)
@maxLength(12)
param prefix string = 'aifactory'

var fullPrefix = '${prefix}${environment}'

var suffix = take(uniqueString(resourceGroup().id), 12)
var databaseName = 'AI-Factory-Development'

module storage '../../Modules/Storage/storageAccount.bicep' = {
  name: 'storage'
  params: {
    name: '${toLower(fullPrefix)}${suffix}'
    location: location
  }
}

module cosmos '../../Modules/CosmosDB/cosmosDB.bicep' = {
  name: 'cosmos'
  params: {
    name: '${toLower(fullPrefix)}-${suffix}'
    location: location
    databaseName: databaseName
  }
}

module monitoring '../../Modules/Monitoring/applicationInsights.bicep' = {
  name: 'monitoring'
  params: {
    name: '${fullPrefix}-${suffix}-api'
    location: location
  }
}

module api '../../Modules/Functions/functionApp.bicep' = {
  name: 'api'
  params: {
    name: '${fullPrefix}-${suffix}-api'
    location: location
    storageConnectionString: storage.outputs.connectionString
    databaseKey: cosmos.outputs.key
    databaseEndpoint: cosmos.outputs.endpoint
    databaseName: databaseName
    insightsConnectionString: monitoring.outputs.connectionString
  }
}

output functionAppName string = api.outputs.name
output functionAppUrl string = api.outputs.url
output buildsUrl string = storage.outputs.buildsUrl
output storageAccountName string = storage.outputs.name
