# Dot-source this script (". .\build\dev-env.ps1") to use the repo-local .NET SDK
# and keep NuGet / CLI caches inside the repository folder.
$root = Split-Path $PSScriptRoot -Parent
if (Test-Path "$root\.dotnet\dotnet.exe") {
    $env:DOTNET_ROOT = "$root\.dotnet"
    $env:PATH = "$root\.dotnet;$env:PATH"
    $env:DOTNET_CLI_HOME = "$root\.dotnet\home"
    $env:NUGET_PACKAGES = "$root\.nuget\packages"
    $env:NUGET_HTTP_CACHE_PATH = "$root\.nuget\http-cache"
    $env:NUGET_PLUGINS_CACHE_PATH = "$root\.nuget\plugins-cache"
}
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_CLI_UI_LANGUAGE = 'en'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
