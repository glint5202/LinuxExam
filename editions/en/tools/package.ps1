[CmdletBinding()]
param([string]$OutputDirectory)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
if (!$OutputDirectory) { $OutputDirectory=Join-Path $root 'artifacts/release' }
$out=[IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Path $out -Force | Out-Null
Add-Type -AssemblyName System.IO.Compression.FileSystem
$allow=@(Get-Content -Encoding UTF8 -LiteralPath (Join-Path $PSScriptRoot 'source-files.txt') | Where-Object { $_ -and !$_.StartsWith('#') })
if (@($allow | Sort-Object -Unique).Count -ne $allow.Count) { throw 'Duplicate source allowlist entry' }
function Write-Package($name,$base,$entries) {
    $destination=Join-Path $out $name
    $temporary=$destination+'.'+[guid]::NewGuid().ToString('N')+'.tmp'
    $basePath=[IO.Path]::GetFullPath($base).TrimEnd('\')+'\'
    try {
        $archive=[IO.Compression.ZipFile]::Open($temporary,'Create')
        try {
            foreach ($entry in $entries) {
                if ($entry -notmatch '^[A-Za-z0-9_./-]+$' -or $entry -match '(^/|(^|/)\.\.(/|$))') { throw "Invalid distribution entry: $entry" }
                $item=Get-Item -LiteralPath (Join-Path $basePath $entry)
                if (!$item.FullName.StartsWith($basePath,[StringComparison]::OrdinalIgnoreCase) -or $item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Invalid distribution path' }
                [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$item.FullName,$entry,[IO.Compression.CompressionLevel]::Optimal)
            }
        } finally { $archive.Dispose() }
        if ([IO.File]::Exists($destination)) {
            $previous=$temporary+'.previous'
            [IO.File]::Replace($temporary,$destination,$previous)
            [IO.File]::Delete($previous)
        } else { [IO.File]::Move($temporary,$destination) }
    } finally { if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary } }
    $destination
}
$dist=Join-Path $root 'artifacts/portable'
& (Join-Path $root 'build.ps1') -OutputDirectory $dist
$releaseVersion=[Reflection.AssemblyName]::GetAssemblyName((Join-Path $dist 'teacher.exe')).Version.ToString(3)
$source=Write-Package "LinuxExam-Source-EN-$releaseVersion.zip" $root $allow
$resources=@($allow | Where-Object {$_ -match '^(examples/|docs/|LICENSE$|README\.md$|THIRD-PARTY-NOTICES\.md$)'})
$teacher=Write-Package "LinuxExam-Teacher-Windows-x64-EN-$releaseVersion.zip" $dist (@('teacher.exe','teacher.exe.config','teacher-cli.exe','templates/student.exe','templates/student.exe.config','templates/student-cli.exe','templates/check-environment.cmd')+$resources)
$hashes=@($source,$teacher | ForEach-Object { (Get-FileHash -LiteralPath $_ -Algorithm SHA256).Hash.ToLowerInvariant()+'  '+[IO.Path]::GetFileName($_) })
[IO.File]::WriteAllLines((Join-Path $out 'SHA256SUMS.txt'),[string[]]$hashes)
$source
$teacher
