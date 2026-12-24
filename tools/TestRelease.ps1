#requires -Version 7.0
[CmdletBinding()]
param([ValidateRange(1,8)][int]$Workers = 3, [switch]$SkipStress)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$logs = Join-Path $root 'obj/ReleaseChecks'
[void][IO.Directory]::CreateDirectory($logs)
Push-Location -LiteralPath $root
try {
    & ./tools/VerifyWorld.ps1
    & node ./verification/IslandStarts/check.mjs > (Join-Path $logs 'IslandStarts.log')
    if ($LASTEXITCODE) { throw 'Island landing density checks failed' }
    & node ./verification/TidalHangarDoors.mjs > (Join-Path $logs 'TidalHangarDoors.log')
    if ($LASTEXITCODE) { throw 'Tidal hangar IC10 checks failed' }
    $projects = @(Get-ChildItem -Path 'tests/*.csproj','verification/*/*.csproj' -File |
        Where-Object { $_.BaseName -notlike '*Stress' } | Sort-Object Name)
    if (!$projects.Count) { throw 'No check projects found' }
    $results = $projects | ForEach-Object -Parallel {
        Set-Location -LiteralPath $using:root
        $log = Join-Path $using:logs ($_.BaseName + '.log')
        & dotnet build $_.FullName -c Release --no-incremental -p:NuGetAudit=false -v:q *> $log
        if (!$LASTEXITCODE) { & dotnet run --project $_.FullName -c Release --no-build *>> $log }
        [pscustomobject]@{ Check = $_.BaseName; ExitCode = $LASTEXITCODE; Log = $log }
    } -ThrottleLimit $Workers
    $failed = @($results | Where-Object ExitCode -ne 0)
    if ($failed.Count -or $results.Count -ne $projects.Count) {
        $failed | Format-Table -AutoSize
        throw "Only $($results.Count - $failed.Count) of $($projects.Count) suites passed. See $logs"
    }
    Write-Output "Passed $($results.Count) .NET suites, island landing and tidal hangar IC10 checks. Logs at $logs"
    if (!$SkipStress) {
        # Keep the benchmarks sequential to avoid measuring compiler contention.
        foreach ($project in Get-ChildItem -Path 'verification/*Stress/*.csproj','verification/*Stress/*/*.csproj' -File | Sort-Object Name) {
            & dotnet build $project.FullName -c Release --no-incremental -p:NuGetAudit=false -v:q |
                Set-Content -LiteralPath (Join-Path $logs ($project.BaseName + '.build.log'))
            if ($LASTEXITCODE) { throw "Build failed for $($project.BaseName)" }
            & dotnet run --project $project.FullName -c Release --no-build |
                Tee-Object -FilePath (Join-Path $logs ($project.BaseName + '.log'))
            if ($LASTEXITCODE) { throw "Failed $($project.BaseName)" }
        }
    }
}
finally { Pop-Location }
