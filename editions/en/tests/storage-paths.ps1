[CmdletBinding()]
param([string]$Distribution)
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot
if (!$Distribution) { $Distribution = Join-Path $repo 'artifacts/portable' }
$scratch = Join-Path ([IO.Path]::GetTempPath()) ('paths-' + [guid]::NewGuid().ToString('N').Substring(0,8))
[void][IO.Directory]::CreateDirectory($scratch)
$utf8 = New-Object System.Text.UTF8Encoding($false)
function Invoke-Fixture($exe, $command, $request, [switch]$Deny) {
    $requestPath = Join-Path $scratch 'request.json'
    [IO.File]::WriteAllText($requestPath, ($request | ConvertTo-Json -Depth 12), $utf8)
    $info = New-Object Diagnostics.ProcessStartInfo
    $info.FileName = $exe
    $info.Arguments = $command + ' --request "' + $requestPath + '"'
    $info.UseShellExecute = $false
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $info.StandardOutputEncoding = $utf8
    $info.StandardErrorEncoding = $utf8
    $proc = [Diagnostics.Process]::Start($info)
    try {
        $out = $proc.StandardOutput.ReadToEndAsync()
        $err = $proc.StandardError.ReadToEndAsync()
        if (!$proc.WaitForExit(60000)) { $proc.Kill(); throw "$command timed out" }
        if ($Deny) {
            if ($proc.ExitCode -eq 0) { throw "$command unexpectedly succeeded" }
            return ($err.Result | ConvertFrom-Json).error
        }
        if ($proc.ExitCode) { throw "$command failed: $($err.Result)" }
        return ($out.Result | ConvertFrom-Json).result
    } finally { $proc.Dispose() }
}
try {
    $exam = Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $Distribution 'examples/demo.json') | ConvertFrom-Json
    $exam | Add-Member -Force NoteProperty NetworkTime $false
    $source = Join-Path $scratch 'fixture.json'
    [IO.File]::WriteAllText($source, ($exam | ConvertTo-Json -Depth 80), $utf8)
    $preview = Invoke-Fixture (Join-Path $Distribution 'teacher-cli.exe') 'preview-start' @{
        Source=$source; Work=$scratch; Password='fixture-password'
    }
    $student = Join-Path $scratch 'client'
    [void][IO.Directory]::CreateDirectory($student)
    foreach ($file in 'student-cli.exe','student.exe','student.exe.config','exam.package') {
        Copy-Item -LiteralPath (Join-Path (Split-Path $preview.studentCli) $file) -Destination $student
    }
    $cli = Join-Path $student 'student-cli.exe'
    # Explicitly exercise the legacy Windows/.NET path limit also on long-path-enabled hosts.
    [IO.File]::WriteAllText($cli+'.config', '<configuration><runtime><AppContextSwitchOverrides value="Switch.System.IO.UseLegacyPathHandling=true;Switch.System.IO.BlockLongPaths=true"/></runtime></configuration>')
    $base = Join-Path $student 'data'
    $work = Join-Path $base ('x' * (145 - $base.Length - 1))
    $report = Invoke-Fixture $cli 'environment' @{Work=$work}
    if ($report.Ready -or ($report.Checks | Where-Object Id -eq 'data').Status -ne 'pass' -or
        ($report.Checks | Where-Object Id -eq 'submitted').Status -ne 'fail' -or (Test-Path -LiteralPath $base)) {
        throw 'Expected only the answer name to exceed the path limit, with no probe directories left behind.'
    }
    $request = @{Password='fixture-password'; Work=$work; Identity=@{name=('a'*70); student_id='1'; phone='0'}; Actions=@(@{Op='submit'})}
    $failure = Invoke-Fixture $cli 'session' $request -Deny
    if ($failure -notmatch 'Submission directory' -or (Test-Path -LiteralPath $base)) {
        throw 'A long identity path must be diagnosed before the attempt starts.'
    }
    $request.Identity.name = 'A'
    $request.Work = Join-Path $base ('y' * (181 - $base.Length - 1))
    $failure = Invoke-Fixture $cli 'session' $request -Deny
    if ($failure -notmatch 'Attempt directory' -or (Test-Path -LiteralPath $base)) {
        throw 'Checkpoint and lock paths must be diagnosed before creating an attempt directory.'
    }
    $request.Work = $work
    $sealed = Invoke-Fixture $cli 'session' $request
    if (!(Test-Path -LiteralPath $sealed.answerPath -PathType Leaf)) { throw 'A supported actual identity must complete submission.' }
    foreach ($hex in '0123456789abcdef'.ToCharArray()) {
        [void][IO.Directory]::CreateDirectory((Join-Path $base ([string]$hex)))
    }
    $before = @(Get-ChildItem -Force -LiteralPath $base | Sort-Object Name | ForEach-Object Name)
    $request.Work = Join-Path $base 'g'
    $report = Invoke-Fixture $cli 'environment' @{Work=$request.Work}
    $after = @(Get-ChildItem -Force -LiteralPath $base | Sort-Object Name | ForEach-Object Name)
    if (!$report.Ready -or (Compare-Object $before $after)) { throw 'Short Work probe failed or left a test directory.' }
    $sealed = Invoke-Fixture $cli 'session' $request
    if (!(Test-Path -LiteralPath $sealed.answerPath -PathType Leaf)) { throw 'Short Work could not seal the attempt.' }
    Write-Output 'PASS single-character custom Work among occupied single-character siblings.'
    Write-Output 'PASS storage paths: pre-login maximum, actual identity before start, short identity seal at the same boundary.'
} finally {
    $resolved = (Resolve-Path -LiteralPath $scratch).ProviderPath
    if ([IO.Path]::GetDirectoryName($resolved) -eq [IO.Path]::GetTempPath().TrimEnd('\') -and
        [IO.Path]::GetFileName($resolved) -match '^paths-[a-f0-9]{8}$') {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
