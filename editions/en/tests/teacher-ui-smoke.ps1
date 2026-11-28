$ErrorActionPreference = 'Stop'
$testRoot = (Resolve-Path -LiteralPath $PSScriptRoot).ProviderPath
$project = Split-Path -Parent $testRoot
$compiler = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath $compiler)) { throw 'The Windows .NET Framework x64 C# compiler was not found.' }
$work = Join-Path $testRoot ('.teacher-ui-work-' + [Guid]::NewGuid().ToString('N').Substring(0, 12))
New-Item -ItemType Directory -Path $work | Out-Null
try {
    & (Join-Path $project 'build.ps1') -OutputDirectory $work -Role student | Out-Null
    $app = Join-Path $work 'teacher-ui-smoke.exe'
    $sources = Get-ChildItem -LiteralPath (Join-Path $project 'src') -Filter '*.cs' -File | Select-Object -ExpandProperty FullName
    $refs = 'System.Windows.Forms', 'System.Drawing', 'System.Web.Extensions', 'System.Net.Http',
        'System.IO.Compression', 'System.IO.Compression.FileSystem', 'System.Security' | ForEach-Object { "/r:$_.dll" }
    $checks = @('teacher-ui-smoke.cs','global-ui-smoke.cs','quick-template-smoke.cs') | ForEach-Object { Join-Path $testRoot $_ }
    & $compiler /nologo /langversion:5 /platform:x64 /utf8output /codepage:65001 /target:exe /main:TeacherUiSmoke "/out:$app" @refs @sources @checks
    if ($LASTEXITCODE -ne 0) { throw "Teacher UI smoke compilation failed ($LASTEXITCODE)." }
    & $app $project $work
    if ($LASTEXITCODE -ne 0) { throw "Teacher UI smoke failed ($LASTEXITCODE)." }
}
finally {
    if (Test-Path -LiteralPath $work) {
        $resolved = (Resolve-Path -LiteralPath $work).ProviderPath
        if ([IO.Path]::GetDirectoryName($resolved) -eq $testRoot -and
            [IO.Path]::GetFileName($resolved) -match '^\.teacher-ui-work-[0-9a-f]{12}$' -and
            !((Get-Item -LiteralPath $resolved).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            Remove-Item -LiteralPath $resolved -Recurse -Force
        }
    }
}
