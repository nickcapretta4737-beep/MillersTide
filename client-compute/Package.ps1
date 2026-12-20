[CmdletBinding()]
param(
    [string]$GamePath = (Join-Path ${env:ProgramFiles(x86)} 'Steam\steamapps\common\Stationeers'),
    [switch]$HardwareCheck
)

$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'Build.ps1') -GamePath $GamePath -HardwareCheck:$HardwareCheck
$mod = Join-Path $PSScriptRoot 'Mod'
$about = Join-Path $mod 'About\About.xml'
[xml]$metadata = Get-Content -LiteralPath $about -Raw -Encoding UTF8
$info = $metadata.ModMetadata
$version = $info.Version
$description = $metadata.SelectSingleNode('/ModMetadata/Description').InnerText
$notes = $metadata.SelectSingleNode('/ModMetadata/ChangeLog').InnerText
$changelog = Get-Content -Raw -Encoding utf8 -LiteralPath (Join-Path $PSScriptRoot 'CHANGELOG.md')
$opening = "I don't ask for donations, and I don't want them. If you enjoy Compute Shaders, please give it a thumbs-up on Steam. It means a lot to me and helps other players find the mod."
if (!$description.StartsWith($opening + "`n`n", [StringComparison]::Ordinal) -or
    $info.Tags.Tag -cne 'LaunchPad' -or $metadata.SelectNodes('//DependsOn').Count -gt 0) {
    throw 'Check the opening paragraph, Workshop tag and optional client status.'
}
foreach ($value in $description, $notes, $changelog) {
    $size = [Text.Encoding]::UTF8.GetByteCount($value)
    Write-Host "$($value.Length) characters, $size UTF-8 bytes"
    if (!$value.Trim() -or $size -ge 8000 -or $value.Length -ge 8000) { throw 'Check Workshop text lengths.' }
}
if (!$notes.Contains($version) -or !$changelog.Contains("## $version ") -or
    $notes -notmatch '(?s)\[list\].*\[\*\].*\[/list\]') { throw 'Check the release notes.' }
Add-Type -AssemblyName System.Drawing
foreach ($name in 'Preview.png', 'thumb.png') {
    $file = Get-Item -LiteralPath (Join-Path $mod "About/$name")
    $image = [Drawing.Image]::FromFile($file.FullName)
    try {
        if ($image.RawFormat.Guid -ne [Drawing.Imaging.ImageFormat]::Png.Guid -or
            $image.Width -ne $image.Height -or $image.Width -lt 512 -or
            ($name -eq 'thumb.png' -and $file.Length -ge 1000000)) { throw "Check Workshop image $name." }
        Write-Host "$name $($image.Width)x$($image.Height), $($file.Length) bytes"
    } finally { $image.Dispose() }
}

# Keep the existing local test archive intact for version and rollback checks.
$zipName = "ComputeShaders-$version-Workshop.zip"
$zip = Join-Path $PSScriptRoot "obj\$zipName"
$files = [ordered]@{
    'ComputeShaders/About/About.xml' = $about
    'ComputeShaders/About/Preview.png' = Join-Path $mod 'About/Preview.png'
    'ComputeShaders/About/thumb.png' = Join-Path $mod 'About/thumb.png'
    'ComputeShaders/ComputeShaders.dll' = Join-Path $mod 'ComputeShaders.dll'
    'ComputeShaders/README.txt' = Join-Path $PSScriptRoot 'README.txt'
}
$stream = [IO.File]::Create($zip)
try {
    $archive = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($name in $files.Keys) {
            $entry = $archive.CreateEntry($name)
            $entry.LastWriteTime = [DateTimeOffset]::new(2026, 12, 18, 0, 0, 0, [TimeSpan]::Zero)
            $destination = $entry.Open()
            try { $destination.Write([IO.File]::ReadAllBytes($files[$name])) }
            finally { $destination.Dispose() }
        }
    } finally { $archive.Dispose() }
} finally { $stream.Dispose() }

$archive = [IO.Compression.ZipFile]::OpenRead($zip)
try {
    if ($archive.Entries.Count -ne $files.Count) { throw 'Unexpected client ZIP contents.' }
    foreach ($name in $files.Keys) {
        $inputStream = $archive.GetEntry($name).Open()
        try {
            $actual = (Get-FileHash -InputStream $inputStream -Algorithm SHA256).Hash
            $expected = (Get-FileHash -LiteralPath $files[$name] -Algorithm SHA256).Hash
            if ($actual -cne $expected) { throw "Bad ZIP entry $name" }
        } finally { $inputStream.Dispose() }
    }
} finally { $archive.Dispose() }
$dist = Join-Path (Split-Path $PSScriptRoot -Parent) 'dist'
New-Item -ItemType Directory -Path $dist -Force | Out-Null
$output = Join-Path $dist $zipName
Copy-Item -LiteralPath $zip -Destination $output -Force
$handoff = Join-Path $dist "ComputeShaders-$version-Workshop"
$payload = Join-Path $handoff 'ComputeShaders'
if (Test-Path -LiteralPath $payload) {
    foreach ($item in Get-ChildItem -LiteralPath $payload -Recurse -Force) {
        $key = [IO.Path]::GetRelativePath($handoff, $item.FullName).Replace('\','/')
        if ($item.LinkType -or $item.LinkTarget -or (!$item.PSIsContainer -and !$files.Contains($key))) {
            throw "Unexpected payload entry $key."
        }
    }
    $prior = Join-Path $payload 'About/About.xml'
    if (Test-Path -LiteralPath $prior) {
        [xml]$old = Get-Content -LiteralPath $prior -Raw -Encoding utf8
        if ($old.ModMetadata.WorkshopHandle -cne $info.WorkshopHandle) { throw 'Workshop handle changed. Preserve the published ID.' }
    }
}
[IO.Compression.ZipFile]::ExtractToDirectory($output, $handoff, $true)
foreach ($key in $files.Keys) {
    if ((Get-FileHash -LiteralPath (Join-Path $handoff $key)).Hash -ne (Get-FileHash -LiteralPath $files[$key]).Hash) {
        throw "Workshop file verification failed for $key."
    }
}
Set-Content -LiteralPath (Join-Path $handoff 'WORKSHOP-DESCRIPTION.txt') -Value $description -Encoding utf8NoBOM -NoNewline
Set-Content -LiteralPath (Join-Path $handoff 'WORKSHOP-CHANGE-NOTES.txt') -Value $notes -Encoding utf8NoBOM -NoNewline
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Workshop/PUBLISHING.md') -Destination $handoff -Force
[pscustomobject]@{
    Package = $output
    SHA256 = (Get-FileHash -LiteralPath $output).Hash
    WorkshopFolder = $payload
    Version = $version
    Files = $files.Count
}
