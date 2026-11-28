$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$work = Join-Path $PSScriptRoot ('session-persistence-' + [Guid]::NewGuid().ToString('N'))
$sources = @(Get-ChildItem -LiteralPath (Join-Path $root 'src') -File -Filter '*.cs' |
    Where-Object { $_.Name -notlike 'Teacher*.cs' -and $_.Name -notin 'Entry.cs','StudentUI.cs','StudentPreviewActions.cs' })
$csc = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
New-Item -ItemType Directory -Path $work | Out-Null
try {
    $exe = Join-Path $work 'session-persistence.exe'
    $cli = Join-Path $work 'package/student-cli.exe'
    New-Item -ItemType Directory -Path (Split-Path -Parent $cli) | Out-Null
    & $csc /nologo /langversion:5 /target:exe /platform:x64 /utf8output /codepage:65001 /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll '/define:RELEASE;STUDENT;CONSOLE' "/out:$cli" $sources.FullName (Join-Path $root 'src/Entry.cs') (Join-Path $root 'src/StudentPreviewActions.cs')
    if ($LASTEXITCODE -ne 0) { throw 'Student CLI for session persistence checks did not compile.' }
    & $csc /nologo /langversion:5 /target:exe /platform:x64 /utf8output /codepage:65001 /r:System.Web.Extensions.dll "/out:$exe" (Join-Path $PSScriptRoot 'session-persistence.cs') $sources.FullName
    if ($LASTEXITCODE -ne 0) { throw 'Session persistence checks did not compile.' }
    & $exe $work $cli
    if ($LASTEXITCODE -ne 0) { throw 'Session persistence checks failed.' }
} finally {
    $workPath = (Resolve-Path -LiteralPath $work).ProviderPath
    $expectedParent = (Resolve-Path -LiteralPath $PSScriptRoot).ProviderPath
    if ([IO.Path]::GetDirectoryName($workPath) -eq $expectedParent -and [IO.Path]::GetFileName($workPath) -like 'session-persistence-*') {
        Remove-Item -LiteralPath $workPath -Recurse -Force
    }
}
