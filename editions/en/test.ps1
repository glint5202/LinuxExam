[CmdletBinding()]
param([switch]$CheckClosedDeadline, [switch]$Network, [switch]$CheckJunction)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
& (Join-Path $root 'build.ps1')
& (Join-Path $root 'tests/bootstrap-check.ps1')
& (Join-Path $root 'tests/storage-paths.ps1')
foreach ($name in 'programs-acceptance','shell-acceptance','vim-acceptance','student-ui-smoke','teacher-ui-smoke') {
    & (Join-Path $root ("tests/{0}.ps1" -f $name))
}
& (Join-Path $root 'tests/security.ps1') -Network:$Network
& (Join-Path $root 'tests/session-persistence.ps1')
& (Join-Path $root 'tests/end-to-end.ps1') -CheckClosedDeadline:$CheckClosedDeadline
& (Join-Path $root 'tests/teacher-authoring.ps1')
& (Join-Path $root 'tests/cli-preview.ps1') -Distribution (Join-Path $root 'artifacts/portable') -CheckJunction:$CheckJunction
& (Join-Path $root 'tests/teacher-cli-parity.ps1')
Write-Output 'PASS LinuxExam regression suite'
