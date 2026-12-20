# Exercise the plugin, settings, monitor and map adapter with local Unity and GPU stubs.
$ErrorActionPreference = 'Stop'
dotnet run --project (Join-Path $PSScriptRoot 'Profiles/Profiles.csproj') -c Release
if ($LASTEXITCODE) { throw 'Profile checks failed.' }
