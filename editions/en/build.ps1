[CmdletBinding()]
param([string]$OutputDirectory, [switch]$CliOnly, [ValidateSet('all','teacher','student')][string]$Role = 'all')
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
if (!$OutputDirectory) { $OutputDirectory = Join-Path $root 'artifacts/portable' }
$out = [IO.Path]::GetFullPath($OutputDirectory)
$csc = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
if (!(Test-Path -LiteralPath $csc)) { throw 'Windows .NET Framework 4.x x64 C# compiler not found.' }
$refs = @('/r:System.dll','/r:System.Core.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:System.Web.Extensions.dll','/r:System.IO.Compression.dll','/r:System.IO.Compression.FileSystem.dll','/r:System.Xml.dll','/r:System.Security.dll')
$src = @(Get-ChildItem -LiteralPath (Join-Path $root 'src') -File -Filter '*.cs')
New-Item -ItemType Directory -Path $out,(Join-Path $out 'templates') -Force | Out-Null
foreach ($kind in 'teacher','student') {
    if ($Role -ne 'all' -and $Role -ne $kind) { continue }
    $files = @($src | Where-Object {
        if ($kind -eq 'student') { $_.Name -notlike 'Teacher*.cs' } else { $_.Name -ne 'StudentUI.cs' }
    } | ForEach-Object FullName)
    foreach ($console in $false,$true) {
        if ($CliOnly -and !$console) { continue }
        $name = $kind
        $target = 'winexe'
        $defs = @('RELEASE')
        if ($kind -eq 'student') { $defs += 'STUDENT' }
        if ($console) { $name += '-cli'; $target = 'exe'; $defs += 'CONSOLE' }
        $dest = if ($kind -eq 'student') { Join-Path $out 'templates' } else { $out }
        $exe = Join-Path $dest ($name+'.exe')
        $compile = @($files | Where-Object {
            if ($console) { !$_.EndsWith('UI.cs') }
            elseif ($kind -eq 'student') { !$_.EndsWith('StudentPreviewActions.cs') }
            else { $true }
        })
        $manifest = Join-Path $root 'src/windows.manifest'
        $resources = @()
        if ($kind -eq 'teacher') {
            $catalog = Join-Path $root 'examples/teacher-commands.json'
            $resources = @("/resource:$catalog,LinuxExam.TeacherCommands")
        }
        & $csc /nologo /langversion:5 /platform:x64 /optimize+ /debug- /utf8output /codepage:65001 "/target:$target" "/define:$($defs -join ';')" "/out:$exe" "/win32manifest:$manifest" /main:LinuxExam.Entry @refs @resources @compile
        if ($LASTEXITCODE -ne 0) { throw "Compilation failed: $name" }
        if (!$console) { Copy-Item -LiteralPath (Join-Path $root 'src/desktop.config') -Destination ($exe+'.config') -Force }
    }
}
Copy-Item -LiteralPath (Join-Path $root 'tools/check-environment.cmd') -Destination (Join-Path $out 'templates/check-environment.cmd') -Force
foreach ($name in 'LICENSE','THIRD-PARTY-NOTICES.md','README.md') { if (Test-Path -LiteralPath (Join-Path $root $name)) { Copy-Item -LiteralPath (Join-Path $root $name) -Destination $out -Force } }
foreach ($name in 'docs','examples') { Copy-Item -LiteralPath (Join-Path $root $name) -Destination $out -Recurse -Force }
# An incremental build can still contain obsolete bundled templates.
# Remove only unmodified copies, preserving any teacher-authored replacements.
foreach ($name in 'fastp.json','predict.json','tile-report.json') {
    $old = Join-Path $out "examples/templates/$name"
    $fixture = Join-Path $root "tests/fixtures/templates/$name"
    if ((Test-Path -LiteralPath $old -PathType Leaf) -and (Get-FileHash -LiteralPath $old).Hash -eq (Get-FileHash -LiteralPath $fixture).Hash) {
        Remove-Item -LiteralPath $old
    }
}
Write-Output $out



