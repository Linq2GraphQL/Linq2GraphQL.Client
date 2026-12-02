#!/usr/bin/env pwsh
<#
.SYNOPSIS
    Builds the checked-in standalone test client on its own, outside this repository's build setup.

.DESCRIPTION
    test/Linq2GraphQL.TestClientStandalone compiles inside this repository, where Directory.Build.props,
    Directory.Packages.props and Nerdbank.GitVersioning (a GlobalPackageReference, which provides
    ThisAssembly) apply to every project. A project that uses a standalone client has none of that, so a
    runtime copy that leans on any of it compiles here and fails there.

    This script copies the generated client into a new folder in the temp directory, writes a project
    that references only the packages listed in its Runtime/RuntimeInfo.cs, stops MSBuild from picking
    up Directory.Build.* or Directory.Packages.props from parent folders, and builds it. Implicit usings
    are off, so a generated file that relies on them fails here. XML documentation is on with warnings as
    errors, as in a project that publishes the client as a package, so a doc comment that does not compile
    in the copy (a missing param tag, a cref that only resolves under the package namespace) fails here.
    Missing documentation (CS1591) stays allowed: most generated members have none.

.EXAMPLE
    ./scripts/check-standalone-build.ps1
#>
[CmdletBinding()]
param(
    [string]$Generated = 'test/Linq2GraphQL.TestClientStandalone/Generated'
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$source = Join-Path $repoRoot $Generated
$runtimeInfo = Join-Path $source 'Runtime/RuntimeInfo.cs'

if (-not (Test-Path $runtimeInfo)) {
    throw "$runtimeInfo not found - is $Generated a standalone client?"
}

# RuntimeInfo.cs lists the packages the copy needs as "<item><description>Name Version</description></item>".
$packages = @(Select-String -Path $runtimeInfo -Pattern '<description>(\S+) (\S+)</description>' |
    ForEach-Object { [pscustomobject]@{ Name = $_.Matches[0].Groups[1].Value; Version = $_.Matches[0].Groups[2].Value } })

if ($packages.Count -eq 0) {
    throw "No packages listed in $runtimeInfo."
}

$work = Join-Path ([System.IO.Path]::GetTempPath()) "linq2graphql-standalone-$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Path $work | Out-Null

try {
    Copy-Item -Path $source -Destination (Join-Path $work 'Generated') -Recurse

    # The package sources only; nothing else from the repository.
    Copy-Item -Path (Join-Path $repoRoot 'nuget.config') -Destination $work

    # MSBuild looks for these in every parent folder; empty ones here end the search.
    foreach ($file in 'Directory.Build.props', 'Directory.Build.targets', 'Directory.Packages.props') {
        Set-Content -Path (Join-Path $work $file) -Value '<Project />'
    }

    $references = ($packages | ForEach-Object {
        "        <PackageReference Include=""$($_.Name)"" Version=""$($_.Version)"" />"
    }) -join [Environment]::NewLine

    Set-Content -Path (Join-Path $work 'StandaloneConsumer.csproj') -Value @"
<Project Sdk="Microsoft.NET.Sdk">
    <PropertyGroup>
        <TargetFramework>net10.0</TargetFramework>
        <ImplicitUsings>disable</ImplicitUsings>
        <Nullable>disable</Nullable>
        <ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally>
        <GenerateDocumentationFile>true</GenerateDocumentationFile>
        <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
        <NoWarn>`$(NoWarn);CS1591</NoWarn>
    </PropertyGroup>
    <ItemGroup>
$references
    </ItemGroup>
</Project>
"@

    Write-Host "==> Building $Generated in $work" -ForegroundColor Cyan
    Write-Host "    Packages: $(($packages | ForEach-Object { "$($_.Name) $($_.Version)" }) -join ', ')"

    dotnet build (Join-Path $work 'StandaloneConsumer.csproj') --nologo
    if ($LASTEXITCODE -ne 0) {
        Write-Host ''
        Write-Host 'The standalone client does not build outside this repository.' -ForegroundColor Red
        exit 1
    }

    Write-Host '==> The standalone client builds on its own.' -ForegroundColor Green
}
finally {
    Remove-Item -Path $work -Recurse -Force -ErrorAction SilentlyContinue
}
