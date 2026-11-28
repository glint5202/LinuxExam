$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath $compiler)) {
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
$src = Join-Path $root 'src'
$testExe = Join-Path ([IO.Path]::GetTempPath()) ('linuxexam-vim-' + [Guid]::NewGuid().ToString('N') + '.exe')
$shellSources = (Get-ChildItem -LiteralPath $src -Filter 'Shell*.cs').FullName
$sources = @($shellSources) + @((Join-Path $src 'Models.cs'), (Join-Path $src 'Programs.cs'), (Join-Path $PSScriptRoot 'vim-acceptance.cs'))
try {
    & $compiler /nologo /target:exe /langversion:5 /codepage:65001 /r:System.Web.Extensions.dll "/out:$testExe" $sources
    if ($LASTEXITCODE -ne 0) { throw 'Vim acceptance compilation failed.' }
    & $testExe
    if ($LASTEXITCODE -ne 0) { throw 'Vim acceptance failed.' }
} finally {
    if (Test-Path -LiteralPath $testExe) { Remove-Item -LiteralPath $testExe }
}

