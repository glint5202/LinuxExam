[CmdletBinding()]
param([string]$Distribution, [string]$RunRoot)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (!$Distribution) { $Distribution = Join-Path $root 'artifacts/portable' }
$teacher = (Resolve-Path -LiteralPath (Join-Path $Distribution 'teacher-cli.exe')).ProviderPath
$utf8 = New-Object System.Text.UTF8Encoding($false)
if (!$RunRoot) { $RunRoot = Join-Path $root 'artifacts/test-runs' }
$RunRoot = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($RunRoot)
$run = Join-Path $RunRoot ([guid]::NewGuid().ToString('N').Substring(0, 16))
$temp = Join-Path $run 'temp'
$previewRoot = Join-Path $run 'p'
New-Item -ItemType Directory -Path $run,$temp | Out-Null

function Require($condition, [string]$message) {
    if (!$condition) { throw $message }
}

function Write-Json([string]$path, $value) {
    [IO.File]::WriteAllText($path, ($value | ConvertTo-Json -Depth 30 -Compress), $utf8)
    $path
}

function Invoke-Cli {
    param(
        [string]$Exe = $teacher,
        [Parameter(Mandatory)][AllowEmptyString()][string]$Arguments,
        $Request,
        [int[]]$ExitCode = @(0),
        [AllowEmptyString()][string]$InputText,
        [scriptblock]$WhileRunning,
        [switch]$Raw
    )

    if ($Arguments -match '^preview-[a-z]+$') {
        if ($null -eq $Request) { $Request = @{} }
        $Request = @{Work=$previewRoot} + $Request
    }
    $start = New-Object Diagnostics.ProcessStartInfo
    $start.FileName = $Exe
    $start.Arguments = $Arguments
    $start.WorkingDirectory = $run
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardInput = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.StandardOutputEncoding = $utf8
    $start.StandardErrorEncoding = $utf8
    $start.EnvironmentVariables['TEMP'] = $temp
    $start.EnvironmentVariables['TMP'] = $temp
    $process = [Diagnostics.Process]::Start($start)
    try {
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        if ($null -ne $Request) {
            $payload = $utf8.GetBytes(($Request | ConvertTo-Json -Depth 30 -Compress))
            $process.StandardInput.BaseStream.Write($payload, 0, $payload.Length)
        } elseif ($PSBoundParameters.ContainsKey('InputText')) {
            $payload = $utf8.GetBytes($InputText)
            $process.StandardInput.BaseStream.Write($payload, 0, $payload.Length)
        }
        $process.StandardInput.Close()
        if ($WhileRunning) { & $WhileRunning $process }
        if (!$process.WaitForExit(20000)) {
            $process.Kill()
            throw "CLI timed out ($Arguments)"
        }
        if ($process.ExitCode -notin $ExitCode) {
            throw "Unexpected exit code for $Arguments ($($process.ExitCode), expected $ExitCode). $($stderr.Result)"
        }
        if ($Raw) { return $stdout.Result.TrimEnd() }
        if ($process.ExitCode -eq 0) {
            Require ([string]::IsNullOrWhiteSpace($stderr.Result)) "Unexpected stderr for $Arguments"
            $response = ConvertFrom-Json -InputObject $stdout.Result
            Require ($response.ok -eq $true) "Missing success envelope for $Arguments"
            return ,$response.result
        }
        Require ([string]::IsNullOrWhiteSpace($stdout.Result)) "Unexpected stdout for failed $Arguments"
        $response = ConvertFrom-Json -InputObject $stderr.Result
        Require ($response.ok -eq $false -and $response.error -and $response.type) "Missing structured error for $Arguments"
        $response
    }
    finally {
        if (!$process.HasExited -and !$process.WaitForExit(1000)) { $process.Kill(); $process.WaitForExit() }
        $process.Dispose()
    }
}

function Invoke-StudentUi([string]$StudentExe, [string]$Phase, [string]$Password, $Identity, [string]$Gate, [scriptblock]$WhileRunning) {
    $arguments = '"{0}" {1}' -f $StudentExe, $Phase
    if ($Gate) { $arguments += ' "{0}"' -f $Gate }
    $login = "{0}`n{1}`n{2}`n" -f $Password, $Identity.name, $Identity.id
    (Invoke-Cli -Exe $harness -Arguments $arguments -InputText $login -WhileRunning $WhileRunning -Raw) -split '\r?\n'
}

$version = Invoke-Cli -Arguments '--version'
Require ($version.version -match '^[0-9]+\.[0-9]+\.[0-9]+$' -and $version.schema -eq 1) 'Missing version or incompatible CLI request schema'
$help = Invoke-Cli -Arguments '--help'
$defaultHelp = Invoke-Cli -Arguments ''
Require (($defaultHelp.commands -join ',') -ceq ($help.commands -join ',')) 'CLI without arguments did not return global help'
$required = @(
    'draft-new', 'draft-set', 'question-put', 'template-quick', 'template-get',
    'check', 'trial', 'template-trial', 'password-generate', 'publish',
    'preview-start', 'preview-run', 'preview-info', 'preview-list', 'preview-import', 'preview-cleanup',
    'import', 'evidence', 'grade-list', 'grade-batch', 'grade-clear', 'export', 'export-review'
)
foreach ($command in $required) {
    Require ($command -in $help.commands) "Global CLI help omits $command"
}
Require (@($help.commands | Sort-Object -Unique).Count -eq @($help.commands).Count) 'Duplicate command in CLI help'
foreach ($command in $help.commands) {
    Require ($command -cmatch '^[a-z]+(?:-[a-z]+)*$') "Invalid command in CLI help: $command"
    $detail = Invoke-Cli -Arguments "help $command"
    Require ($detail.command -ceq $command -and $detail.summary -and $detail.request -and $null -ne $detail.example) "Incomplete help for $command"
    Require (Test-Path -LiteralPath (Join-Path $Distribution $detail.manual) -PathType Leaf) "Missing bundled manual for $command"
}
$null = Invoke-Cli -Arguments 'publish --help'
$null = Invoke-Cli -Arguments 'help unused-command' -ExitCode 2

$privateNote = 'PARITY-PRIVATE-RUBRIC'
$privatePrompt = 'PARITY-ENCRYPTED-QUESTION'
$preExam = 'PARITY-PUBLIC-LOGIN'
$studentText = 'PARITY-STUDENT-TEXT'
$unicode = "$([char]0x4E2D)$([char]0x6587)"
$blank = Join-Path $run 'draft.json'
$draft = Invoke-Cli -Arguments 'draft-new' -Request @{Out=$blank}
Require (Test-Path -LiteralPath $blank -PathType Leaf) 'draft-new did not save a draft'
Require ($draft.Questions[0].Id -eq 'Q1' -and $draft.Questions[0].Parts[0].Id -eq '1') 'Draft did not initialize the default question'
$null = Invoke-Cli -Arguments 'check' -Request @{Source=$blank} -ExitCode 2

$settings = Write-Json (Join-Path $run 'settings.json') @{
    Title = "Parity $unicode"
    Minutes = 6
    NetworkTime = $false
    ShowPoints = $false
    PreExamInstructions = $preExam
    Instructions = 'PARITY-IN-EXAM'
}
$configured = Join-Path $run 'configured.json'
$settingsRequest = Write-Json (Join-Path $run 'settings-request.json') @{Source=$blank;Out=$configured;Input=$settings}
$null = Invoke-Cli -Arguments ('draft-set --request "' + $settingsRequest + '"')
$question = Write-Json (Join-Path $run 'question.json') @{
    Id='Q1'
    Prompt=$privatePrompt
    Notes=$privateNote
    Parts=@(
        @{Id='1';Prompt="Write your answer $unicode";Points=8},
        @{Id='2';Prompt='Explain the output';Points=8}
    )
}
$withQuestion = Join-Path $run 'with-question.json'
$null = Invoke-Cli -Arguments 'question-put' -Request @{Source=$configured;Out=$withQuestion;Input=$question}
$quickTemplate = Write-Json (Join-Path $run 'quick-template.json') @{
    Output='PARITY-TEMPLATE-OUTPUT';FilePath='initial.tsv';FileContent="template $unicode"
}
$localTemplate = Join-Path $run 'local-template.json'
$null = Invoke-Cli -Arguments 'template-quick' -Request @{
    Source=$withQuestion;Out=$localTemplate;Question='Q1';Name='parity-report';Input=$quickTemplate
}
$source = Join-Path $run 'finished.json'
$null = Invoke-Cli -Arguments 'template-quick' -Request @{Source=$localTemplate;Out=$source;Name='parity-global'}
$template = Invoke-Cli -Arguments 'template-get' -Request @{Source=$source;Question='Q1';Name='parity-report'}
Require ($template.Rules[0].Output -ceq 'PARITY-TEMPLATE-OUTPUT') 'Question template was lost'
$check = Invoke-Cli -Arguments 'check' -Request @{Source=$source}
Require $check.valid 'Completed draft did not validate'

$templateTrial = Invoke-Cli -Arguments 'template-trial' -Request @{Source=$source;Name='parity-global'}
Require ($templateTrial.replies[0].output -like '*parity-global*' -and $templateTrial.replies[0].exit -eq 0) 'Isolated template help did not run'
$work = Join-Path $run 'trial.json'
$trial = Invoke-Cli -Arguments 'trial' -Request @{
    Source=$source;Question='Q1';Work=$work
    Actions=@(
        @{Op='command';Value='mkdir work'},
        @{Op='command';Value='parity-report -o work/output.tsv'}
    )
}
$resumedTrial = Invoke-Cli -Arguments 'trial' -Request @{
    Source=$source;Question='Q1';Work=$work
    Actions=@(
        @{Op='command';Value='cat work/output.tsv'},
        @{Op='reset'},
        @{Op='command';Value='cat work/output.tsv'}
    )
}
Require ($trial.replies[1].output -like '*PARITY-TEMPLATE-OUTPUT*' -and $resumedTrial.replies[0].output -like "*template $unicode*") 'Trial did not preserve scene and UTF-8 command output across calls'
Require ($resumedTrial.replies[0].exit -eq 0 -and $resumedTrial.replies[2].exit -ne 0) 'Trial reset did not restore the initial scene'
$password = (Invoke-Cli -Arguments 'password-generate').password
Require ($password.Length -ge 10) 'Password generation returned no usable password'

$compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$harness = Join-Path $run 'preview-ui-parity.exe'
$manifest = Join-Path $root 'src/windows.manifest'
& $compiler /nologo /langversion:5 /platform:x64 /codepage:65001 /target:exe "/out:$harness" "/win32manifest:$manifest" /r:System.Windows.Forms.dll /r:System.Drawing.dll (Join-Path $PSScriptRoot 'preview-ui-parity.cs')
Require ($LASTEXITCODE -eq 0) 'Could not compile the GUI parity driver'

$null = Invoke-Cli -Arguments 'publish' -Request @{Source=$source;Out=$run;Password=$password;Validation=$true} -ExitCode 2
Require (!(Get-ChildItem -LiteralPath $run -Recurse -Filter '*.zip')) 'Rejected validation publication left a ZIP'
$formal = Invoke-Cli -Arguments 'publish' -Request @{Source=$source;Out=$run}
Require ($formal.password.Length -ge 10 -and (Test-Path -LiteralPath $formal.key) -and (Test-Path -LiteralPath $formal.source)) 'Formal publication did not return a generated password and private publication files'
Require ([IO.File]::ReadAllText($formal.source).Contains($privateNote)) 'Private source omitted the teacher rubric'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$formalStudent = Join-Path $run 'formal-student'
[IO.Compression.ZipFile]::ExtractToDirectory($formal.zip, $formalStudent)
$allowedPayload = @('student.exe', 'student.exe.config', 'check-environment.cmd', 'exam.package', 'README.txt', 'LICENSE', 'THIRD-PARTY-NOTICES.md')
$payload = @(Get-ChildItem -LiteralPath $formalStudent -Recurse -Force)
Require (!(Compare-Object $allowedPayload @($payload.Name))) 'Unexpected formal student payload'
foreach ($file in $payload) {
    $text = [Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes($file.FullName))
    Require (!$text.Contains($privateNote) -and !$text.Contains($privatePrompt) -and !$text.Contains($formal.password)) "Formal student file exposed a private marker in $($file.Name)"
}
$formalExe = Join-Path $formalStudent 'student.exe'
$null = Invoke-Cli -Exe $formalExe -Arguments 'session' -ExitCode 2 -Raw

$preview = Invoke-Cli -Arguments 'preview-start' -Request @{Source=$source;Password=$password}
try {
    Require ($preview.preview -and $preview.password -ceq $password) 'Preview did not identify its workspace and opening password'
    $studentFolder = Split-Path -Parent $preview.student
    Require ($studentFolder -ceq (Split-Path -Parent $preview.studentCli) -and $studentFolder -ceq (Split-Path -Parent $preview.package) -and
        $preview.work -ceq (Join-Path $studentFolder 'data') -and (Test-Path -LiteralPath $preview.teacherKey) -and
        (Test-Path -LiteralPath $preview.teacherSource)) 'Preview did not expose one self-contained student directory and its private teacher files'
    Require (!(Get-ChildItem -LiteralPath $preview.directory -Recurse -Filter '*.zip')) 'Preview wrote a distributable ZIP'
    Require ((Get-FileHash -LiteralPath $formalExe).Hash -ceq (Get-FileHash -LiteralPath $preview.student).Hash) 'Temporary and formal GUI executables differ'
    $studentHelp = Invoke-Cli -Exe $preview.studentCli -Arguments '--help'
    Require (!(Compare-Object @('environment','selfcheck','session') @($studentHelp.commands))) 'Temporary CLI help omitted the normal entries'
    $sessionHelp = Invoke-Cli -Exe $preview.studentCli -Arguments 'help session'
    $studentActions = @('paper','select','command','keys','view','complete','history','text','answers','status','submit')
    Require (!(Compare-Object $studentActions @($sessionHelp.actions.PSObject.Properties.Name))) 'Temporary CLI help should describe the exam workflow'
    $previews = Invoke-Cli -Arguments 'preview-list'
    Require ($preview.preview -in $previews.previews.preview) 'Preview did not appear in list'
    $info = Invoke-Cli -Arguments 'preview-info' -Request @{Preview=$preview.preview}
    $publicJson = $info | ConvertTo-Json -Depth 30 -Compress
    Require ($publicJson.Contains($preExam) -and !$publicJson.Contains($privatePrompt) -and !$publicJson.Contains($privateNote) -and !$publicJson.Contains($password)) 'Preview before unlock exposed nonpublic information or omitted login text'
    $identity = @{name="Student $unicode";id='PARITY-001'}
    $null = Invoke-Cli -Arguments 'preview-run' -Request @{Preview=$preview.preview;Identity=$identity} -ExitCode 2
    foreach ($op in 'scene','focus','blur','checkpoint','unknown-op') {
        $null = Invoke-Cli -Exe $preview.studentCli -Arguments 'session' -Request @{
            Password=$password;Identity=$identity;Actions=@(@{Op='paper'}, @{Op=$op})
        } -ExitCode 2
    }
    Require (!(Get-ChildItem -LiteralPath $preview.work -Filter '*.state')) 'Rejected student actions started the exam'

    $idle = Invoke-Cli -Arguments 'preview-start' -Request @{Source=$source}
    $unrelated = Join-Path (Split-Path -Parent $preview.directory) ([Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $unrelated | Out-Null
    $sentinel = Join-Path $unrelated 'keep.txt'
    [IO.File]::WriteAllText($sentinel, 'unrelated')
    $gate = Join-Path $run 'live-gui'
    $start = @(Invoke-StudentUi $preview.student 'start' $password $identity $gate {
        param($process)
        try {
            $wait = [Diagnostics.Stopwatch]::StartNew()
            while (!(Test-Path -LiteralPath ($gate + '.ready')) -and !$process.HasExited -and $wait.ElapsedMilliseconds -lt 10000) {
                Start-Sleep -Milliseconds 20
            }
            if ($process.HasExited) { return }
            Require (Test-Path -LiteralPath ($gate + '.ready')) 'GUI did not open the attempt in time for cleanup verification'
            $clear = Invoke-Cli -Arguments 'preview-cleanup' -Request @{All=$true}
            Require ($idle.preview -in $clear.deleted -and $preview.preview -in $clear.skipped.id -and
                !(Test-Path -LiteralPath $idle.directory) -and (Test-Path -LiteralPath $preview.package) -and
                (Test-Path -LiteralPath $sentinel) -and (Test-Path -LiteralPath $formal.zip)) 'One-click cleanup did not protect the live GUI, formal publication, and unrelated directory'
        } finally { [IO.File]::WriteAllText(($gate + '.release'), '') }
    })

    $null = Invoke-Cli -Exe $preview.studentCli -Arguments 'session' -Request @{
        Password=$password;Actions=@(@{Op='status'})
    } -ExitCode 1
    $null = Invoke-Cli -Exe $preview.studentCli -Arguments 'session' -Request @{
        Password=$password;Identity=@{name=$identity.name;id='PARITY-WRONG'};Actions=@(@{Op='status'})
    } -ExitCode 1
    $guiEvidence = Invoke-Cli -Exe $preview.studentCli -Arguments 'session' -Request @{
        Password=$password;Identity=$identity
        Actions=@(@{Op='answers'}, @{Op='history'}, @{Op='complete';Value='cat gui'}, @{Op='command';Value='cat gui.txt'},
            @{Op='status'})
    }
    Require ($guiEvidence.attempt -ceq $start[0] -and [DateTimeOffset]$guiEvidence.deadline -eq [DateTimeOffset]$start[1]) 'Student CLI did not resume the GUI attempt and deadline'
    Require ($guiEvidence.replies[0].'1' -ceq 'PARITY-GUI-TEXT') 'Student CLI did not recover the GUI-written answer'
    Require ('printf gui-written > gui.txt' -in $guiEvidence.replies[1]) 'Student CLI did not recover the GUI command history'
    Require ($guiEvidence.replies[2].Line -like '*gui.txt*') 'Student CLI did not complete the path created in the GUI'
    Require ($guiEvidence.replies[3].TrimEnd() -ceq 'gui-written') 'Student CLI did not recover the GUI-created file'
    Require ($guiEvidence.replies[4].RemainingSeconds -gt 0) 'Student CLI did not report the running timer'
    $diagnostics = Invoke-Cli -Arguments 'preview-run' -Request @{
        Preview=$preview.preview;Password=$password;Identity=$identity
        Actions=@(@{Op='focus'}, @{Op='blur'}, @{Op='checkpoint'}, @{Op='scene'})
    }
    Require ($diagnostics.attempt -ceq $guiEvidence.attempt -and
        @($diagnostics.replies[0].Files.PSObject.Properties.Name | Where-Object { $_ -like '*/gui.txt' }).Count -eq 1) 'Teacher preview lost its diagnostic actions'
    $started = Invoke-Cli -Arguments 'preview-run' -Request @{
        Preview=$preview.preview;Password=$password;Identity=$identity
        Actions=@(@{Op='paper'}, @{Op='command';Value='parity-report --output submission.tsv'}, @{Op='text';Value=$studentText})
    }
    $view = $started.replies[0]
    Require ($view.Title -ceq "Parity $unicode" -and $view.ShowPoints -eq $false -and $view.Questions[0].Prompt -ceq $privatePrompt) 'Unlocked student paper did not match the authored paper'
    $studentJson = $view | ConvertTo-Json -Depth 30 -Compress
    Require (!$studentJson.Contains($privateNote) -and $null -eq $view.Questions[0].Parts[0].PSObject.Properties['Points']) 'Student paper exposed a rubric or hidden points'
    $status = Invoke-Cli -Exe $preview.studentCli -Arguments 'validate-session' -Request @{
        Password=$password;Identity=$identity;Actions=@(@{Op='status'})
    }
    Require ($status.attempt -ceq $started.attempt -and $status.deadline -ceq $started.deadline) 'Student CLI did not see the existing preview attempt'
    $guiSubmission = @(Invoke-StudentUi $preview.student 'submit' $password $identity)
    Require ($guiSubmission[0] -ceq $start[0] -and $guiSubmission[1] -ceq $start[1]) 'GUI did not resume the CLI attempt and deadline'
    $submitted = Invoke-Cli -Arguments 'preview-run' -Request @{
        Preview=$preview.preview;Password=$password;Identity=$identity
        Actions=@(@{Op='submit'})
    }
    Require ($submitted.attempt -eq $started.attempt -and $submitted.deadline -eq $started.deadline -and $submitted.submitted -and
        $submitted.replies[0] -ceq $guiSubmission[2]) 'CLI did not recover the GUI-sealed submission'

    $managedImport = Invoke-Cli -Arguments 'preview-import' -Request @{Preview=$preview.preview}
    Require (@($managedImport.attempts).Count -eq 1 -and $managedImport.attempt -ceq $submitted.attempt) 'Managed import did not hand off the GUI-sealed submission'
    $formalSubmission = @(Invoke-StudentUi $formalExe 'formal' $formal.password $identity)
    $formalAnswers = Split-Path -Parent $formalSubmission[2]
    $formalImport = Invoke-Cli -Arguments 'import' -Request @{Directory=$formalAnswers;Key=$formal.key}
    $wrongFormalImport = Invoke-Cli -Arguments 'import' -Request @{Directory=$formalAnswers;Key=$preview.teacherKey}
    Require (@($formalImport.attempts).Count -eq 1 -and $formalImport.attempts[0].Attempt -ceq $formalSubmission[0] -and
        @($wrongFormalImport.attempts).Count -eq 0) 'Formal submission was unreadable or was accepted with the preview key'

    $inbox = Join-Path $run 'inbox'
    New-Item -ItemType Directory -Path $inbox | Out-Null
    Copy-Item -LiteralPath @([string]$submitted.replies[-1], $preview.teacherKey, $preview.teacherSource) -Destination $inbox
    $import = Invoke-Cli -Arguments 'import' -Request @{Directory=$inbox}
    Require (@($import.attempts).Count -eq 1 -and $import.attempts[0].Attempt -eq $submitted.attempt) 'CLI did not discover the adjacent key and import the preview submission'
    $reviewRequest = @{Directory=$inbox;Attempt=$submitted.attempt;Question='Q1'}
    $evidence = Invoke-Cli -Arguments 'evidence' -Request $reviewRequest
    Require ($evidence.text.'Q1/1' -ceq $studentText -and $evidence.text.'Q1/2' -ceq 'PARITY-GUI-SEALED' -and
        $evidence.changes -like '*submission.tsv*' -and !$evidence.notes) 'Grading did not recover CLI and GUI evidence, or exposed notes by default'
    $notesEvidence = Invoke-Cli -Arguments 'evidence' -Request ($reviewRequest + @{Part='1';IncludeNotes=$true})
    Require ($notesEvidence.notes -ceq $privateNote -and @($notesEvidence.parts).Count -eq 1) 'Explicit notes and part selection did not work'
    $reviewRequest.Out = Join-Path $run 'review'
    $review = Invoke-Cli -Arguments 'export-review' -Request $reviewRequest
    $markdown = [IO.File]::ReadAllText($review.files[0])
    Require ($review.count -eq 1 -and $markdown.Contains($studentText) -and !$markdown.Contains($privateNote)) 'Readable export omitted the answer or included an unrequested rubric'
    $reviewRequest.IncludeNotes = $true
    $notesReview = Invoke-Cli -Arguments 'export-review' -Request $reviewRequest
    Require ([IO.File]::ReadAllText($notesReview.files[0]).Contains($privateNote)) 'Explicit matching rubric did not export'

    $grades = Join-Path $run 'grades.json'
    $gradeRequest = @{Directory=$inbox;Grades=$grades;Attempt=$submitted.attempt;Question='Q1';Part='1'}
    $missingOutput = Join-Path $run 'missing-grades-export'
    foreach ($command in 'grade-list','grade','grade-clear','grade-batch','export','grades-open') {
        $errorReply = Invoke-Cli -Arguments $command -ExitCode 1 -Request ($gradeRequest + @{
            Score=0;Out=$missingOutput;Scores=@(@{Part='1';Score=0})
        })
        Require ($errorReply.type -eq 'FileNotFoundException' -and $errorReply.error -like '*grades-save*') "Missing Grades was not rejected with guidance by $command"
    }
    Require (!(Test-Path -LiteralPath $grades) -and !(Test-Path -LiteralPath ($grades+'.lock')) -and
        !(Test-Path -LiteralPath $missingOutput)) 'Missing Grades was treated as a writable or empty file'
    $newGrades = Invoke-Cli -Arguments 'grades-save' -Request @{Out=$grades}
    Require ($newGrades.saved -and $newGrades.count -eq 0) 'grades-save did not create an empty progress file'
    $batch = Invoke-Cli -Arguments 'grade-batch' -Request @{
        Directory=$inbox;Grades=$grades;Scores=@(
            @{Attempt=$submitted.attempt;Question='Q1';Part='1';Score=0;Comment='PARITY-GRADE'}
        )
    }
    Require ($batch.saved -and $batch.changed -eq 1) 'Batch grade did not save'
    $grade = Invoke-Cli -Arguments 'grade-list' -Request $gradeRequest
    $part = $grade.attempts[0].parts[0]
    Require ($null -ne $part.score -and $part.score -eq 0 -and $part.comment -ceq 'PARITY-GRADE' -and $part.points -eq 8) 'Grade list lost the zero score, max score, or comment'
    $savedGrades = [IO.File]::ReadAllText($grades)
    $backup = Join-Path $run 'backup.grades.json'
    $copied = Invoke-Cli -Arguments 'grades-save' -Request @{Grades=$grades;Out=$backup}
    $openedGrades = Invoke-Cli -Arguments 'grades-open' -Request @{Grades=$backup}
    Require ($copied.saved -and $openedGrades.count -eq 1 -and [IO.File]::ReadAllText($backup) -ceq $savedGrades) 'Saved grading progress did not reopen intact'
    foreach ($directoryLength in 199, 241) {
        $longDirectory = Join-Path $run ('p' * ($directoryLength - $run.Length - 1))
        $leaf = ('g' * (257 - $longDirectory.Length - 1 - '.json'.Length)) + '.json'
        $longGrades = Join-Path $longDirectory $leaf
        Require ($longGrades.Length -eq 257) 'Long grading fixture is not at the 257-character boundary'
        $newLong = Invoke-Cli -Arguments 'grades-save' -Request @{Out=$longGrades}
        Require ($newLong.saved -and $newLong.count -eq 0) 'Cannot initialize progress at a 257-character path'
        $longRequest = $gradeRequest.Clone()
        $longRequest.Grades = $longGrades
        $longUpdate = Invoke-Cli -Arguments 'grade' -Request ($longRequest + @{Score=2;Comment='LONG-PATH'})
        $longPart = (Invoke-Cli -Arguments 'grade-list' -Request $longRequest).attempts[0].parts[0]
        Require ($longUpdate.changed -eq 1 -and $longPart.score -eq 2 -and $longPart.comment -ceq 'LONG-PATH') 'Cannot persist an update at a 257-character path'
    }
    $null = Invoke-Cli -Arguments 'grade-batch' -ExitCode 2 -Request @{
        Directory=$inbox;Grades=$grades;Scores=@(
            @{Attempt=$submitted.attempt;Question='Q1';Part='1';Score=2},
            @{Attempt=$submitted.attempt;Question='Q1';Part='2';Score=9}
        )
    }
    Require ([IO.File]::ReadAllText($grades) -ceq $savedGrades) 'Invalid batch changed previously saved grades'

    $commentRequest = $gradeRequest.Clone()
    $commentRequest.Part = '2'
    $commentText = "PARITY-COMMENT-ONLY`r`n  要点  <next> &`t字"
    $null = Invoke-Cli -Arguments 'grade' -Request ($commentRequest + @{Comment=$commentText})
    $comment = (Invoke-Cli -Arguments 'grade-list' -Request $commentRequest).attempts[0].parts[0]
    Require ($null -eq $comment.score -and $comment.comment -ceq $commentText) 'Comment-only grading invented a score or lost the comment'
    $export = Invoke-Cli -Arguments 'export' -Request @{Directory=$inbox;Grades=$grades;Out=(Join-Path $run 'reports');NewRun=$true}
    Require (Test-Path -LiteralPath (Join-Path $export.directory 'scores.csv') -PathType Leaf) 'Missing score CSV'
    Require (Test-Path -LiteralPath (Join-Path $export.directory 'evidence.json') -PathType Leaf) 'Missing exported evidence'
    $csv = Get-Content -LiteralPath (Join-Path $export.directory 'scores.csv') -Encoding UTF8 | ConvertFrom-Csv
    $html = Get-ChildItem -LiteralPath $export.directory -Filter 'review-*.html'
    $report = [IO.File]::ReadAllText($html.FullName)
    Require ($csv.'Regular points awarded' -eq '0' -and $csv.'Bonus points awarded' -eq '0' -and
        $csv.'Graded parts' -eq '1' -and $csv.'Total parts' -eq '2' -and
        $report.Contains('0 / 8 PARITY-GRADE') -and $report.Contains('Pending / 8 PARITY-COMMENT-ONLY')) 'Score export confused comment-only and zero scores'
    Require ($report.Contains('h1,h2,h3,p,pre{white-space:pre-wrap;') -and
        $report.Contains('<pre><span>' + [Net.WebUtility]::HtmlEncode($studentText) + '</span></pre>') -and
        $report.Contains('<p>Pending / 8 ' + [Net.WebUtility]::HtmlEncode($commentText) + '</p>') -and
        !$report.Contains('<next>')) 'HTML report lost multiline evidence or treated a comment as markup'
    $longReports = Join-Path $run ('r' * (230 - $run.Length - 1))
    $longReview = Invoke-Cli -Arguments 'export-review' -Request @{Directory=$inbox;Out=$longReports}
    $firstReview = [IO.File]::ReadAllText($longReview.files[0])
    $longExport = Invoke-Cli -Arguments 'export' -Request @{Directory=$inbox;Grades=$grades;Out=$longReports}
    $retryReview = Invoke-Cli -Arguments 'export-review' -Request @{Directory=$inbox;Out=$longReports}
    $longHtml = Get-ChildItem -LiteralPath $longReports -Filter 'review-*.html'
    Require ($longReports.Length -eq 230 -and $longReview.count -eq 1 -and $retryReview.count -eq 1 -and
        $longExport.count -eq 1 -and $longHtml.FullName.Length -le 259 -and
        $longReview.files[0].Length -le 259 -and $retryReview.files[0].Length -le 259 -and
        $retryReview.files[0] -cne $longReview.files[0] -and
        [IO.File]::ReadAllText($longReview.files[0]) -ceq $firstReview -and
        [IO.File]::ReadAllText($retryReview.files[0]) -ceq $firstReview -and
        [IO.File]::ReadAllText($longHtml.FullName).Contains("Attempt ID: $($submitted.attempt)") -and
        [IO.File]::ReadAllText($longHtml.FullName).Contains('PARITY-GRADE') -and
        @(Get-ChildItem -LiteralPath $longReports -Force).Count -eq 5) 'Deep export lost a report, overwrote a previous run, or left a temporary file'
    foreach ($oldReport in 'scores.csv','review-an-earlier-attempt.html','evidence.json') {
        $conflictFolder = Join-Path $run ('existing-' + $oldReport)
        New-Item -ItemType Directory -Path $conflictFolder | Out-Null
        [IO.File]::WriteAllText((Join-Path $conflictFolder $oldReport), 'earlier export')
        $blocked = Invoke-Cli -Arguments 'export' -ExitCode 1 -Request @{Directory=$inbox;Grades=$grades;Out=$conflictFolder}
        Require ($blocked.error -like '*NewRun=true*' -and @(Get-ChildItem -LiteralPath $conflictFolder -Force).Count -eq 1 -and
            [IO.File]::ReadAllText((Join-Path $conflictFolder $oldReport)) -ceq 'earlier export') 'Export wrote before checking earlier results'
        $nextExport = Invoke-Cli -Arguments 'export' -Request @{Directory=$inbox;Grades=$grades;Out=$conflictFolder;NewRun=$true}
        Require ((Split-Path -Parent $nextExport.directory) -eq $conflictFolder -and
            (Test-Path -LiteralPath (Join-Path $nextExport.directory 'scores.csv'))) 'NewRun did not export to a separate subdirectory'
    }
    $sharedExport = Join-Path $run 'concurrent-export'
    $secondExport = [pscustomobject]@{ Reply = $null }
    $firstExport = Invoke-Cli -Arguments 'export' -ExitCode @(0,1) -Request @{
        Directory=$inbox;Grades=$grades;Out=$sharedExport
    } -WhileRunning {
        $secondExport.Reply = Invoke-Cli -Arguments 'export' -ExitCode @(0,1) -Request @{
            Directory=$formalAnswers;Key=$formal.key;Out=$sharedExport
        }
    }
    Require (([bool]$firstExport.directory) -xor ([bool]$secondExport.Reply.directory)) 'Only one concurrent export should write to a directory'
    $winner = if ($firstExport.directory) { $submitted.attempt } else { $formalSubmission[0] }
    Require (@(Get-ChildItem -LiteralPath $sharedExport -Force).Count -eq 3 -and
        (Test-Path -LiteralPath (Join-Path $sharedExport "review-$winner.html")) -and
        ([IO.File]::ReadAllText((Join-Path $sharedExport 'scores.csv')).Contains($winner))) 'Concurrent export left a mixed or partial result'
    $null = Invoke-Cli -Arguments 'grade-clear' -Request $gradeRequest
    $null = Invoke-Cli -Arguments 'grade-clear' -Request $commentRequest
    $cleared = Invoke-Cli -Arguments 'grade-list' -Request $gradeRequest
    Require ($null -eq $cleared.attempts[0].parts[0].score) 'Cleared grade should be ungraded'
    Require ((Invoke-Cli -Arguments 'grades-open' -Request @{Grades=$grades}).count -eq 0) 'Clearing scores also clears comment-only records'
}
finally {
    if ($preview.preview) {
        $cleanup = Invoke-Cli -Arguments 'preview-cleanup' -Request @{All=$true}
        Require ($preview.preview -in $cleanup.deleted -and !(Test-Path -LiteralPath $preview.directory) -and
            (Test-Path -LiteralPath $formal.zip) -and (!$sentinel -or (Test-Path -LiteralPath $sentinel))) 'One-click preview cleanup left temporary data or affected protected paths'
    }
}

Write-Output "PASS teacher CLI and published student GUI parity ($run)"
