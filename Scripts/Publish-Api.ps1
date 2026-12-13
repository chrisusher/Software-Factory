<#
.SYNOPSIS
Builds and deploys the API to an existing Azure Function App.
.EXAMPLE
./Scripts/Publish-Api.ps1 -ResourceGroupName my-resource-group -FunctionAppName my-function-app
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateNotNullOrEmpty()]
    [string] $ResourceGroupName,

    [Parameter(Mandatory)]
    [ValidateNotNullOrEmpty()]
    [string] $FunctionAppName
)

$ErrorActionPreference = 'Stop'
$repositoryRoot = Split-Path -Parent $PSScriptRoot
$projectPath = Join-Path $repositoryRoot 'API/API.csproj'
$temporaryDirectory = Join-Path ([System.IO.Path]::GetTempPath()) ("ai-factory-api-" + [guid]::NewGuid())
$publishDirectory = Join-Path $temporaryDirectory 'publish'
$archivePath = Join-Path $temporaryDirectory 'api.zip'

try {
    New-Item -ItemType Directory -Path $publishDirectory -Force | Out-Null

    & dotnet publish $projectPath --configuration Release --output $publishDirectory

    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed with exit code $LASTEXITCODE."
    }

    # Compress-Archive skips hidden files on Unix, including .azurefunctions.
    [System.IO.Compression.ZipFile]::CreateFromDirectory($publishDirectory, $archivePath)

    & az functionapp deployment source config-zip `
        --resource-group $ResourceGroupName `
        --name $FunctionAppName `
        --src $archivePath
        
    if ($LASTEXITCODE -ne 0) {
        throw "Azure Function App deployment failed with exit code $LASTEXITCODE."
    }
}
finally {
    if (Test-Path -LiteralPath $temporaryDirectory) {
        Remove-Item -LiteralPath $temporaryDirectory -Recurse -Force
    }
}
