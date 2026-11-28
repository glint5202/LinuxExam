# 发布、收卷与阅卷

命令通过 `teacher-cli.exe <命令>` 执行，从标准输入接收一个 UTF-8 JSON 对象，也可以用 `--request FILE` 指定请求文件。以下示例的数据均为单次调用的请求。相对路径以当前工作目录为基准。

## 发布试卷

`publish` 需要 `Source`（试卷 JSON）和 `Out`（发布目录）。只生成正式学生 ZIP。教师测试使用 `preview-start` 创建临时学生端，同一份试卷和存档可在 GUI 及 CLI 核验。[临时学生端操作](cli-preview.md)

省略 `Password` 或传入空字符串时，发布自动生成随机开卷口令，返回 `result.password`。提供口令时，至少需要 10 个字符且包含非空白字符。也可以先执行 `password-generate` 单独生成随机口令。程序在 `result.zip` 返回学生包路径，在 `result.key` 和 `result.source` 返回教师私钥与教师用试卷副本的路径。将生成口令的输出保存在仅教师可读的位置。

```json
{"Source":"./course.exam.json","Out":"./发布"}
```

## 导入答卷与查看证据

收卷及阅卷命令使用 `Directory` 指定答卷目录，递归读取其中的 `.examanswer` 文件。可以显式指定 `Key`，省略时使用 `Directory` 下的 `teacher.key`。`import` 返回作答编号、考试编号、交卷原因、实际使用的私钥路径和逐文件提示。批改时以 `result.attempts[].Attempt` 为准。冲突答卷会分配独立复核编号。设置 `IncludeIdentity=true` 时，每份答卷还附有按登记表顺序排列的 `Identity` 数组，列出字段 `Id`、`Label`、`Value`。

```json
{"Directory":"./收卷","Key":"./本场发布/teacher.key"}
```

`evidence` 需要 `Attempt`。加 `Question` 可查看题面、作答和本题的场景变化及操作记录，再加 `Part` 可将题面明细和文本作答限定到该小问。只提供 `Attempt` 时返回完整作答证据，可查看最终虚拟文件、完整时间记录和登记信息。

在 `evidence` 中指定 `Question` 及 `IncludeNotes=true` 可查看教师评分要点。要点来自 `Source` 指定的本场发布副本。省略 `Source` 时读取教师私钥同目录的 `teacher-source.json`，并核对副本的考试和题目编号。

## 保存和继续评分

`grade-list` 列出导入答卷的小问、分值上限、附加题标记、已保存得分和评语。用 `Grades` 加载已有进度，用 `Attempt` 查看单份答卷。可用 `Question` 和 `Part` 缩小范围，指定 `Part` 时也要指定 `Question`。小问尚未录入分数时，`score` 为 `null`，可以已有评语。0 分计入已评小问数。

`grade` 更新一条小问记录，需要 `Grades`、`Attempt`、`Question`、`Part`，并提供 `Score` 或 `Comment`。只提供 `Comment` 会保存评语，并将该小问的得分留空。`grade-clear` 用同样的作答和小问编号清除得分和评语，调用时省略 `Score` 和 `Comment`。教师 GUI 可打开同一份进度文件。

`Grades` 指向已有进度文件。首次评分之前，执行 `grades-save` 并只提供 `Out` 以创建空进度。

```json
{"Out":"./本场.grades.json"}
```

`grades-open` 返回 `result.grades` 和已保存记录数 `result.count`，只写评语的记录也计入该数。`grades-save` 同时提供 `Grades` 和新的 `Out` 时，可逐字节备份已有文件。这两个命令可以在收卷前使用。

`grade-batch` 批量评分或清除评分。每条操作指定 `Part`，也可以指定 `Attempt` 和 `Question`。同一份答卷或同一大题的编号可放在请求顶层作为默认值。得分必须在 0 至对应小问分值之间。程序验证所有记录后才写入。并发操作修改不同小问时会合并，修改同一小问为不同内容时，本次写入整体失败并返回冲突编号。

```json
{
  "Directory": "./收卷",
  "Grades": "./本场.grades.json",
  "Attempt": "从 import 返回的作答编号",
  "Question": "q1",
  "Scores": [
    {"Part":"q1.1","Score":6,"Comment":"已完成指定操作"},
    {"Part":"q1.2","Clear":true}
  ]
}
```

## 导出

- `export` 需要 `Out`，可加 `Grades` 读取人工评分进度。生成成绩汇总 `scores.csv`、个人 HTML 和完整作答证据 `evidence.json`。有分数的小问计入成绩和已评数，只有评语的小问在 HTML 中显示为待评并附评语。若目录中已有成绩、个人 HTML 或作答证据，导出在写入前停止。设置 `NewRun=true` 可在 `Out` 内为本次导出创建独立目录，实际路径见 `result.directory`。
- `export-review` 需要 `Out`，为每份答卷生成 UTF-8 Markdown 文件并返回 `result.files`。默认省略教师评分要点。显式指定 `Source`，或设置 `IncludeNotes=true` 使用教师私钥旁的 `teacher-source.json`，即可附上通过考试及题目编号核对的评分要点。

完整作答证据及可读答卷包含考生登记信息。向外部人员或服务提供前，先核对所需字段与披露范围。
