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

## Automated DEV deployment

The `Deploy DEV` GitHub Actions workflow runs after every push to `main`. Configure a GitHub environment named `dev` with these secrets:

- `AZURE_CLIENT_ID`: client ID of the Azure identity used by GitHub Actions.
- `AZURE_TENANT_ID`: Microsoft Entra tenant ID.
- `AZURE_SUBSCRIPTION_ID`: Azure subscription ID.
- `AZURE_RESOURCE_GROUP`: existing resource group to deploy into.

Configure an Azure federated identity credential for the repository's GitHub Actions OIDC subject `repo:chrisusher/Software-Factory:environment:dev`, with the `api://AzureADTokenExchange` audience. Grant the identity permission to deploy the resource group template and publish to its Function App. Also assign the identity the **Storage Blob Data Contributor** role on the DEV storage account so it can upload the CLI archive. The workflow deploys this Bicep entry point first, then publishes `API` using `Scripts/Publish-Api.ps1` and the `functionAppName` deployment output. It publishes the Linux x64 CLI using `Scripts/Publish-Build.ps1` and the `storageAccountName` deployment output; the script uploads the archive to both its dated path and `builds/latest/aifactory-linux-x64.tar.gz`.
