# Development infrastructure

Deploy the development environment to an existing Azure resource group:

```sh
az deployment group create --resource-group <resource-group> --template-file Infra/Environments/Dev/main.bicep
```

The optional `prefix` parameter must contain only lowercase letters and numbers and be 2–12 characters long. Resource names are deterministic per resource group. The deployment creates a Windows Consumption Function App, storage, Application Insights, and a serverless Cosmos DB account with the application's containers. It configures the API with cloud integrations disabled, as in the application's default configuration. These resources incur Azure charges.

Infrastructure deployment does not publish the application. Sign in with `az login`, select the intended subscription with `az account set`, and publish the API using PowerShell, the .NET SDK, and the Azure CLI:

```sh
./Scripts/Publish-Api.ps1 -ResourceGroupName <resource-group> -FunctionAppName <function-app-name>
```

The script builds a Release publish package and deploys it to the existing Function App using ZIP deployment.
