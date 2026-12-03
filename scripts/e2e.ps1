<#
.SYNOPSIS
    Runs the web app against a throwaway E2E database for browser checks (D54). Never touches the dev database.

.DESCRIPTION
    - Database: the dev connection string's server and credentials (from user-secrets, unchanged) with
      the database name replaced by -Database (must end with "_E2E"). The app drops and recreates it at
      startup and drops it when it stops (Ctrl+C).
    - Files and Data Protection keys: a separate data folder (-DataRoot), deleted when the run ends.
    - Development environment: seeds the first Admin and the dev role users from user-secrets.
    - -Demo: also seeds the demo data and one demo account per role (D53), all with -DemoPassword.
    Stop the dev app first: both use the same ports.

.EXAMPLE
    ./scripts/e2e.ps1
    ./scripts/e2e.ps1 -Database CarRental_Checkout_E2E
    ./scripts/e2e.ps1 -Demo -DemoPassword "Demo-Passw0rd"
#>
[CmdletBinding()]
param(
    [string] $Database = "CarRental_E2E",
    [string] $DataRoot = "App_Data_E2E",
    [switch] $Demo,
    [string] $DemoPassword
)

$ErrorActionPreference = "Stop"

if (-not $Database.EndsWith("_E2E")) {
    throw "Database name must end with '_E2E' (got '$Database')."
}

if ($Demo -and [string]::IsNullOrWhiteSpace($DemoPassword)) {
    throw "-Demo needs -DemoPassword (8+ characters with upper case, lower case and a digit)."
}

$repo = Split-Path -Parent $PSScriptRoot
$webProject = Join-Path $repo "src/CarRental.Web"
$dataPath = Join-Path $webProject $DataRoot

# Links in emails (also those the demo seed writes at startup, without a request) use the https address of the
# launch profile below (D18).
$launch = Get-Content (Join-Path $webProject "Properties/launchSettings.json") -Raw | ConvertFrom-Json
$httpsUrl = ($launch.profiles.https.applicationUrl -split ';' | Where-Object { $_ -like 'https://*' } | Select-Object -First 1)
if (-not $httpsUrl) {
    throw "No https address in the 'https' launch profile (Properties/launchSettings.json)."
}

$env:ASPNETCORE_ENVIRONMENT = "Development"
$env:App__PublicBaseUrl = $httpsUrl.TrimEnd('/') + '/'
$env:E2E__Database = $Database
$env:Storage__DataRoot = $DataRoot
if ($Demo) {
    $env:Demo__Seed = "true"
    $env:Demo__Password = $DemoPassword
}
# D34: online payments through the fake gateway (allowed: Development).
$env:Payments__Gateway = "Fake"

Write-Host "E2E run on $($env:App__PublicBaseUrl): database '$Database', data folder '$dataPath'. Press Ctrl+C to stop; the database is dropped on shutdown."
try {
    dotnet run --project $webProject --launch-profile https
}
finally {
    Remove-Item Env:E2E__Database, Env:App__PublicBaseUrl, Env:Storage__DataRoot, Env:Demo__Seed, Env:Demo__Password, Env:Payments__Gateway -ErrorAction SilentlyContinue
    if (Test-Path $dataPath) {
        # Test uploads and keys only: the folder exists only for this run.
        Remove-Item -Recurse -Force $dataPath
        Write-Host "Removed $dataPath"
    }
}
