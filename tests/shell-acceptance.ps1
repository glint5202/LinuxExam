$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath $compiler)) {
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
$src = Join-Path $root 'src'
$testExe = Join-Path ([IO.Path]::GetTempPath()) ('linuxexam-shell-' + [Guid]::NewGuid().ToString('N') + '.exe')
$shellSources = (Get-ChildItem -LiteralPath $src -Filter 'Shell*.cs').FullName
$sources = @($shellSources) + @((Join-Path $src 'Models.cs'), (Join-Path $src 'Programs.cs'), (Join-Path $PSScriptRoot 'shell-acceptance.cs'), (Join-Path $PSScriptRoot 'command-matrix.cs'), (Join-Path $PSScriptRoot 'permissions-acceptance.cs'))
try {
    & $compiler /nologo /target:exe /langversion:5 /codepage:65001 /r:System.Web.Extensions.dll "/out:$testExe" $sources
    if ($LASTEXITCODE -ne 0) { throw 'Shell acceptance compilation failed.' }
    & $testExe (Join-Path $root 'examples\templates\fastqc.json') (Join-Path $PSScriptRoot 'fixtures\templates\predict.json')
    if ($LASTEXITCODE -ne 0) { throw 'Shell acceptance failed.' }
} finally {
    if (Test-Path -LiteralPath $testExe) { Remove-Item -LiteralPath $testExe }
}
