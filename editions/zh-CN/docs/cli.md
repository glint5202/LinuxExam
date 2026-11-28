# CLI 与验证接口

发行包根目录的 teacher-cli.exe 及临时学生端中的 student-cli.exe 为控制台程序。无参数或 --help 列出命令，--version 显示版本。除帮助和版本外，每次调用接受一个 UTF-8 JSON 对象，可以通过标准输入或 `--request FILE` 传入。相对路径按调用进程的工作目录解析。成功在 stdout 返回 `{"ok":true,"result":...}`；失败在 stderr 返回结构化错误。退出码 0 为成功、2 为输入参数错误、1 为其他失败。模拟 Shell 中的软件退出状态单独保存在业务输出及作答记录中。

## 教师 CLI · 无界面工作台

从解压的教师包目录执行以下命令即可发现全部接口。帮助、命令目录和手册都在发行包内，可离线使用。旧版单条命令和 UTF-8 JSON 的调用方式继续可用。

```powershell
.\teacher-cli.exe --help
.\teacher-cli.exe help question-put
.\teacher-cli.exe publish --help
```

单条帮助的 `result.request` 给出字段签名，方括号表示可选，竖线表示择一。`result.example` 是请求对象，示例中的作答编号、预演编号、文件路径和口令需换成本次运行的实际值。程序执行命令时从 stdin 或 `--request` 读取业务参数；帮助和版本查询可以直接运行。所有接口签名与示例也在[完整命令目录](../examples/teacher-commands.json)中。

| 工作台操作 | 无界面入口 | 详解 |
| --- | --- | --- |
| 新建、打开、另存、复制草稿，打开示例，编辑基本设置 | `draft-new/get/copy/set`、`demo`。把完整草稿作为 Source 传给 `draft-get` 并指定 Out 可另存。 | [草稿及内容编辑](cli-authoring.md) |
| 管理考生字段、题目、小问、教师私有备注与附加题 | `field-*`、`question-*`、`part-*`。以 ID 选择，Index 指定顺序。 | [草稿及内容编辑](cli-authoring.md) |
| 配置共用或本题的 CPU、内存、GPU、磁盘、文件目录、环境变量及虚拟进程 | `set-machine`、`set-global-scene`、`scene-get/put`。可读回场景并在 `trial` 检查实际命令输出。 | [资源配置](#资源配置) |
| 快速创建命令，编辑参数、别名、条件及文件或进程效果，导入导出模板 | `template-*`，支持全卷和大题作用域。 | [草稿及内容编辑](cli-authoring.md) · [软件模板](templates.md) |
| 在同一终端连续试运行，查看文件、更换题目或重置；单独测试软件模板 | `trial`、`template-trial`，一次可发多步 Actions，跨调用可指定 Work。 | [试运行与预演](cli-preview.md) |
| 学生视角的考前说明、登录、题面、模拟答题、恢复、交卷、导入验证结果、清理预演 | `preview-start/list/info/run/import/cleanup`，与图形工作台操作同一临时学生端。 | [试运行与预演](cli-preview.md) |
| 检查并发布正式学生包、生成口令、取回发布路径 | `check`、`password-generate`、`publish`。 | [发布与批改](cli-workflow.md) |
| 批量收卷、查导入异常、切换考生、查看各题文件与命令、时间及阅卷备注 | `import`、`evidence`、`grade-list`。用 import 返回的 Attempt 指定考生，设置 `IncludeIdentity=true` 可同时查看每个编号对应的考生登记信息，切换时换用另一编号。 | [发布与批改](cli-workflow.md) |
| 打开或保存评分进度，打分和写评语、清除分数、批量录分、导出成绩或 AI 可读答卷 | `grade-list/grade/grade-clear/grade-batch`、`export`、`export-review`。用 Grades 指向同一份评分文件即可接续，也可使用 `grades-open`、`grades-save` 单独打开、新建或备份进度。 | [发布与批改](cli-workflow.md) |

### 资源配置

`set-machine` 的 Source 和 Out 指向草稿，使用 Machine 指定机器 JSON（格式见 [lab-node 示例](../examples/machines/lab-node.json)）。省略 Question 设置共用机器；提供 Question 仅编辑该题。已启用全局机器时传 `Question` 和 `CopyGlobal=true`，会将当前全局机器复制为本题的独立配置。`Reset=true` 移除指定题的覆盖；没有 Question 时清除全局机器。Machine、CopyGlobal 和 Reset 择一。

`set-global-scene` 的 Files、Env 分别指向 JSON 文件，可单独更新。Files 是虚拟绝对路径到 Node 的映射；Env 是变量名到字符串的映射，例 `{"COURSE_DIR":"/course"}`。提供空对象可清空对应配置。局部场景对象支持同名覆盖。[试卷 Schema](../examples/exam.schema.json) · [模板和硬件 Schema](../examples/software-template.schema.json)

### 从示例到正式发布

以下代码在 Windows PowerShell 5.1 或 PowerShell 7 的教师包目录运行。JSON 通过标准输入传给程序。调用方应检查进程退出码；虚拟命令的退出码在业务结果中。

```powershell
$OutputEncoding = [Text.UTF8Encoding]::new($false)
[Console]::OutputEncoding = $OutputEncoding
function Invoke-Teacher($Command, $Request) {
    $reply = $Request | ConvertTo-Json -Depth 80 -Compress | .\teacher-cli.exe $Command
    if ($LASTEXITCODE -ne 0) { throw "教师 CLI 执行失败 ($LASTEXITCODE) $Command" }
    ($reply | ConvertFrom-Json).result
}

$null = Invoke-Teacher demo @{Out='course.json'}
$edit = @{Title='Linux 文件操作考试'; Minutes=45; PreExamInstructions='请先核对学号。'}
[IO.File]::WriteAllText((Join-Path $PWD 'settings.json'), ($edit | ConvertTo-Json), $OutputEncoding)
$null = Invoke-Teacher draft-set @{Source='course.json'; Input='settings.json'; Out='course.json'}
$null = Invoke-Teacher check @{Source='course.json'}
$trial = Invoke-Teacher trial @{Source='course.json'; Question='q1'; Command='df -h'}
if ($trial.exit -ne 0) { throw $trial.output }
$release = Invoke-Teacher publish @{Source='course.json'; Out='published'}
$release.zip
```

`$release.password` 是此次自动生成的开考口令，`$release.key` 是教师私钥路径。教师保留私钥，学生只接收 ZIP 和教师在开考时发放的口令。收卷后把附件放入同一目录，执行下列命令可直接得到逐人 Markdown。

```powershell
$answers = Invoke-Teacher import @{Directory='inbox'; Key=$release.key}
$review = Invoke-Teacher export-review @{Directory='inbox'; Key=$release.key; Out='readable'}
$review.files
```

Markdown 含本场收集的全部身份信息和作答内容，交给外部 AI 前请核对披露范围。批改进度和教师备注的读取与保存见[发布与批改](cli-workflow.md)。

## 学生 CLI

临时学生端的 `student-cli.exe environment` 返回离线检测结果。即使试卷文件缺少或校验失败，仍可按 `result.Checks` 提取各项问题、原因和建议。进程成功完成检测后，自动化脚本应读取 `result.Ready` 判断环境是否就绪。

在临时学生端目录中运行 `student-cli.exe selfcheck`，检查格式与校验和、目录可写和计时环境。可通过 JSON 请求设置 `ProbeTime=true` 进行一次联网校时检查。自检不生成作答。图形可用性需启动 student.exe 实际核对。

`student-cli.exe session` 接受 Password、Identity 和 Actions。每次开考、恢复或查阅已封存状态都需提供原身份和口令。程序使用同目录的 exam.package，默认与学生 GUI 共用 data 中的作答。若要试做多份，可为 Work 指定 data 内不同子目录。可在每项操作上指定 Question、Part，省略时取当前大题及第一小问。见[所有学生动作与完整示例](cli-preview.md)。keys 支持普通字符和 `<Esc>`、`<Enter>` 等交互按键。一次调用结束会保存并关闭会话，个人截止时间继续流逝。

```json
{
  "Identity": {"name":"演示学生","student_id":"0007","phone":"TEST-PHONE"},
  "Actions": [
    {"Op":"command","Question":"q1","Part":"q1.1","Value":"mkdir review"},
    {"Op":"command","Value":"ls -la"},
    {"Op":"text","Value":"已创建 review 目录"},
    {"Op":"status"},
    {"Op":"submit"}
  ]
}
```

调用时在内存中向对象添加本次临时学生端的 Password。正式学生包只分发图形程序。源码目录的 tests/end-to-end.ps1 可作为 AI 自动化参考，完整覆盖新建模拟软件、试考、收卷和人工评分。

完整请求字段见 [CLI 请求 Schema](../examples/cli-request.schema.json)。各操作的必需字段以本页命令表为准。

Windows PowerShell 5.1 的某些管道会将中文输入转为 ASCII 问号。中文请求可用 UTF-8 保存后通过 --request 传入；自动化通过标准输入发送敏感字段时，按 tests/end-to-end.ps1 的 Invoke-Json 直接写入 UTF-8 字节。
