<#
.SYNOPSIS
Publishes the Linux x64 CLI to the builds container.
.EXAMPLE
./Scripts/Publish-Build.ps1 -StorageAccountName mystorageaccount
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateNotNullOrEmpty()]
    [string] $StorageAccountName
)

$ErrorActionPreference = 'Stop'
$repositoryRoot = Split-Path -Parent $PSScriptRoot
$temporaryDirectory = Join-Path ([System.IO.Path]::GetTempPath()) ("ai-factory-build-" + [guid]::NewGuid())
$publishDirectory = Join-Path $temporaryDirectory 'publish'
$archivePath = Join-Path $temporaryDirectory 'aifactory-linux-x64.tar.gz'
$datedBlob = (Get-Date).ToUniversalTime().ToString("yyyy-MM-dd/HHmmss-fffffff") + '/aifactory-linux-x64.tar.gz'

try {
    New-Item -ItemType Directory -Path $publishDirectory -Force | Out-Null
    & dotnet publish (Join-Path $repositoryRoot 'CLI/CLI.csproj') --configuration Release --runtime linux-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true --output $publishDirectory
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE." }

    & tar -czf $archivePath -C $publishDirectory .
    if ($LASTEXITCODE -ne 0) { throw "Archive creation failed with exit code $LASTEXITCODE." }

    & az storage blob upload --account-name $StorageAccountName --container-name builds --name $datedBlob --file $archivePath --auth-mode login --overwrite false
    if ($LASTEXITCODE -ne 0) { throw "Dated build upload failed with exit code $LASTEXITCODE." }

    & az storage blob upload --account-name $StorageAccountName --container-name builds --name 'latest/aifactory-linux-x64.tar.gz' --file $archivePath --auth-mode login --overwrite true
    if ($LASTEXITCODE -ne 0) { throw "Latest build upload failed with exit code $LASTEXITCODE. The dated build is available at $datedBlob." }

    Write-Host "Published builds/$datedBlob and updated the latest build."
}
finally {
    if (Test-Path -LiteralPath $temporaryDirectory) {
        Remove-Item -LiteralPath $temporaryDirectory -Recurse -Force
    }
}
