[CmdletBinding()]
param([Parameter(Mandatory)][string]$Distribution, [switch]$CheckJunction)
$ErrorActionPreference = 'Stop'
$teacher = Join-Path ([IO.Path]::GetFullPath($Distribution)) 'teacher-cli.exe'
$root = Join-Path (Split-Path $PSScriptRoot) ('artifacts/pv-' + [Guid]::NewGuid().ToString('N').Substring(0, 10))
$utf8 = New-Object System.Text.UTF8Encoding($false)
New-Item -ItemType Directory -Path $root | Out-Null

function Invoke-PreviewCli($command, $request, [switch]$Deny, [switch]$DefaultRoot, $Exe = $teacher) {
    if ($command -like 'preview-*' -and !$DefaultRoot -and !$request.ContainsKey('Work')) {
        $request.Work = Join-Path $root 'separate-work'
    }
    $info = New-Object Diagnostics.ProcessStartInfo
    $info.FileName = $Exe
    $info.Arguments = $command
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardInput = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $info.StandardOutputEncoding = $utf8
    $info.StandardErrorEncoding = $utf8
    $info.EnvironmentVariables['TEMP'] = $root
    $info.EnvironmentVariables['TMP'] = $root
    $process = [Diagnostics.Process]::Start($info)
    try {
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        $json = $request | ConvertTo-Json -Depth 80 -Compress
        $bytes = $utf8.GetBytes($json)
        $process.StandardInput.BaseStream.Write($bytes, 0, $bytes.Length)
        $process.StandardInput.BaseStream.Close()
        if (!$process.WaitForExit(60000)) { $process.Kill(); throw "$command timed out" }
        if ($Deny) {
            if (!$process.ExitCode -or ($stderr.Result | ConvertFrom-Json).ok) { throw "$command accepted a request that should fail" }
        } else {
            if ($process.ExitCode) { throw "$command failed ($($process.ExitCode)) $($stderr.Result)" }
            ($stdout.Result | ConvertFrom-Json).result
        }
    } finally { $process.Dispose() }
}

function Require($condition, $description) { if (!$condition) { throw $description } }

$source = Join-Path $root 'exam.json'
$exam = [IO.File]::ReadAllText((Join-Path $Distribution 'examples/demo.json')) | ConvertFrom-Json
$exam | Add-Member -Force NoteProperty NetworkTime $false
$exam | Add-Member -Force NoteProperty ShowPoints $false
$exam | Add-Member -Force NoteProperty PreExamInstructions 'Preview opening test'
$exam.Questions[0] | Add-Member -Force NoteProperty Notes 'Private grading fixture'
[IO.File]::WriteAllText($source, ($exam | ConvertTo-Json -Depth 80), $utf8)
$sourceHash = (Get-FileHash -LiteralPath $source).Hash
$cwd = $exam.Questions[0].Initial.Cwd

$work = Join-Path $root 'trial.json'
$trial = @{Source=$source; Question='q1'; Work=$work}
$trial.Actions = @(@{Op='command'; Value='mkdir preview-test'}, @{Op='command'; Value='cd preview-test'},
    @{Op='command'; Value='vim result.txt'}, @{Op='keys'; Value='ihello'}, @{Op='view'})
$first = Invoke-PreviewCli trial $trial
Require ($first.scene.Mode -eq 'vim' -and $first.replies[-1].output.Contains('hello')) 'Vim trial did not open'
$trial.Actions = @(@{Op='keys'; Value='<Esc>:wq<Enter>'}, @{Op='files'}, @{Op='status'})
$second = Invoke-PreviewCli trial $trial
$filePath = "$cwd/preview-test/result.txt"
Require ($second.replies[-2].output.$filePath.Text.Trim() -eq 'hello') 'Vim trial did not preserve interaction across invocations'
Require ($second.replies[-1].cwd -eq "$cwd/preview-test") 'Trial cwd was lost'
$trial.Actions = @(@{Op='reset'}, @{Op='command'; Value='test -e preview-test'})
$reset = Invoke-PreviewCli trial $trial
Require ($reset.scene.Cwd -eq $cwd -and $reset.scene.ExitCode -eq 1) 'Trial reset did not restore the baseline'

$copy = Join-Path $root 'other-exam.json'
Copy-Item -LiteralPath $source -Destination $copy
Invoke-PreviewCli trial @{Source=$copy; Question='q1'; Work=$work} -Deny
$null = Invoke-PreviewCli trial @{Source=$copy; Question='q1'; Work=$work; Reset=$true}
Invoke-PreviewCli trial @{Source=$source; Question='q1'; Work=$source; Reset=$true} -Deny
Require ((Get-FileHash -LiteralPath $source).Hash -eq $sourceHash) 'Trial altered the authored source'
$legacy = Invoke-PreviewCli trial @{Source=$source; Question='q1'; Command='pwd'}
Require ($legacy.exit -eq 0 -and $legacy.output -eq $cwd -and @($legacy.PSObject.Properties).Count -eq 3) 'Legacy trial response changed'
$partial = Join-Path $root 'partial.json'
$draft = [IO.File]::ReadAllText($source) | ConvertFrom-Json
$draft.Fields = @()
$draft.Questions[1].Prompt = ''
$local = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'fixtures/templates/tile-report.json')) | ConvertFrom-Json
$local.Name = 'preview-local-tile'
$local.Aliases = @()
$draft.Questions[0].Initial | Add-Member -Force NoteProperty Templates @($local)
[IO.File]::WriteAllText($partial, ($draft | ConvertTo-Json -Depth 80), $utf8)
$legacyDraft = Invoke-PreviewCli trial @{Source=$partial; Question='q1'; Command='pwd'}
Require ($legacyDraft.exit -eq 0) 'A usable question could not be tested in an incomplete draft'
$localTrial = Invoke-PreviewCli template-trial @{Source=$partial; Question='q1'; Name=$local.Name}
Require ($localTrial.replies[0].exit -eq 0 -and @($localTrial.scene.Templates).Count -eq 1 -and
    $localTrial.scene.Templates[0].Name -eq $local.Name) 'A question-local template did not execute in isolation'

$preview = Invoke-PreviewCli preview-start @{Source=$source}
Require ($preview.opening.validation -and $preview.opening.instructions -eq 'Preview opening test' -and
    $preview.opening.fields[0].Id -eq 'name' -and $preview.opening.fields[0].Required -and
    @(Get-ChildItem -LiteralPath $preview.work -Filter '*.state').Count -eq 0) 'Student opening preview differs or started a timer'
Require ((Split-Path $preview.teacherKey) -eq $preview.directory -and
    (Split-Path $preview.teacherSource) -eq $preview.directory -and
    !(Test-Path -LiteralPath (Join-Path $preview.directory 'exam.package')) -and
    @(Get-ChildItem -Recurse -File -LiteralPath $preview.directory -Filter '*.zip').Count -eq 0) 'Preview retains a duplicate package or archive'
$info = Invoke-PreviewCli preview-info @{Preview=$preview.preview}
Require ($info.package -eq $preview.package -and !$info.PSObject.Properties['password']) 'Preview info did not recover safe metadata'
$unlocked = Invoke-PreviewCli preview-info @{Preview=$preview.preview; IncludePassword=$true}
Require ($unlocked.password -eq $preview.password) 'Opt-in opening key recovery failed after restart'
$empty = Invoke-PreviewCli preview-import @{Preview=$preview.preview}
Require (@($empty.attempts).Count -eq 0 -and $null -eq $empty.attempt) 'No-submission import did not return an empty selection'
$list = Invoke-PreviewCli preview-list @{}
Require (@($list.previews).Count -eq 1 -and $list.previews[0].preview -eq $preview.preview) 'Preview is missing from its later process listing'
Invoke-PreviewCli preview-run @{Preview=$preview.preview; Password='deliberately-wrong-key'; Actions=@(@{Op='paper'})} -Deny

$selfcheck = Invoke-PreviewCli selfcheck @{} -Exe $preview.studentCli
Require ($selfcheck.writable -and $selfcheck.instructions -eq $preview.opening.instructions -and
    ($selfcheck.fields.Id -join ',') -eq ($preview.opening.fields.Id -join ',') -and
    @(Get-ChildItem -LiteralPath $preview.work -Filter '*.state').Count -eq 0) 'Student CLI selfcheck differs from the opening screen or started an attempt'
$student = @{Password=$preview.password; Identity=@{name='Preview Test'; student_id='0101'; phone='synthetic'}}
$opened = Invoke-PreviewCli session ($student + @{Actions=@(
    @{Op='paper'}, @{Op='select'; Question='q2'}, @{Op='status'}, @{Op='select'; Question='q1'},
    @{Op='text'; Part='q1.1'; Value='A preview answer'}, @{Op='command'; Value='echo preview-file > answer.txt'}, @{Op='status'}
)}) -Exe $preview.studentCli
$paper = $opened.replies[0]
Require ($paper.Title -eq $exam.Title -and $paper.Instructions -eq $exam.Instructions -and
    $paper.Questions[0].Prompt -eq $exam.Questions[0].Prompt -and !$paper.Questions[0].PSObject.Properties['Notes'] -and
    !$paper.Questions[0].Parts[0].PSObject.Properties['Points']) 'Student paper projection exposes hidden content or lacks visible content'
Require ($opened.replies[1].Current -eq 'q2' -and $opened.replies[-1].Current -eq 'q1' -and
    $opened.replies[-1].RemainingSeconds -gt 0 -and !$opened.submitted) 'Student CLI did not select the question and start the exam'
$resumed = Invoke-PreviewCli preview-run ($student + @{Preview=$preview.preview; Actions=@(
    @{Op='answers'}, @{Op='command'; Value='cat answer.txt'}
)})
Require ($resumed.attempt -eq $opened.attempt -and $resumed.deadline -eq $opened.deadline -and
    $resumed.replies[0].'q1.1' -eq 'A preview answer' -and $resumed.replies[1] -eq 'preview-file') 'Resuming the student CLI attempt lost its deadline, text or virtual file'
$submitted = Invoke-PreviewCli session ($student + @{Actions=@(@{Op='submit'})}) -Exe $preview.studentCli
Require ($opened.attempt -eq $submitted.attempt -and $opened.deadline -eq $submitted.deadline -and
    $submitted.submitted -and $submitted.answerPath -eq $submitted.replies[0] -and
    (Test-Path -LiteralPath $submitted.answerPath -PathType Leaf)) 'Preview did not seal a resumed answer'
$imported = Invoke-PreviewCli preview-import @{Preview=$preview.preview; IncludeIdentity=$true}
Require ($imported.attempt -eq $opened.attempt -and $imported.attempts[0].Attempt -eq $opened.attempt -and
    $imported.directory -eq $preview.work -and $imported.key -eq $preview.teacherKey -and
    $imported.source -eq $preview.teacherSource -and $imported.grades -eq $preview.grades -and
    $imported.attempts[0].Identity[0].Value -eq 'Preview Test') 'Preview import did not expose normal grading context'
$evidence = Invoke-PreviewCli evidence @{Directory=$imported.directory; Key=$imported.key; Attempt=$imported.attempt}
Require ($evidence.Text.'q1/q1.1' -eq 'A preview answer' -and
    @($evidence.Events | Where-Object { $_.Kind -eq 'command' -and $_.Input -eq 'echo preview-file > answer.txt' }).Count -eq 1) 'Sealed preview text or command was missing from imported evidence'
$null = Invoke-PreviewCli grade @{Directory=$imported.directory; Key=$imported.key; Attempt=$imported.attempt;
    Grades=$imported.grades; Question='q1'; Part='q1.1'; Score=1}
Require (Test-Path -LiteralPath $imported.grades -PathType Leaf) 'Normal grading could not save a preview score'

$stateLock = Get-ChildItem -LiteralPath $preview.work -Filter '*.state.lock' | Select-Object -First 1
$handle = [IO.File]::Open($stateLock.FullName, 'Open', 'ReadWrite', 'None')
try { Invoke-PreviewCli preview-cleanup @{Preview=$preview.preview} -Deny } finally { $handle.Dispose() }
Require ((Test-Path -LiteralPath $preview.package) -and (Test-Path -LiteralPath $submitted.replies[0])) 'Busy preview cleanup partially deleted data'
$reports = Join-Path $preview.directory 'reports'
New-Item -ItemType Directory -Path $reports | Out-Null
$report = Join-Path $reports 'report.md'
[IO.File]::WriteAllText($report, 'test report', $utf8)
$reader = [IO.File]::Open($report, 'Open', 'Read', 'Read')
try { Invoke-PreviewCli preview-cleanup @{Preview=$preview.preview} -Deny } finally { $reader.Dispose() }
Require ((Test-Path -LiteralPath $preview.teacherKey) -and (Test-Path -LiteralPath $submitted.replies[0]) -and
    (Test-Path -LiteralPath $report)) 'Locked report made preview cleanup partial or unrecoverable'

$ready = Invoke-PreviewCli preview-start @{Source=$source; Identity=$student.Identity; Actions=@(@{Op='scene'})}
Require ($ready.session.attempt -and $ready.session.replies[0].Cwd -eq $cwd) 'Teacher preview could not start with a diagnostic action'
Require ((Get-FileHash -LiteralPath $preview.teacherKey).Hash -ne (Get-FileHash -LiteralPath $ready.teacherKey).Hash) 'Preview keys were reused'
$gate = Join-Path (Split-Path $preview.directory) ($preview.preview + '.use.lock')
$window = [IO.File]::Open($gate, 'Open', 'Read', 'Read')
try {
    Invoke-PreviewCli preview-cleanup @{Preview=$preview.preview} -Deny
    $bulk = Invoke-PreviewCli preview-cleanup @{All=$true}
    Require (@($bulk.deleted).Count -eq 1 -and $bulk.deleted[0] -eq $ready.preview -and
        @($bulk.skipped).Count -eq 1 -and $bulk.skipped[0].id -eq $preview.preview) 'Bulk cleanup did not isolate the occupied preview'
    Require ((Test-Path -LiteralPath $preview.package) -and (Test-Path -LiteralPath $submitted.replies[0])) 'Bulk cleanup partially deleted the occupied preview'
} finally { $window.Dispose() }
Invoke-PreviewCli preview-cleanup @{} -Deny
Invoke-PreviewCli preview-cleanup @{All=$true; Preview=$preview.preview} -Deny

$foreignId = [Guid]::NewGuid().ToString('N')
$foreign = Join-Path (Split-Path $preview.directory) $foreignId
New-Item -ItemType Directory -Path $foreign | Out-Null
$protected = Join-Path $foreign 'unrelated.txt'
[IO.File]::WriteAllText($protected, 'keep', $utf8)
Invoke-PreviewCli preview-cleanup @{Preview=$foreignId} -Deny
Invoke-PreviewCli preview-cleanup @{Preview=$foreign} -Deny
try {
    [IO.File]::WriteAllText((Join-Path $foreign '.teacher-preview'), $foreignId, $utf8)
    $foreignGate = Join-Path (Split-Path $foreign) ($foreignId + '.use.lock')
    Copy-Item -LiteralPath $gate -Destination $foreignGate
    Invoke-PreviewCli preview-cleanup @{Preview=$foreignId} -Deny
} finally { Remove-Item -LiteralPath (Join-Path $foreign '.teacher-preview'),$foreignGate }
if ($CheckJunction) {
    $junction = Join-Path $preview.directory 'linked'
    New-Item -ItemType Junction -Path $junction -Target $foreign | Out-Null
    try { Invoke-PreviewCli preview-cleanup @{Preview=$preview.preview} -Deny } finally { [IO.Directory]::Delete($junction) }
    $redirectedWork = Join-Path $root 'linked-work'
    New-Item -ItemType Junction -Path $redirectedWork -Target (Split-Path (Split-Path $preview.directory)) | Out-Null
    try { Invoke-PreviewCli preview-cleanup @{Preview=$preview.preview; Work=$redirectedWork} -Deny }
    finally { [IO.Directory]::Delete($redirectedWork) }
}
Require (Test-Path -LiteralPath $protected) 'Preview cleanup affected an unrelated directory'

$cleanup = Invoke-PreviewCli preview-cleanup @{Preview=$preview.preview}
$again = Invoke-PreviewCli preview-cleanup @{Preview=$preview.preview}
Require ($cleanup.deleted -and !$again.deleted -and !(Test-Path -LiteralPath $preview.directory) -and
    !(Test-Path -LiteralPath $gate) -and (Test-Path -LiteralPath $source)) 'Preview cleanup did not stay within its managed files'

$default = Invoke-PreviewCli preview-start @{Source=$source} -DefaultRoot
try {
    $defaultLocation = Join-Path ([IO.Path]::GetFullPath($Distribution)) 'LinuxExam-TeacherPreview'
    Require ((Split-Path $default.directory) -eq $defaultLocation) 'Default preview directory depends on a temporary environment'
    $found = Invoke-PreviewCli preview-list @{} -DefaultRoot
    Require ($found.previews.preview -contains $default.preview) 'Independent teacher processes did not rediscover the default-root preview'
    [IO.File]::WriteAllText((Join-Path $default.directory '.opening.dpapi'), 'damaged', $utf8)
    Invoke-PreviewCli preview-info @{Preview=$default.preview; IncludePassword=$true} -Deny -DefaultRoot
} finally { $null = Invoke-PreviewCli preview-cleanup @{Preview=$default.preview} -DefaultRoot }
Require (!(Test-Path -LiteralPath $default.directory)) 'Corrupt opening key prevented owned preview cleanup'

$old = Invoke-PreviewCli preview-start @{Source=$source}
$validation = Join-Path $old.directory ('validation-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $validation | Out-Null
Move-Item -LiteralPath $old.teacherKey,$old.teacherSource -Destination $validation
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory((Split-Path $old.student), (Join-Path $validation 'validation.zip'))
[IO.File]::WriteAllText((Join-Path $old.directory '.teacher-cli-preview'), $old.preview, $utf8)
Remove-Item -LiteralPath (Join-Path $old.directory '.teacher-preview'),(Join-Path $old.directory '.opening.dpapi'),
    (Join-Path (Split-Path $old.directory) ($old.preview + '.use.lock'))
$oldInfo = Invoke-PreviewCli preview-info @{Preview=$old.preview; IncludePassword=$true}
Require ($oldInfo.zip -eq (Join-Path $validation 'validation.zip') -and !$oldInfo.PSObject.Properties['password']) 'Old marked preview layout could not be read'
$oldCleanup = Invoke-PreviewCli preview-cleanup @{Preview=$old.preview}
Require ($oldCleanup.deleted -and !(Test-Path -LiteralPath $old.directory)) 'Old marked preview could not be cleaned'
Write-Output "PASS teacher trial and student preview ($root)"
