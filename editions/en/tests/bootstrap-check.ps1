[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$repository = Split-Path -Parent $PSScriptRoot
$fixturePrefix = Join-Path $PSScriptRoot '环境 检查 (Test) & ! %LE_SPECIAL% ^ '
$fixture = $fixturePrefix + [Guid]::NewGuid().ToString('N')
$script = Join-Path $fixture 'check-environment.cmd'
$data = Join-Path $fixture 'data'
$submitted = Join-Path $data 'submitted'
$package = Join-Path $fixture 'exam.package'

function Invoke-BootstrapCheck([string]$CommandShell, [switch]$Interactive) {
    $command = 'chcp 437 >nul & "%LE_TEST_SCRIPT%"'
    if (!$Interactive) {
        $command += ' /batch'
    }
    $startInfo = [Diagnostics.ProcessStartInfo]::new($CommandShell, ('/d /a /s /c "{0}"' -f $command))
    $startInfo.EnvironmentVariables['LE_TEST_SCRIPT'] = $script
    $startInfo.EnvironmentVariables['LE_SPECIAL'] = 'expanded-incorrectly'
    $startInfo.WorkingDirectory = $PSScriptRoot
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    $startInfo.RedirectStandardInput = $true
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    $startInfo.StandardOutputEncoding = [Text.UTF8Encoding]::new($false, $true)
    $process = [Diagnostics.Process]::Start($startInfo)
    try {
        if ($Interactive) { $process.StandardInput.WriteLine() }
        $process.StandardInput.Close()
        $output = $process.StandardOutput.ReadToEndAsync()
        $errors = $process.StandardError.ReadToEndAsync()
        if (!$process.WaitForExit(15000)) {
            $process.Kill()
            throw 'Environment check did not exit.'
        }
        if ($errors.Result) { throw "Environment check wrote errors: $($errors.Result)" }
        [pscustomobject]@{ ExitCode = $process.ExitCode; Report = $output.Result }
    } finally {
        $process.Dispose()
    }
}

function Assert-ReportContains($Result, [string]$Expected) {
    if (!$Result.Report.Contains($Expected)) {
        throw "Environment check omitted '$Expected' in its report.`n$($Result.Report)"
    }
}

[IO.Directory]::CreateDirectory($fixture) | Out-Null
try {
    Copy-Item -LiteralPath (Join-Path $repository 'tools/check-environment.cmd') -Destination $script
    foreach ($name in 'student.exe', 'student.exe.config', 'exam.package') {
        [IO.File]::WriteAllText((Join-Path $fixture $name), 'fixture')
    }

    $result = Invoke-BootstrapCheck $env:ComSpec
    Assert-ReportContains $result 'LinuxExam pre-exam environment check'
    Assert-ReportContains $result '[PASS] Found student.exe.'
    Assert-ReportContains $result '[PASS] Found student.exe.config.'
    Assert-ReportContains $result '[PASS] Found exam.package.'
    Assert-ReportContains $result '[PASS] Extracted directory is writable.'
    Assert-ReportContains $result '[PASS] data and data\submitted will be created during the exam and at submission.'
    Assert-ReportContains $result 'student.exe checks the integrity of the exam package.'
    if ($result.Report.Contains('Press any key') -or [IO.Directory]::Exists($data)) {
        throw 'Batch mode paused or created a persistent data directory.'
    }

    $product = Get-ItemProperty -LiteralPath 'HKLM:\SYSTEM\CurrentControlSet\Control\ProductOptions'
    $version = [Environment]::OSVersion.Version
    if ($product.ProductType -eq 'WinNT' -and $version.Major -eq 10 -and $version.Build -ge 10240 -and
        [Runtime.InteropServices.RuntimeInformation]::OSArchitecture -eq 'X64') {
        $windows = if ($version.Build -ge 22000) { 'Windows 11' } else { 'Windows 10' }
        Assert-ReportContains $result "[PASS] $windows x64, build"
        Assert-ReportContains $result '[PASS] .NET Framework 4.8 or later registered'
        if ($result.ExitCode -ne 0) { throw $result.Report }
    }

    [IO.Directory]::CreateDirectory($data) | Out-Null
    [IO.File]::WriteAllText($submitted, 'keep this existing file')
    [IO.File]::Delete($package)
    [IO.Directory]::CreateDirectory($package) | Out-Null
    $result = Invoke-BootstrapCheck $env:ComSpec
    if ($result.ExitCode -ne 1) { throw $result.Report }
    Assert-ReportContains $result '[CHECK] Missing or invalid exam.package file'
    Assert-ReportContains $result '[CHECK] A file occupies data\submitted'
    if ([IO.File]::ReadAllText($submitted) -ne 'keep this existing file') {
        throw 'Environment check altered an existing file.'
    }

    [IO.Directory]::Delete($package)
    [IO.File]::WriteAllText($package, 'fixture')
    [IO.File]::Delete($submitted)
    [IO.Directory]::CreateDirectory($submitted) | Out-Null
    $native = Invoke-BootstrapCheck $env:ComSpec -Interactive
    Assert-ReportContains $native '[PASS] data is writable.'
    Assert-ReportContains $native '[PASS] data\submitted is writable.'
    Assert-ReportContains $native 'Press any key to close.'
    $wow64 = Join-Path $env:SystemRoot 'SysWOW64/cmd.exe'
    if (Test-Path -LiteralPath $wow64) {
        $redirected = Invoke-BootstrapCheck $wow64
        if ($redirected.ExitCode -ne $native.ExitCode -or
            !$native.Report.StartsWith($redirected.Report, [StringComparison]::Ordinal)) {
            throw "32-bit cmd.exe reported different environment checks.`n$($redirected.Report)"
        }
    }
    if (Get-ChildItem -LiteralPath $fixture -Recurse -Force -Filter '.linuxexam-check-*') {
        throw 'Environment check left a write probe behind.'
    }
    Write-Output 'PASS standalone student environment check'
} finally {
    $resolved = (Resolve-Path -LiteralPath $fixture).Path
    if (!$resolved.StartsWith($fixturePrefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Fixture path resolved outside its intended directory: $resolved"
    }
    Remove-Item -LiteralPath $resolved -Recurse -Force
}
