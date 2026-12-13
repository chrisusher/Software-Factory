# Development infrastructure

Deploy the development environment to an existing Azure resource group:

```sh
az deployment group create --resource-group <resource-group> --template-file Infra/Environments/Dev/main.bicep
```

The optional `prefix` parameter must contain only lowercase letters and numbers and be 2–12 characters long. Resource names are deterministic per resource group. The deployment creates a Windows Consumption Function App, storage, Application Insights, and a serverless Cosmos DB account with the application's containers. It configures the API with cloud integrations disabled, as in the application's default configuration. These resources incur Azure charges.

Infrastructure deployment does not publish the application. Publish the API separately, for example with Azure Functions Core Tools:

```sh
cd API
func azure functionapp publish <function-app-name> --dotnet-isolated
```
