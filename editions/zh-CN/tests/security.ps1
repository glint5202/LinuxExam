[CmdletBinding()]
param([switch]$Network)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$work = Join-Path $PSScriptRoot ('security-' + [Guid]::NewGuid().ToString('N'))
$source = Get-ChildItem -LiteralPath (Join-Path $root 'src') -File -Filter '*.cs' |
    Where-Object { $_.Name -notlike 'Teacher*.cs' -and $_.Name -notin 'StudentUI.cs','StudentPreviewActions.cs','Entry.cs' }
$csc = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
New-Item -ItemType Directory -Path $work | Out-Null
try {
    $exe = Join-Path $work 'security.exe'
    & $csc /nologo /langversion:5 /target:exe /platform:x64 /utf8output /codepage:65001 /r:System.Web.Extensions.dll "/out:$exe" (Join-Path $PSScriptRoot 'security.cs') $source.FullName
    if ($LASTEXITCODE -ne 0) { throw 'Security checks did not compile.' }
    if ($Network) { & $exe $work network } else { & $exe $work }
    if ($LASTEXITCODE -ne 0) { throw 'Security checks failed.' }
} finally {
    $workPath = (Resolve-Path -LiteralPath $work).ProviderPath
    $expectedParent = (Resolve-Path -LiteralPath $PSScriptRoot).ProviderPath
    if ([IO.Path]::GetDirectoryName($workPath) -eq $expectedParent -and [IO.Path]::GetFileName($workPath) -like 'security-*') {
        Remove-Item -LiteralPath $workPath -Recurse -Force
    }
}
