[CmdletBinding()]
param([string]$Distribution, [switch]$CheckClosedDeadline, [string]$RunRoot)
$ErrorActionPreference='Stop'
$OutputEncoding = New-Object System.Text.UTF8Encoding($false)
[Console]::OutputEncoding=$OutputEncoding
$root=Split-Path $PSScriptRoot
if (!$Distribution) { $Distribution=Join-Path $root 'artifacts/portable' }
$teacher=Join-Path $Distribution 'teacher-cli.exe'
if (!$RunRoot) { $RunRoot=Join-Path $root 'artifacts' }
$run=Join-Path $RunRoot ('e2e-'+[guid]::NewGuid().ToString('N').Substring(0,8))
New-Item -ItemType Directory -Path $run -Force | Out-Null
function Invoke-Json($exe,$cmd,$request,[switch]$Deny) {
    $info = New-Object Diagnostics.ProcessStartInfo
    $info.FileName = $exe
    $info.Arguments = $cmd
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardInput = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $info.StandardOutputEncoding = [Text.Encoding]::UTF8
    $info.StandardErrorEncoding = [Text.Encoding]::UTF8
    $process = [Diagnostics.Process]::Start($info)
    try {
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        $json = $request | ConvertTo-Json -Depth 80 -Compress
        $payload = [Text.Encoding]::UTF8.GetBytes($json)
        $process.StandardInput.BaseStream.Write($payload,0,$payload.Length)
        $process.StandardInput.BaseStream.Close()
        if (!$process.WaitForExit(60000)) { $process.Kill(); throw "$cmd timed out" }
        if ($Deny) {
            Require ($process.ExitCode -ne 0 -and ($stderr.Result | ConvertFrom-Json).ok -eq $false) "$cmd accepted a request that should fail"
            return
        }
        if ($process.ExitCode) { throw "$cmd failed ($($process.ExitCode)): $($stderr.Result)" }
        ($stdout.Result | ConvertFrom-Json).result
    } finally { $process.Dispose() }
}
function Require($condition,$description) { if (!$condition) {throw $description} }
function Put-Json($path,$value){[IO.File]::WriteAllText($path,($value|ConvertTo-Json -Depth 80),$OutputEncoding)}
function Read-Json($path){[IO.File]::ReadAllText($path)|ConvertFrom-Json}
function Unpack($zip,$dir){Add-Type -AssemblyName System.IO.Compression.FileSystem;[IO.Compression.ZipFile]::ExtractToDirectory($zip,$dir)}
function Read-ReviewIdentity($markdown) {
    [regex]::Match($markdown, '(?m)^## Student information\r?\n\r?\n((?:- [^\r\n]*\r?\n)+)').Groups[1].Value.TrimEnd() -replace '\r\n', "`n"
}
$exam=Read-Json (Join-Path $Distribution 'examples/demo.json')
$exam | Add-Member NoteProperty NetworkTime $false -Force
$exam.Questions[0] | Add-Member NoteProperty Notes 'TEACHER_NOTE_NEVER_PUBLISH' -Force
$resourceScene=$exam.Questions[1].Initial
$resourceScene.Files | Add-Member NoteProperty '/data/tiles/z-control.txt' @{Text='ref'}
$resourceScene.Files | Add-Member NoteProperty '/database' @{Dir=$true}
foreach ($disk in $resourceScene.Machine.Disks) { $disk.SizeMiB=400; $disk.UsedMiB=100 }
$resourceScene.Machine.Disks[0].UsedMiB=10
$customLabel='实验组 `[A]&<b>`' + "`n" + '## 伪造标题'
$customValue='LAB-A ``[登记](https://example.invalid)<script> `` | & *' + "`t" + '结束'
$exam.Fields=@($exam.Fields[0], @{Id='lab_group';Label=$customLabel;Report=$false}, $exam.Fields[1], $exam.Fields[2])
$exam.Minutes=1
$paper=Join-Path $run 'source.json'
Put-Json $paper $exam
$examples=@(Get-ChildItem -LiteralPath (Join-Path $Distribution 'examples/templates') -File -Filter '*.json')
Require ($examples.Count -eq 1 -and $examples[0].Name -eq 'fastqc.json') 'Expected FastQC as the sole bundled software template'
$custom=Read-Json (Join-Path $PSScriptRoot 'fixtures/templates/tile-report.json')
$custom.Name='classroom-ledger';$custom.Aliases=@();$custom.Rules[-1].Output="Classroom demo success"
$customPath=Join-Path $run 'new-template.json';Put-Json $customPath $custom
$paper2=Join-Path $run 'configured.json'
$null=Invoke-Json $teacher 'template-put' @{Source=$paper;Template=$customPath;Out=$paper2}
$null=Invoke-Json $teacher 'check' @{Source=$paper2}
$trial=Invoke-Json $teacher 'trial' @{Source=$paper2;Question='q1';Command='classroom-ledger manifest.tsv -o custom.tsv'}
Require ($trial.exit -eq 0 -and $trial.output -like '*Classroom demo*') 'Custom template did not execute'
$pw=[guid]::NewGuid().ToString('N')
$previewRoot=Join-Path $run 'p'
Invoke-Json $teacher 'publish' @{Source=$paper2;Out=$run;Password=$pw;Validation=$true} -Deny
Require (!(Get-ChildItem -LiteralPath $run -Recurse -Filter '*.zip')) 'Rejected validation publication created a ZIP'
$preview=Invoke-Json $teacher 'preview-start' @{Source=$paper2;Work=$previewRoot;Password=$pw}
$official=Invoke-Json $teacher 'publish' @{Source=$paper2;Out=$run;Password=$pw}
$formDir=Join-Path $run 'formal';Unpack $official.zip $formDir
$allowed=@('student.exe','student.exe.config','check-environment.cmd','exam.package','README.txt','LICENSE','THIRD-PARTY-NOTICES.md')
Require (!(Compare-Object $allowed @(Get-ChildItem -LiteralPath $formDir -Recurse -Force | ForEach-Object Name))) 'Unexpected student payload'
Require ((Get-FileHash -LiteralPath $preview.student).Hash -ceq (Get-FileHash -LiteralPath (Join-Path $formDir 'student.exe')).Hash) 'Temporary and official GUI binaries differ'
Require (!(Get-ChildItem -LiteralPath $preview.directory -Recurse -Filter '*.zip')) 'Temporary student created a ZIP'
foreach($file in Get-ChildItem $formDir -File){$bytes=[IO.File]::ReadAllBytes($file.FullName);$decoded=[Text.Encoding]::UTF8.GetString($bytes);foreach($marker in @('TEACHER_NOTE_NEVER_PUBLISH',$pw,'classroom-ledger')) {Require (!$decoded.Contains($marker)) ('Package exposed a marker in '+$file.Name)}}
$attempt=@{Password=$pw;Identity=@{name='Test甲';student_id='0007';phone='PRIVATE-PHONE-FIXTURE';lab_group=$customValue};Actions=@(
    @{Op='select';Question='q2'},@{Op='command';Value='touch /data/tiles/z-control.txt'},
    @{Op='command';Value='cp /data/tiles/batch.bin /data/tiles/fresh.bin'},
    @{Op='command';Value='cp /data/tiles/batch.bin /database/root.bin'},
    @{Op='select';Question='q1'},@{Op='command';Value='mkdir review'},
    @{Op='command';Value='classroom-ledger manifest.tsv -o review/custom.tsv'},@{Op='text';Value='合成作答'},@{Op='command';Value='ls review'})}
$student=$preview.studentCli
$selfcheck=Invoke-Json $student 'selfcheck' @{}
Require ($selfcheck.writable) 'Temporary student CLI failed selfcheck'
$environment=Invoke-Json $student 'environment' @{}
foreach ($id in 'student_exe','student_config','package','data','submitted') {
    Require (@($environment.Checks | Where-Object { $_.Id -eq $id -and $_.Status -eq 'pass' }).Count -eq 1) "Healthy installation failed check: $id"
}
Require (!(Get-ChildItem -LiteralPath $preview.work -Recurse -File)) 'Checking the environment created an exam record'
$damaged=Join-Path $run 'incomplete-student'
New-Item -ItemType Directory -Path $damaged | Out-Null
$diagnosticCli=Join-Path $damaged 'student-cli.exe'
Copy-Item -LiteralPath $student -Destination $diagnosticCli
[IO.File]::WriteAllText((Join-Path $damaged 'data'),'KEEP-EXISTING-DATA')
$missing=Invoke-Json $diagnosticCli 'environment' @{}
Require ($missing.Ready -eq $false) 'Incomplete installation was marked ready'
foreach ($id in 'student_exe','student_config','package','data') {
    Require (@($missing.Checks | Where-Object { $_.Id -eq $id -and $_.Status -eq 'fail' -and $_.Remediation }).Count -eq 1) "Missing problem or remedy: $id"
}
Require ([IO.File]::ReadAllText((Join-Path $damaged 'data')) -ceq 'KEEP-EXISTING-DATA') 'Diagnostic damaged a conflicting file'
[IO.File]::WriteAllText((Join-Path $damaged 'exam.package'),'synthetic-corrupt-package')
$broken=Invoke-Json $diagnosticCli 'environment' @{}
Require (@($broken.Checks | Where-Object { $_.Id -eq 'package' -and $_.Status -eq 'fail' }).Count -eq 1) 'Corrupt package was accepted'
Invoke-Json $student 'session' ($attempt + @{Package=(Join-Path $formDir 'exam.package')}) -Deny
$first=Invoke-Json $student 'session' $attempt
Require ($first.replies[-1] -match 'custom\.tsv') 'Virtual output missing'
$batchScript = @'
#!/bin/bash
mkdir -p qc
for f in S*.fastq.gz; do
  fastqc -o qc "$f"
done
'@
$batchScript = $batchScript.Replace("`r`n", "`n")
$again=Invoke-Json $student 'session' @{Password=$pw;Identity=$attempt.Identity;Actions=@(
    @{Op='command';Value='cat review/custom.tsv'},@{Op='command';Value='chmod 640 review/custom.tsv'},
    @{Op='select';Question='q2'},@{Op='command';Value='df /data'},@{Op='command';Value='df /database'},
    @{Op='command';Value='ls -t /data/tiles'},@{Op='command';Value='lsblk -f'},
    @{Op='select';Question='q3'},@{Op='command';Value='vim batch_qc.sh'},@{Op='keys';Value=('i'+$batchScript+'<Esc>:wq<Enter>')},
    @{Op='command';Value='bash batch_qc.sh'},@{Op='submit'})}
Require ($again.attempt -eq $first.attempt -and $again.deadline -eq $first.deadline) 'Resume did not preserve attempt and deadline'
Require ($again.replies[2] -match '/dev/vdb\s+409600\s+153600\s+256000' -and
    $again.replies[3] -match '/dev/vda1\s+409600\s+61440\s+348160' -and
    $again.replies[4] -match '^fresh\.bin\s+z-control\.txt\s+batch\.bin' -and
    $again.replies[5] -match 'vdb\s+xfs\s+250M') 'Resumed terminal did not preserve mount usage and modification order'
$answer=[string]$again.replies[-1];Require (Test-Path -LiteralPath $answer) 'No encrypted answer'
Require ([IO.Path]::GetFileName($answer) -like '*0007*.examanswer') 'Unexpected answer filename'
$inbox=Join-Path $run 'inbox';New-Item -ItemType Directory -Path $inbox | Out-Null
Copy-Item -LiteralPath $answer -Destination $inbox;Copy-Item -LiteralPath $answer -Destination (Join-Path $inbox 'duplicate.examanswer')
[IO.File]::WriteAllText((Join-Path $inbox 'invalid.examanswer'),'synthetic-invalid')
$key=$preview.teacherKey
$import=Invoke-Json $teacher 'import' @{Directory=$inbox;Key=$key}
Require (@($import.attempts).Count -eq 1 -and @($import.messages).Count -ge 2) 'Dedup/import failure'
$wrongKey=Invoke-Json $teacher 'import' @{Directory=$inbox;Key=$official.key}
Require (@($wrongKey.attempts).Count -eq 0 -and @($wrongKey.messages).Count -gt 0) 'Official key imported a temporary submission'
$sameStudent=Invoke-Json $student 'session' @{Password=$pw;Work=(Join-Path $preview.work 'repeat-student');Identity=$attempt.Identity;Actions=@(@{Op='submit'})}
$identityInbox=Join-Path $run 'same-identity-inbox'
New-Item -ItemType Directory -Path $identityInbox | Out-Null
Copy-Item -LiteralPath $answer -Destination $identityInbox
Copy-Item -LiteralPath $sameStudent.replies[-1] -Destination $identityInbox
$identityImport=Invoke-Json $teacher 'import' @{Directory=$identityInbox;Key=$key}
Require (@($identityImport.attempts).Count -eq 2 -and @($identityImport.messages | Where-Object {$_ -like '*Duplicate identity*'}).Count -eq 1) 'Distinct attempts by the same registered identity remain available for review'
$evidence=Invoke-Json $teacher 'evidence' @{Directory=$inbox;Key=$key;Attempt=$first.attempt}
Require ($evidence.Text.'q1/q1.1' -eq '合成作答') 'Missing text'
Require (!$evidence.Paper.Questions[0].Notes) 'Teacher notes in student payload'
Require (@($evidence.Events | Where-Object {$_.Input -like 'classroom-ledger*'}).Count -eq 1) 'Missing command'
$reviewDir=Join-Path $run 'readable'
$reviewRequest=@{Directory=$inbox;Key=$key;Out=$reviewDir}
$review=Invoke-Json $teacher 'export-review' $reviewRequest
Require ($review.count -eq 1 -and @($review.files).Count -eq 1 -and @($review.messages).Count -ge 2) 'Review export did not report the imported batch'
$md=[IO.File]::ReadAllText($review.files[0])
$resourceEvidence=Invoke-Json $teacher 'evidence' @{Directory=$inbox;Key=$key;Attempt=$first.attempt;Question='q2'}
$orderChange='Modification order updated /data/tiles/z-control.txt - modification order Not recorded → 1'
Require ($resourceEvidence.changes.Contains('Final machine resources') -and
    $resourceEvidence.changes.Contains('/dev/vdb · mount /data · filesystem xfs · capacity 400 MiB · used 150 MiB · available 250 MiB') -and
    $resourceEvidence.changes.Contains('/dev/vda1 · mount / · filesystem ext4 · capacity 400 MiB · used 60 MiB · available 340 MiB') -and
    $resourceEvidence.changes.Contains($orderChange)) 'Question evidence lost final disk use or a touch-only change'
Require ($md.Contains('/data ` · filesystem ` xfs ` · capacity 400 MiB · used 150 MiB · available 250 MiB') -and
    $md.Contains('**Modification order updated - initial** · ` /data/tiles/z-control.txt ` · File · mode 0644 · 3 bytes · modification order Not recorded') -and
    $md.Contains('**Modification order updated - final** · ` /data/tiles/z-control.txt ` · File · mode 0644 · 3 bytes · modification order 1')) 'Markdown omitted final disk use or initial and final file orders'
Require ($evidence.Scenes.q2.Machine.Disks[1].UsedMiB -eq 100 -and
    $evidence.Scenes.q2.Files.'/data/tiles/z-control.txt'.ModifiedOrder -eq 1) 'Review changed the archived machine baseline or file state'
foreach ($sample in 'S1','S2','S3') {
    $path=$exam.Questions[2].Initial.Cwd+'/qc/'+$sample+'_fastqc.html'
    $report=$evidence.Scenes.q3.Files.$path
    Require ($report.Text -like "*$sample.fastq.gz*" -and $md.Contains($path)) "Missing per-sample FastQC evidence: $sample"
}
$offline=@($evidence.Events | Where-Object { $_.Kind -eq 'network-time' })
Require ($offline.Count -gt 0 -and $evidence.StartedLocal -and $evidence.SubmittedLocal) 'Missing local exam timestamps'
foreach ($item in $offline) {
    Require ($item.LocalTime -and $item.NetworkStatus -eq 'disabled' -and !$item.NetworkUtc) 'Invalid offline time evidence'
}
Require ($md -match 'Student local time: [0-9T.:\-]+[+-]\d\d:\d\d') 'Local clock sampling time missing from exported Markdown'
foreach($value in @($evidence.Paper.Title,$evidence.Paper.Questions[0].Prompt,$evidence.Paper.Questions[0].Parts[0].Prompt,'合成作答','classroom-ledger manifest.tsv','/home/student/workshop/review/custom.tsv',$first.attempt)){
    Require ($md.Contains($value)) ('Missing review evidence: '+$value)
}
foreach($value in @('TEACHER_NOTE_NEVER_PUBLISH',$pw)){
    Require (!$md.Contains($value)) 'Readable report exposed the password or unselected teacher notes'
}
$expectedFirstIdentity=@(
    '- ` Name `: ` Test甲 `'
    '- `` 实验组 `[A]&<b>`\u000a## 伪造标题 ``: ``` LAB-A ``[登记](https://example.invalid)<script> `` | & *\u0009结束 ```'
    '- ` Student ID `: ` 0007 `'
    '- ` Phone number `: ` PRIVATE-PHONE-FIXTURE `'
) -join "`n"
Require ((Read-ReviewIdentity $md) -ceq $expectedFirstIdentity) 'Readable report must preserve registration field order, labels, values and Markdown escaping'
Require (@(Get-ChildItem -LiteralPath $reviewDir -File).Count -eq 1 -and [IO.Path]::GetExtension($review.files[0]) -eq '.md') 'Readable export mixed in grading artifacts'
$repeat=Invoke-Json $teacher 'export-review' $reviewRequest
Require ($repeat.files[0] -ne $review.files[0] -and $repeat.files[0].EndsWith('-2.md') -and [IO.File]::ReadAllText($review.files[0]) -ceq $md) 'Repeated export should keep the existing review'
$reviewRequest.Out=Join-Path $run 'rubric-review'
$reviewRequest.Source=$preview.teacherSource
$withNotes=Invoke-Json $teacher 'export-review' $reviewRequest
Require ([IO.File]::ReadAllText($withNotes.files[0]).Contains('TEACHER_NOTE_NEVER_PUBLISH')) 'Explicit matching rubric missing'
$reviewRequest.Out=Join-Path $run 'wrong-rubric'
$reviewRequest.Source=$official.source
$rejected=$false
try { $null=Invoke-Json $teacher 'export-review' $reviewRequest } catch { $rejected=$true }
Require ($rejected -and !(Get-ChildItem -LiteralPath $reviewRequest.Out -Filter '*.md' -ErrorAction SilentlyContinue)) 'Mismatched rubric exported'
$second=Invoke-Json $student 'session' @{Password=$pw;Work=(Join-Path $preview.work 'another-attempt');Identity=@{name='Test乙';student_id='0008';phone='PRIVATE-PHONE-TWO'};Actions=@(@{Op='text';Value='第二份独立答案'},@{Op='submit'})}
$batchDir=Join-Path $run 'batch-inbox'
New-Item -ItemType Directory -Path $batchDir | Out-Null
Copy-Item -LiteralPath $answer -Destination $batchDir
Copy-Item -LiteralPath ([string]$second.replies[-1]) -Destination $batchDir
$batch=Invoke-Json $teacher 'export-review' @{Directory=$batchDir;Key=$key;Out=(Join-Path $run 'batch-review')}
$reports=@($batch.files | ForEach-Object { [IO.File]::ReadAllText($_) })
$expectedSecondIdentity=@(
    '- ` Name `: ` Test乙 `'
    '- `` 实验组 `[A]&<b>`\u000a## 伪造标题 ``: (Not provided)'
    '- ` Student ID `: ` 0008 `'
    '- ` Phone number `: ` PRIVATE-PHONE-TWO `'
) -join "`n"
$firstReports=@($reports | Where-Object { $_.Contains('- Attempt ID: ` '+$first.attempt+' `') })
$secondReports=@($reports | Where-Object { $_.Contains('- Attempt ID: ` '+$second.attempt+' `') })
Require ($reports.Count -eq 2 -and $firstReports.Count -eq 1 -and $secondReports.Count -eq 1) 'Each attempt must have its own readable report'
$firstReport=$firstReports[0]
$secondReport=$secondReports[0]
Require ((Read-ReviewIdentity $firstReport) -ceq $expectedFirstIdentity) 'Incorrect registration values in the first report'
Require ((Read-ReviewIdentity $secondReport) -ceq $expectedSecondIdentity) 'Incorrect registration values or missing optional-field marker in the second report'
Require ($firstReport.Contains('合成作答') -and !$firstReport.Contains('第二份独立答案') -and !$firstReport.Contains('PRIVATE-PHONE-TWO')) 'Unexpected evidence in the first report'
Require ($secondReport.Contains('第二份独立答案') -and !$secondReport.Contains('合成作答') -and !$secondReport.Contains('PRIVATE-PHONE-FIXTURE') -and !$secondReport.Contains('LAB-A')) 'Unexpected evidence in the second report'
$grades=Join-Path $run 'grades.json'
$null=Invoke-Json $teacher 'grades-save' @{Out=$grades}
$null=Invoke-Json $teacher 'grade' @{Directory=$inbox;Key=$key;Grades=$grades;Attempt=$first.attempt;Question='q1';Part='q1.1';Score=8;Comment='人工给分'}
$out=Join-Path $run 'reports'
$null=Invoke-Json $teacher 'export' @{Directory=$inbox;Key=$key;Grades=$grades;Out=$out}
$csv=[IO.File]::ReadAllText((Join-Path $out 'scores.csv'))
Require ($csv.Contains('0007') -and !$csv.Contains('PRIVATE-PHONE-FIXTURE') -and !$csv.Contains('LAB-A')) 'Incorrect privacy settings for scores'
$gradeReports=@(Get-ChildItem $out -Filter '*.html')
Require ($gradeReports.Count -eq 1) 'Report missing'
$gradeHtml=[IO.File]::ReadAllText($gradeReports[0].FullName)
Require ($gradeHtml.Contains('0007') -and !$gradeHtml.Contains('PRIVATE-PHONE-FIXTURE') -and !$gradeHtml.Contains('LAB-A')) 'Incorrect privacy settings for the graded HTML report'
Require ([Net.WebUtility]::HtmlDecode($gradeHtml).Contains($resourceEvidence.changes)) 'HTML omitted the CLI question evidence'
if ($CheckClosedDeadline) {
 $waitWork=Join-Path $preview.work 'closed-deadline'
 $new=Invoke-Json $student 'session' @{Password=$pw;Work=$waitWork;Identity=$attempt.Identity;Actions=@(@{Op='status'})}
 Start-Sleep -Seconds 59
 Start-Sleep -Seconds 3
 $expired=Invoke-Json $student 'session' @{Password=$pw;Work=$waitWork;Identity=$attempt.Identity;Actions=@(@{Op='status'})}
 Require ($expired.submitted -and $expired.deadline -eq $new.deadline) 'Closed time did not expire the attempt'
}
$cleanup=Invoke-Json $teacher 'preview-cleanup' @{Preview=$preview.preview;Work=$previewRoot}
Require ($cleanup.deleted -and !(Test-Path -LiteralPath $preview.directory) -and (Test-Path -LiteralPath $official.zip)) 'Temporary cleanup affected the formal publication or left temporary files'
Write-Output "PASS local CLI release workflow ($run)"
