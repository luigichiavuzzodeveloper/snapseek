<#
.SYNOPSIS
    Builds a Snapseek release: tests, self-contained win-x64 publish, portable zip, installer, checksums.

.DESCRIPTION
    Output goes to artifacts\release\:
      Snapseek-<version>-win-x64-portable.zip   Snapseek.exe + WPF native libraries + licenses
      Snapseek-<version>-win-x64-setup.exe      per-user installer (only if Inno Setup 6 is installed)
      SHA256SUMS.txt
    Nothing is uploaded anywhere.

.EXAMPLE
    .\build\release.ps1
    .\build\release.ps1 -SkipTests -NoInstaller
#>
[CmdletBinding()]
param(
    [switch]$SkipTests,
    [switch]$NoInstaller
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
. (Join-Path $PSScriptRoot 'dev-env.ps1')

function Invoke-Step([string]$Title, [scriptblock]$Action) {
    Write-Host "==> $Title" -ForegroundColor Cyan
    & $Action
    if ($LASTEXITCODE -and $LASTEXITCODE -ne 0) {
        throw "$Title failed (exit code $LASTEXITCODE)."
    }
}

$props = [xml](Get-Content (Join-Path $root 'Directory.Build.props'))
$version = ($props.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
if (-not $version) { throw 'Version not found in Directory.Build.props.' }

$publishDir = Join-Path $root 'artifacts\publish\win-x64'
$releaseDir = Join-Path $root 'artifacts\release'
$stageDir = Join-Path $root "artifacts\stage\Snapseek-$version"
Write-Host "Snapseek $version" -ForegroundColor Green

Push-Location $root
try {
    Invoke-Step 'Build (Release)' { dotnet build Snapseek.sln -c Release -nologo }

    if (-not $SkipTests) {
        Invoke-Step 'Test' { dotnet test Snapseek.sln -c Release --no-build -nologo }
    }

    foreach ($dir in $publishDir, $releaseDir, $stageDir) {
        if (Test-Path $dir) { Remove-Item $dir -Recurse -Force }
    }

    # DebugType=none is passed globally so referenced projects (Snapseek.Core) publish no .pdb either.
    Invoke-Step 'Publish self-contained win-x64' {
        dotnet publish src\Snapseek.App\Snapseek.App.csproj -c Release -p:PublishProfile=win-x64 -p:DebugType=none -nologo
    }

    $exe = Join-Path $publishDir 'Snapseek.exe'
    if (-not (Test-Path $exe)) { throw "Publish did not produce $exe." }

    Invoke-Step 'Stage portable package' {
        New-Item -ItemType Directory -Force $stageDir | Out-Null
        Copy-Item (Join-Path $publishDir '*') $stageDir -Recurse
        Copy-Item (Join-Path $root 'LICENSE') (Join-Path $stageDir 'LICENSE.txt')
        Copy-Item (Join-Path $root 'README.md') $stageDir
        Copy-Item (Join-Path $root 'CHANGELOG.md') $stageDir
    }

    New-Item -ItemType Directory -Force $releaseDir | Out-Null
    $zip = Join-Path $releaseDir "Snapseek-$version-win-x64-portable.zip"
    # Entries are added one by one with '/' separators: Windows PowerShell 5.1 (Compress-Archive and
    # ZipFile.CreateFromDirectory on .NET Framework) writes '\', which other unzip tools mishandle.
    Invoke-Step 'Zip portable package' {
        Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
        $base = Split-Path $stageDir -Parent
        $archive = [IO.Compression.ZipFile]::Open($zip, [IO.Compression.ZipArchiveMode]::Create)
        try {
            Get-ChildItem $stageDir -Recurse -File | ForEach-Object {
                $entry = $_.FullName.Substring($base.Length + 1).Replace('\', '/')
                [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $_.FullName, $entry, [IO.Compression.CompressionLevel]::Optimal)
            }
        }
        finally {
            $archive.Dispose()
        }
    }

    if (-not $NoInstaller) {
        $iscc = @(
            (Get-Command 'ISCC.exe' -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source),
            (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),
            (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe'),
            (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe')
        ) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1

        if ($iscc) {
            Invoke-Step 'Build installer (Inno Setup)' {
                & $iscc "/DAppVersion=$version" "/DSourceDir=$stageDir" "/O$releaseDir" (Join-Path $root 'installer\Snapseek.iss')
            }
        }
        else {
            Write-Warning 'Inno Setup 6 (ISCC.exe) not found: installer skipped. Install it from https://jrsoftware.org/isinfo.php and run again, or use -NoInstaller.'
        }
    }

    Invoke-Step 'Checksums' {
        Get-ChildItem $releaseDir -File | Where-Object Name -ne 'SHA256SUMS.txt' | ForEach-Object {
            '{0}  {1}' -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant(), $_.Name
        } | Set-Content (Join-Path $releaseDir 'SHA256SUMS.txt') -Encoding ascii
    }

    Write-Host ''
    Write-Host 'Release files:' -ForegroundColor Green
    Get-ChildItem $releaseDir -File | ForEach-Object { '  {0,-45} {1,8:N1} MB' -f $_.Name, ($_.Length / 1MB) }
}
finally {
    Pop-Location
}
