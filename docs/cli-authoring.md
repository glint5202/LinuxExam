# 用 CLI 编写教师草稿

`teacher-cli.exe` 与教师工作台读取同一种版本 1 试卷 JSON。草稿中可暂留空白题干、小题或身份字段列表。写好后运行 `check` 查看发布校验结果，再按需要试运行或发布。[CLI 总览](cli.md) · [发布用试卷 Schema](../examples/exam.schema.json)

所有命令接受 UTF-8 JSON 请求，路径按当前工作目录解析。下面的表格省略共同字段。除 `draft-new` 外，每条命令需要 `Source` 指向现有草稿。编辑命令需要 `Out` 指定保存完整草稿的位置，可以和 `Source` 使用同一路径。`Input` 指向另一个 UTF-8 JSON 文件。`get` 可用可选的 `Out` 导出单个对象，`list` 在返回结果中按草稿顺序列出对象。编辑结果为 `{"saved":true}`，`draft-new`、`draft-get` 和 `draft-copy` 返回完整草稿。

单个对象的 `put` 使用完整替换。省略选择标识时，按输入对象的标识新增或原位替换。提供选择标识时，定位现有对象并允许改名。字段、题目和小题标识匹配时忽略大小写，模拟软件命令名称区分大小写。`Index` 从 1 开始，指定移动后的最终位置。

## 草稿和考生字段

| 命令 | 其余参数与行为 |
| --- | --- |
| `draft-new` | 可选 `Out`。创建默认的姓名、学号和含 10 分小题的 `Q1`。 |
| `draft-get` | 可选 `Out`。读取草稿或另存一份同标识的文件。`Out` 与 `Source` 相同则直接返回草稿。 |
| `draft-copy` | 可选 `Out`。创建新试卷标识，标题加 `（副本）`。写出副本时使用独立路径。 |
| `draft-set` | `Out`、`Input`。只修改输入对象里出现的基本选项。 |
| `field-list` | 返回考生字段数组。 |
| `field-get` | `Name` 为字段标识。可选 `Out`。 |
| `field-put` | `Out`、`Input` 指向一个 `Field`。可选 `Name` 定位要替换的字段。 |
| `field-remove` / `field-move` | `Name`、`Out`。移动另需 `Index`。 |

`draft-set` 支持 `Id`、`Title`、`Email`、`Minutes`、`NetworkTime`、`ShowPoints`、`PreExamInstructions` 和 `Instructions`。时长范围为 1–10080 分钟，`NetworkTime` 与 `ShowPoints` 取 JSON 布尔值，其余选项为字符串。

`Field` 示例提供考生界面标签及各用途开关。`Required` 控制必填，`Filename` 控制是否进入附件名，`Match` 用于核对重复答卷的身份，`Report` 控制成绩 CSV 和个人成绩 HTML 的身份摘要是否包含该字段。

```json
{"Id":"seat","Label":"座位号","Required":true,"Filename":false,"Match":false,"Report":true}
```

## 大题、小题和虚拟场景

| 命令 | 其余参数与行为 |
| --- | --- |
| `question-list` | 返回大题数组。 |
| `question-get` | `Question`。可选 `Out`。 |
| `question-put` | `Out`。用 `Input` 提供 `Question` 对象，可选 `Question` 定位要替换的大题。两项均省略时追加默认空白题。 |
| `question-remove` | `Question`、`Out`。 |
| `question-copy` | `Question`、`Out`。可选 `NewId`，默认分配可用的 `Q` 编号。副本排在原题后面并沿用原题的机器覆盖状态。 |
| `question-move` | `Question`、`Index`、`Out`。 |
| `part-list` | `Question`。返回题内小题数组。 |
| `part-get` | `Question`、`Part`。可选 `Out`。 |
| `part-put` | `Question`、`Out`、`Input` 指向一个 `Part`。可选 `Part` 定位要替换的小题。 |
| `part-remove` / `part-move` | `Question`、`Part`、`Out`。移动另需 `Index`。 |
| `part-copy` | `Question`、`Part`、`NewId`、`Out`。副本排在原小题后面。 |
| `scene-get` | `Question`。可选 `Out`。返回该题保存的 `Initial` 场景。 |
| `scene-put` | `Question`、`Out`、`Input` 指向一个 `Scene`，替换该题保存的 `Initial` 场景。 |
| `set-machine` | `Out`，指定 `Machine` JSON 文件、`CopyGlobal=true` 或 `Reset=true` 中的一项。用 `Question` 选择题内机器，省略时配置全卷。复制全局机器需指定 `Question`。 |
| `set-global-scene` | `Out`，并指定 `Files`、`Env` 中的一项或两项。各文件包含对应的完整全局映射，空对象可以清空该映射。 |

大题的 `Prompt` 给学生查看，`Notes` 留给教师，`Bonus` 控制是否为附加题。小题的 `Points` 为非负分值。下面的对象可用作 `question-put` 的 `Input`。编辑已有大题时，可先用 `question-get` 导出，可以随对象保留现有小题、自定义场景及题内模板。

```json
{
  "Id":"Q1",
  "Prompt":"查看虚拟目录并整理结果。",
  "Notes":"核对终端证据。",
  "Bonus":false,
  "Parts":[{"Id":"1","Prompt":"列出当前目录中的隐藏文件。","Points":10}]
}
```

使用 `scene-get` 导出场景后，可以修改 `Cwd`、`ExitCode`、预置终端记录 `Trace`、环境变量 `Env`、虚拟文件树 `Files`、计算资源 `Machine` 及 `Templates`。`Files` 的键是虚拟绝对路径，文件和目录可以写 `Mode` 八进制权限，虚拟归档成员可写在文件的 `Members` 中。全局和本题预置合并后目录树需有 `/` 及 `Cwd`，父目录均应存在。

已设置全卷机器时，可以通过 `set-machine` 的 `Question` 和 `CopyGlobal=true` 把当前全局配置复制到该题。此后调整全卷机器只会影响继承全局配置的大题。指定 `Question` 和 `Reset=true` 可恢复继承，省略题号时 `Reset=true` 清除全卷机器。全卷文件及环境变量用 `set-global-scene` 修改，本题同路径文件或同名变量优先。[场景字段与资源](../examples/exam.schema.json) · [全卷场景和机器命令](cli.md#资源配置)

## 模拟软件模板

以下所有命令都接受可选的 `Question` 来选择题内模板，省略时操作全卷模板。全卷模板可用于每题，题内模板仅在本题使用。

| 命令 | 其余参数与行为 |
| --- | --- |
| `template-list` | 返回所选范围的模板数组。 |
| `template-get` | `Name`。可选 `Out` 导出独立 JSON。 |
| `template-put` | `Out`、`Template` 或 `Input` 指向模板 JSON。可选 `Name` 定位要替换的模板。 |
| `template-new` | `Out`，可选 `Name`（默认 `tool`）。加入含一条默认规则的模板。 |
| `template-quick` | `Out`、`Name`，可选 `Input` 指定快速模板选项。 |
| `template-copy` | `Name`、`Out`，可选 `NewId`（默认原名加 `-copy`）。副本排在原模板后面，别名列表为空。 |
| `template-remove` / `template-move` | `Name`、`Out`。移动另需 `Index`。 |

`template-put` 支持完整模板结构，包括参数和选项、解析错误提示、规则、匹配条件、退出码，以及写文件、创建目录、启动虚拟进程等效果。导入和编辑使用相同的 JSON 格式。[模板编写说明](templates.md) · [模板 Schema](../examples/software-template.schema.json)

`template-quick` 由基本选项自动创建规则。下面的 `Input` 会让命令输出 `已生成统计结果`，并在本题虚拟文件系统写入 `summary.tsv`。执行该命令时可用 `-o` 或 `--output` 改写虚拟输出路径。

```json
{"Output":"已生成统计结果","FilePath":"summary.tsv","FileContent":"sample\tcount\nA\t1\n"}
```

## PowerShell 示例

在发行目录运行以下命令。使用 `-Depth 40` 保留嵌套的题目和模板结构。需要编辑现有对象时，可以用对应的 `get` 命令将对象导出到单独文件。

```powershell
$OutputEncoding = New-Object System.Text.UTF8Encoding($false)
@{Out='./course.exam.json'} | ConvertTo-Json | .\teacher-cli.exe draft-new

@{Title='Linux 实操练习'; Minutes=45; NetworkTime=$false} |
    ConvertTo-Json | Set-Content -Encoding UTF8 .\options.json
@{Source='./course.exam.json'; Input='./options.json'; Out='./course.exam.json'} |
    ConvertTo-Json | .\teacher-cli.exe draft-set

@{Id='Q1'; Prompt='列出当前虚拟目录'; Parts=@(@{Id='1'; Prompt='运行 ls -la'; Points=10})} |
    ConvertTo-Json -Depth 40 | Set-Content -Encoding UTF8 .\question.json
@{Source='./course.exam.json'; Question='Q1'; Input='./question.json'; Out='./course.exam.json'} |
    ConvertTo-Json | .\teacher-cli.exe question-put

@{Source='./course.exam.json'} | ConvertTo-Json | .\teacher-cli.exe check
```
