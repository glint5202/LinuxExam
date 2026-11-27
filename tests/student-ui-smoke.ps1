$ErrorActionPreference = 'Stop'
$sources = Join-Path (Split-Path -Parent $PSScriptRoot) 'src'
$compiler = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath $compiler)) {
    $compiler = Join-Path $env:SystemRoot 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
$testRoot = (Resolve-Path -LiteralPath $PSScriptRoot).ProviderPath
$workDir = Join-Path $testRoot ('.student-ui-work-' + [Guid]::NewGuid().ToString('N').Substring(0, 12))
New-Item -ItemType Directory -Path $workDir | Out-Null
try {
    $app = Join-Path $workDir 'student.exe'
    $files = Get-ChildItem -LiteralPath $sources -File | Where-Object {
        $_.Name -in 'Models.cs', 'Programs.cs', 'Runtime.cs', 'StudentEnvironment.cs', 'StudentUI.cs' -or $_.Name -like 'Secure*.cs' -or $_.Name -like 'Shell*.cs'
    } | Select-Object -ExpandProperty FullName
    $manifest = Join-Path $sources 'windows.manifest'
    & $compiler /nologo /langversion:5 /platform:x64 /codepage:65001 /target:exe "/out:$app" "/win32manifest:$manifest" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll /r:System.Net.Http.dll /r:System.Security.dll $files (Join-Path $PSScriptRoot 'student-ui-smoke.cs')
    if ($LASTEXITCODE -ne 0) { throw "Student UI smoke compilation failed ($LASTEXITCODE)." }
    Copy-Item -LiteralPath (Join-Path $sources 'desktop.config') -Destination ($app + '.config')
    & $app $workDir
    if ($LASTEXITCODE -ne 0) { throw "Student UI smoke failed ($LASTEXITCODE)." }
}
finally {
    $resolved = (Resolve-Path -LiteralPath $workDir).ProviderPath
    if ([System.IO.Path]::GetDirectoryName($resolved).TrimEnd('\') -eq $testRoot.TrimEnd('\') -and
        [System.IO.Path]::GetFileName($resolved).StartsWith('.student-ui-work-')) {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
