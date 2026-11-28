# 教师试考与学生端预演

所有命令沿用 [CLI 请求格式](cli.md)。教师试考在场景副本中运行模拟终端。临时学生 CLI 用于验证登记、开考、续答和交卷。临时学生 GUI 和正式学生端运行同一个图形程序。

## 题目和软件模板试考

`trial` 接受 `Source` 和可选的 `Question`。省略题号使用第一题。传统单命令请求 `{"Source":"course.json","Question":"q1","Command":"pwd"}` 在全新场景执行，返回 `output`、`exit` 和 `scene`。试考读取选中题目的有效场景，包括继承的全局文件、环境变量和机器配置。题目场景可运行时，其余草稿内容可以继续编辑。

`template-trial` 另需 `Name`。提供 `Question` 时，按名称先在该题内查找模板，再查试卷级模板，并使用该题的有效场景。省略 `Question` 时，在空白场景试运行试卷级模板。试考中加载所选模板，并保留模拟终端的内置命令。省略 `Command`、`Actions` 和 `Work` 时执行该模板的 `--help`。

用 `Actions` 按顺序操作同一个场景。每项返回 `op`、`output`、模拟 `exit`、`cwd` 和 `mode`，最终状态在 `scene`。单次 `Command` 和 `Actions` 二选一。

| `Op` | 操作 |
| --- | --- |
| `command` | 执行 `Value` 中的模拟命令。交互程序开启期间用 `keys`。 |
| `keys` | 输入 `Value` 中的字符或 `<Esc>`、`<Enter>`、`<Ctrl+C>` 等按键。 |
| `view` | 查看当前 Vim 或动态监视程序的画面。 |
| `files` | 查看虚拟路径与文件状态。 |
| `scene` | 获取此刻的完整场景快照。 |
| `status` | 读取当前工作目录、交互模式和退出码。 |
| `reset` | 立即恢复当前试考的初始场景，后续操作从该场景继续。 |

可选的 `Work` 是教师试考状态 JSON 的文件路径。下次调用使用相同的 `Source`、题目、模板和 `Work` 即可恢复，包括当前目录、虚拟文件和交互程序。请求成功后更新状态。交换 JSON 对象键的顺序不影响恢复。试卷路径或试考初始场景发生变化时，指定新 `Work` 或用 `Reset=true` 重建原有试考状态。状态文件及同名 `.lock` 文件供教师本机使用。用旧版创建的试考进度升级时，应先用创建进度时的草稿完成一次恢复，再调整对象键顺序。

在试卷的 `q1` 中打开 Vim 并输入内容。下一次调用保存文件、退出并读取文件列表。

```powershell
@{ Source='./course.json'; Question='q1'; Work='./trial.json'; Actions=@(
    @{ Op='command'; Value='vim check.txt' }, @{ Op='keys'; Value='ihello' }
) } | ConvertTo-Json -Depth 8 | .\teacher-cli.exe trial

@{ Source='./course.json'; Question='q1'; Work='./trial.json'; Actions=@(
    @{ Op='keys'; Value='<Esc>:wq<Enter>' }, @{ Op='files' }
) } | ConvertTo-Json -Depth 8 | .\teacher-cli.exe trial
```

## 完整测试临时学生端

教师工作台打开「临时学生端」管理窗口，或用 `teacher-cli.exe preview-start` 从当前试卷创建。每次创建都会生成一份新加密试卷、独立教师私钥和开考口令。临时目录内包含实际的 `student.exe` 和 `student-cli.exe`。两者默认打开同一份试卷和作答进度。关闭一个入口后，可在另一入口用相同身份和口令继续，截止时间保持不变。

| 教师命令 | 请求与用途 |
| --- | --- |
| `preview-start` | `Source` 必填。可传入开考 `Password`，省略时自动生成。返回 `preview` 标识、`password`、`opening`（考前说明和登记字段）、`student`、`studentCli`、`package`、`work`、`teacherKey` 和 `teacherSource` 等实际路径。同时省略 `Identity` 和 `Actions` 只创建预演。要开始作答，须同时传入合成考生的 `Identity` 和 `Actions`。仅需开始计时时可传空数组 `"Actions":[]`。 |
| `preview-list` | 列出当前工作区内由教师 GUI 或 CLI 创建的临时学生端。可在教师端重启后继续使用。 |
| `preview-info` | `Preview` 指定实例。用于重新获取路径。主动设置 `IncludePassword=true` 时，可由创建它的 Windows 用户取回本次口令。 |
| `preview-run` | `Preview`、`Password`、`Identity` 和 `Actions`。支持同一份作答的开考、续答及交卷，还可用 `scene` 查看虚拟场景、用 `focus`、`blur` 和 `checkpoint` 模拟窗口焦点事件及检查保存。 |
| `preview-import` | `Preview` 指定实例，可加 `IncludeIdentity=true`。用该实例的临时教师私钥递归导入测试答卷。返回批改和导出所需的路径和作答编号。首次使用 `grades` 路径前可用 `grades-save` 创建进度。图形工作台的导入操作进入普通批改页。 |
| `preview-cleanup` | 用 `Preview` 清理单个实例，用 `All=true` 清空当前工作区的临时学生端。正在使用的实例会保留，关闭学生窗口或结束命令行会话后可再次清理。 |

在图形工作台中选中一个实例，点「导入测试答卷并批改」即可试评分和导出。点「清理所选临时端…」只删除这一份；也可选择清理整个工作区。

默认工作区是解压后的教师程序目录下的 `LinuxExam-TeacherPreview`。各 `preview-*` 请求都可传相同的 `Work` 来更换这个目录的父目录。清理会删除实例内的程序、口令文件、试卷、临时私钥、作答存档、加密答卷、评分和导出。主动另存到工作区之外的报告由教师自行管理。发布给考生时使用 `publish`，它生成独立的正式 ZIP、教师用卷和正式私钥。

### 开考、续答和交卷

`student-cli.exe environment` 返回离线环境报告，`student-cli.exe selfcheck` 还会返回考前说明和登记字段。设置 `ProbeTime=true` 可在自检时测试网络时间。自检和环境检查可在开考前执行。第一次调用 `session` 使用开考 `Password` 和按 `fields` 填写的 `Identity`，建立作答并开始计时。后续调用沿用同一口令和身份，传入要执行的操作数组 `Actions`。

| 动作 | 核验内容 |
| --- | --- |
| `paper`、`select` | 查看解锁后的题面、分值显示和考试说明，按 Question 选择大题。 |
| `text`、`answers` | 按 Part 保存简答，读取当前大题各小问已保存的文字。 |
| `command`、`keys`、`view` | 执行 Value 中的模拟命令，向 Vim 或 top 送键，查看交互画面。 |
| `complete`、`history` | 补全 Value 中的命令行或读取当前大题的命令历史。 |
| `status`、`submit` | 查看剩余时间、截止时间及封卷状态，测试提前或到期交卷，并取得加密附件路径。 |

一次调用结束时保存并退出，截止时间继续生效。提交后可从响应的 `answerPath` 获取 `.examanswer` 路径。学生 CLI 默认与 GUI 共用作答目录。若要在同一个临时端生成多名测试考生，可在每次请求中将学生 `Work` 指向该临时端 `data` 内的不同子目录。

### 从临时学生端到教师判卷

以下示例在教师发行目录运行。先在演示卷第 3 题为三个虚拟 FASTQ 输入逐一运行 FastQC 模板并保存简答，再通过一次新调用续答、查看报告文件并交卷。实际姓名、学号等字段按 `$p.opening.fields` 确定。提交前也可以在 `$p.student` 对应的 GUI 中继续同一份作答。

```powershell
$OutputEncoding = [Text.UTF8Encoding]::new($false)
[Console]::OutputEncoding = $OutputEncoding
function Invoke-Exam($exe, $command, $request) {
    $reply = $request | ConvertTo-Json -Depth 40 -Compress | & $exe $command
    if ($LASTEXITCODE -ne 0) { throw "执行失败 $command ($LASTEXITCODE)" }
    ($reply | ConvertFrom-Json).result
}

$teacher = (Resolve-Path .\teacher-cli.exe).Path
$p = Invoke-Exam $teacher preview-start @{ Source='./examples/demo.json' }
$registration = @{ name='测试考生'; student_id='TEST-01'; phone='TEST' }
$session = @{ Password=$p.password; Identity=$registration }
$writeScript = @'
cat > batch_qc.sh <<'SCRIPT'
mkdir -p qc
for f in S1.fastq.gz S2.fastq.gz S3.fastq.gz; do
    fastqc -o qc "$f"
done
SCRIPT
'@
$start = Invoke-Exam $p.studentCli session ($session + @{ Actions=@(
    @{Op='paper'}, @{Op='select'; Question='q3'},
    @{Op='command'; Value=$writeScript}, @{Op='command'; Value='bash batch_qc.sh'},
    @{Op='text'; Part='q3.2'; Value='报告保存在 qc 目录'}
) })
$receipt = Invoke-Exam $p.studentCli session ($session + @{ Actions=@(
    @{Op='answers'}, @{Op='command'; Value='ls qc'}, @{Op='status'}, @{Op='submit'}
) })
$receipt.answerPath
$inbox = Invoke-Exam $teacher preview-import @{ Preview=$p.preview; IncludeIdentity=$true }
$null = Invoke-Exam $teacher grades-save @{ Out=$inbox.grades }
$null = Invoke-Exam $teacher grade @{
    Directory=$inbox.directory; Key=$inbox.key; Grades=$inbox.grades
    Attempt=$inbox.attempt; Question='q3'; Part='q3.2'; Comment='已查看 QC 报告'
}
$review = Invoke-Exam $teacher export-review @{
    Directory=$inbox.directory; Key=$inbox.key; Out=(Join-Path $p.directory 'reports')
}
$review.files
```

阅卷完毕，`@{Preview=$p.preview} | ConvertTo-Json | & $teacher preview-cleanup` 删除该临时实例。再次发布正式包时会生成新的正式教师私钥。

### 临时学生 CLI 写盘失败

遇到持续写盘失败，CLI 以非零状态退出。标准错误 JSON 的 `persistence.completedActions` 给出本批已完成的操作数，`actionIndex` 从 1 开始。对当前操作，`operationApplied` 表示已经在内存中执行，`operationPersisted` 表示结果已经持久化。封卷阶段可结合 `stage` 和 `answerSealed` 判断附件交付进度。

恢复写入后，用同一试卷、身份、口令与工作目录读取 `status`、`history`、`answers` 或 `view` 核对进度，再发送剩余操作。对已封存的作答再次执行 `submit` 可取得附件。进程退出会丢失仅存于内存的更改，直接重放整批请求会重复已保存的命令。
