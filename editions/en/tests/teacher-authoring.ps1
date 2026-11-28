[CmdletBinding()]
param([string]$Distribution)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
if (!$Distribution) { $Distribution = Join-Path $root 'artifacts/portable' }
$teacher = Join-Path $Distribution 'teacher-cli.exe'
$run = Join-Path $root ('artifacts/test-runs/teacher authoring-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run | Out-Null
$utf8 = New-Object System.Text.UTF8Encoding($false)
[Console]::OutputEncoding = $utf8

function Write-Json($path, $value) {
    [IO.File]::WriteAllText($path, ($value | ConvertTo-Json -Depth 60), $utf8)
}

function Invoke-Teacher($command, $request, [int]$ExpectedExit = 0) {
    $requestFile = Join-Path $run 'request.json'
    Write-Json $requestFile $request
    $previousPreference = $ErrorActionPreference
    try {
        $ErrorActionPreference = 'Continue'
        $raw = & $teacher $command --request $requestFile 2>&1
        $exitCode = $LASTEXITCODE
    } finally { $ErrorActionPreference = $previousPreference }
    if ($exitCode -ne $ExpectedExit) { throw "$command exited $exitCode, expected $ExpectedExit. $raw" }
    $reply = ("$raw" | ConvertFrom-Json)
    if ($reply.ok -ne ($ExpectedExit -eq 0)) { throw "$command returned unexpected JSON status. $raw" }
    return $reply.result
}

function Require($condition, $description) { if (!$condition) { throw $description } }

$draft = Join-Path $run 'class.exam.json'
$copy = Join-Path $run 'copy.exam.json'
$inputFile = Join-Path $run 'input.json'
$sceneFile = Join-Path $run 'scene.json'
$machineDraft = Join-Path $run 'machine.exam.json'
$machineFile = Join-Path $Distribution 'examples/machines/lab-node.json'
$null = Invoke-Teacher 'draft-new' @{Out=$machineDraft}
$null = Invoke-Teacher 'question-put' @{Source=$machineDraft;Out=$machineDraft}
$null = Invoke-Teacher 'set-machine' @{Source=$machineDraft;Out=$machineDraft;Machine=$machineFile}
$null = Invoke-Teacher 'set-machine' @{Source=$machineDraft;Out=$machineDraft;Question='Q1';CopyGlobal=$true}
$machine = [IO.File]::ReadAllText($machineFile) | ConvertFrom-Json
$machine.Hostname = 'reconfigured-node'
Write-Json $inputFile $machine
$null = Invoke-Teacher 'set-machine' @{Source=$machineDraft;Out=$machineDraft;Machine=$inputFile}
Write-Json $inputFile @{COURSE_HOME='/course'}
$null = Invoke-Teacher 'set-global-scene' @{Source=$machineDraft;Out=$machineDraft;Env=$inputFile}
$independent = Invoke-Teacher 'trial' @{Source=$machineDraft;Question='Q1';Actions=@(@{Op='scene'})}
$inherited = Invoke-Teacher 'trial' @{Source=$machineDraft;Question='Q2';Actions=@(@{Op='scene'})}
Require ($independent.scene.Machine.Hostname -eq 'training-node' -and $inherited.scene.Machine.Hostname -eq 'reconfigured-node') 'Changing the global machine affected a copied override or missed an inheriting question'
Require ($inherited.scene.Env.COURSE_HOME -eq '/course') 'Global environment did not reach the trial scene'
$null = Invoke-Teacher 'set-machine' @{Source=$machineDraft;Out=$machineDraft;Question='Q1';Reset=$true}
$restored = Invoke-Teacher 'trial' @{Source=$machineDraft;Question='Q1';Actions=@(@{Op='scene'})}
Require ($restored.scene.Machine.Hostname -eq 'reconfigured-node') 'Reset did not restore inherited machine'
$unchanged = Invoke-Teacher 'draft-get' @{Source=$machineDraft}
Write-Json $machineDraft $unchanged
$machineHash = (Get-FileHash -LiteralPath $machineDraft -Algorithm SHA256).Hash
$null = Invoke-Teacher 'draft-get' @{Source=$machineDraft;Out=$machineDraft}
Require ($machineHash -eq (Get-FileHash -LiteralPath $machineDraft -Algorithm SHA256).Hash) 'Reading a draft rewrote its source file'

$initial = Invoke-Teacher 'draft-new' @{Out=$draft}
Require (($initial.Fields.Id -join ',') -eq 'name,id' -and $initial.Questions[0].Parts[0].Points -eq 10) 'GUI draft defaults changed'

Write-Json $inputFile @{Title='CLI exercise';Minutes=45;ShowPoints=$false;NetworkTime=$false;Instructions='Work in each virtual scene.'}
$null = Invoke-Teacher 'draft-set' @{Source=$draft;Out=$draft;Input=$inputFile}
Write-Json $inputFile @{Id='seat';Label='Seat';Required=$true;Report=$true}
$null = Invoke-Teacher 'field-put' @{Source=$draft;Out=$draft;Input=$inputFile}
$null = Invoke-Teacher 'field-move' @{Source=$draft;Out=$draft;Name='SEAT';Index=1}
Require (((Invoke-Teacher 'field-list' @{Source=$draft}).Id -join ',') -eq 'seat,name,id') 'Field insert or reorder failed'
Require ((Invoke-Teacher 'field-get' @{Source=$draft;Name='seat'}).Required) 'Lost required identity field'
$null = Invoke-Teacher 'field-remove' @{Source=$draft;Out=$draft;Name='seat'}
Require (((Invoke-Teacher 'field-list' @{Source=$draft}).Id -join ',') -eq 'name,id') 'Field removal changed the other fields'

Write-Json $inputFile @{Id='Q1';Prompt='Operate in the virtual directory.';Notes='Teacher only';Parts=@(@{Id='1';Points=10;Prompt='Inspect the directory.'})}
$null = Invoke-Teacher 'question-put' @{Source=$draft;Out=$draft;Question='q1';Input=$inputFile}
Write-Json $inputFile @{Id='2';Points=2.5;Prompt='Check file permissions.'}
$null = Invoke-Teacher 'part-put' @{Source=$draft;Out=$draft;Question='Q1';Input=$inputFile}
$null = Invoke-Teacher 'part-copy' @{Source=$draft;Out=$draft;Question='Q1';Part='2';NewId='2-copy'}
$null = Invoke-Teacher 'part-move' @{Source=$draft;Out=$draft;Question='Q1';Part='2-copy';Index=1}
Require (((Invoke-Teacher 'part-list' @{Source=$draft;Question='q1'}).Id -join ',') -eq '2-copy,1,2') 'Part copy or reorder failed'
$null = Invoke-Teacher 'part-remove' @{Source=$draft;Out=$draft;Question='Q1';Part='2-copy'}
Require ((Invoke-Teacher 'part-get' @{Source=$draft;Question='Q1';Part='2'}).Points -eq 2.5) 'Fractional points changed'

$scene = Invoke-Teacher 'scene-get' @{Source=$draft;Question='Q1';Out=$sceneFile}
$scene.Cwd='/work'
$scene.Files | Add-Member -NotePropertyName '/work' -NotePropertyValue @{Dir=$true;Mode='0750'}
$scene.Env | Add-Member -NotePropertyName 'LOCAL_ONLY' -NotePropertyValue 'test'
$scene.Trace = @('setup trace')
Write-Json $sceneFile $scene
$null = Invoke-Teacher 'scene-put' @{Source=$draft;Out=$draft;Question='Q1';Input=$sceneFile}
$local = Invoke-Teacher 'scene-get' @{Source=$draft;Question='Q1'}
Require ($local.Cwd -eq '/work' -and $local.Env.LOCAL_ONLY -eq 'test' -and $local.Trace[0] -eq 'setup trace' -and $local.Files.'/work'.Mode -eq '0750') 'Scene data changed'

# Seed the legacy override list and exercise both rename and copy of an affected question.
$source = Invoke-Teacher 'draft-get' @{Source=$draft}
$source | Add-Member -NotePropertyName 'MachineOverrides' -NotePropertyValue @('q1')
Write-Json $draft $source
$q = Invoke-Teacher 'question-get' @{Source=$draft;Question='Q1'}
$q.Id='work'
Write-Json $inputFile $q
$null = Invoke-Teacher 'question-put' @{Source=$draft;Out=$draft;Question='Q1';Input=$inputFile}
$null = Invoke-Teacher 'question-copy' @{Source=$draft;Out=$draft;Question='WORK';NewId='extra'}
$null = Invoke-Teacher 'question-move' @{Source=$draft;Out=$draft;Question='extra';Index=1}
Require (((Invoke-Teacher 'question-list' @{Source=$draft}).Id -join ',') -eq 'extra,work') 'Question rename, copy or reorder failed'
Require (((Invoke-Teacher 'draft-get' @{Source=$draft}).MachineOverrides -join ',') -eq 'work,extra') 'Question machine override did not follow rename and copy'
$null = Invoke-Teacher 'question-remove' @{Source=$draft;Out=$draft;Question='extra'}
Require (((Invoke-Teacher 'draft-get' @{Source=$draft}).MachineOverrides -join ',') -eq 'work') 'Removing a question left an override'

Write-Json $inputFile @{Output='summary created';FilePath='summary.tsv';FileContent="sample`tcount`nA`t1`n"}
$null = Invoke-Teacher 'template-quick' @{Source=$draft;Out=$draft;Question='work';Name='summarize-class';Input=$inputFile}
$template = Invoke-Teacher 'template-get' @{Source=$draft;Question='work';Name='summarize-class'}
Require ($template.Arguments[0].Default -eq 'summary.tsv' -and $template.Rules[0].Effects[0].Content -like '*count*') 'Quick template file options changed'
$null = Invoke-Teacher 'template-copy' @{Source=$draft;Out=$draft;Question='work';Name='summarize-class';NewId='summarize-copy'}
$null = Invoke-Teacher 'template-move' @{Source=$draft;Out=$draft;Question='work';Name='summarize-copy';Index=1}
Require (((Invoke-Teacher 'template-list' @{Source=$draft;Question='work'}).Name -join ',') -eq 'summarize-copy,summarize-class') 'Template copy or reorder failed'
$null = Invoke-Teacher 'template-remove' @{Source=$draft;Out=$draft;Question='work';Name='summarize-copy'}
Require (@(Invoke-Teacher 'template-list' @{Source=$draft}).Count -eq 0) 'Question-local template leaked into exam scope'
$null = Invoke-Teacher 'template-new' @{Source=$draft;Out=$draft;Name='handout'}
Require ((Invoke-Teacher 'template-get' @{Source=$draft;Name='handout'}).Rules.Count -eq 1) 'New template missing starter rule'

$result = Invoke-Teacher 'trial' @{Source=$draft;Question='work';Command='summarize-class -o changed.tsv'}
Require ($result.exit -eq 0 -and $result.output -match 'summary created' -and $result.scene.Files.'/work/changed.tsv'.Text -like '*count*') 'Quick template simulation did not emit its output'
$current = Invoke-Teacher 'draft-get' @{Source=$draft}
Require ($current.Minutes -eq 45 -and !$current.ShowPoints -and !$current.NetworkTime -and $current.Title -eq 'CLI exercise') 'Exam options changed'
$copied = Invoke-Teacher 'draft-copy' @{Source=$draft;Out=$copy}
Require ($copied.Id -ne $current.Id -and $copied.Title.StartsWith($current.Title) -and $copied.Questions[0].Notes -eq 'Teacher only') 'Draft copy did not preserve teacher data or assign a new ID'
Require ((Invoke-Teacher 'check' @{Source=$copy}).valid) 'Authored draft did not pass release validation'

$before = (Get-FileHash -LiteralPath $draft -Algorithm SHA256).Hash
Write-Json $inputFile @{Minutes=0}
$null = Invoke-Teacher 'draft-set' @{Source=$draft;Out=$draft;Input=$inputFile} 2
$null = Invoke-Teacher 'question-move' @{Source=$draft;Out=$draft;Question='work';Index=0} 2
$null = Invoke-Teacher 'draft-copy' @{Source=$draft;Out=$draft} 2
Require ($before -eq (Get-FileHash -LiteralPath $draft -Algorithm SHA256).Hash) 'A rejected edit modified the draft'
Require (!(Test-Path -LiteralPath ($draft + '.draft-lock'))) 'An in-place edit left an active draft lock'

$opening = Invoke-Teacher 'draft-get' @{Source=$copy}
$openingPath = Join-Path $run 'opening-boundary.json'
$releasePath = Join-Path $run 'opening-release'
$publish = @{Source=$openingPath;Out=$releasePath;Password='opening-fixture-pass'}
$opening.Fields[0].Id = 'a' * 80
$opening.Fields[0].Label = [string][char]0x5165 * 150
Write-Json $openingPath $opening
Require ((Invoke-Teacher 'check' @{Source=$openingPath}).valid) 'Valid boundary-length identity field was rejected'
Require (Test-Path -LiteralPath (Invoke-Teacher 'publish' $publish).zip -PathType Leaf) 'Valid boundary-length identity field could not publish'
$opening.Fields[0].Label += [char]0x5165
Write-Json $openingPath $opening
$null = Invoke-Teacher 'check' @{Source=$openingPath} 1
$null = Invoke-Teacher 'publish' $publish 1
$opening.Fields[0].Label = 'Name'
$opening.Fields[0].Id = 'name'
foreach ($instruction in ([string][char]0x5165 * 22000), ('"' * 33000)) {
    $opening.PreExamInstructions = $instruction
    Write-Json $openingPath $opening
    $null = Invoke-Teacher 'check' @{Source=$openingPath} 1
    $null = Invoke-Teacher 'publish' $publish 1
}
Require (@(Get-ChildItem -LiteralPath $releasePath).Count -eq 1) 'Rejected opening settings left a publication'
Write-Output "Teacher authoring passed: $run"
