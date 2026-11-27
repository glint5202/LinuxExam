# 虚拟资源与软件模板

[`examples/demo.json`](../examples/demo.json) 是 UTF-8 编码的独立演示卷。试卷根对象的 `Templates` 数组用于所有题，每题的 `Initial.Templates` 可额外定义本题使用的命令。将 [`examples/templates`](../examples/templates) 中需要的 JSON 对象复制进相应数组，并在题目的 `Initial.Files` 中配置该命令所需的虚拟输入文件。各题的文件和进程状态独立保存。

试卷及软件模板分别提供 [`exam.schema.json`](../examples/exam.schema.json) 和 [`software-template.schema.json`](../examples/software-template.schema.json)。`Version` 与 `SchemaVersion` 当前均为 `1`。打包时还会检查命令和参数重名、占位符、规则顺序，以及虚拟进程的资源用量。试卷模板可用普通文本编辑器维护。

演示卷的身份表单包括姓名、学号和联系电话。如果一场考试只需姓名和学号，可用 [`fields-minimal.json`](../examples/fields-minimal.json) 的数组作为 `Fields`。

## 全局 Linux 设置

教师工作台的“基本信息 → 编辑全局 Linux 配置…”可设置整张试卷的机器资源、预置文件与目录、环境变量。启用全局计算资源后，新增大题自动继承。要让个别题使用不同的 CPU、GPU 或磁盘，在该题“编辑初始场景… → 计算资源”选择“使用本题独立配置”。全局文件以虚拟绝对路径区分，环境变量按名称区分。同路径文件、同名变量取本题设置。试运行、学生考试和教师看到的初始场景使用相同规则。每题作答时写入的文件单独保存。

演示卷的各题都可执行 `cat /course/README.txt` 或 `echo "$COURSE_DIR"` 查看全局预置。第二大题使用独立的 GPU 机器。在 JSON 中，`GlobalMachine` 为可选的机器配置，`MachineOverrides` 列出采用本题 `Initial.Machine` 的题号，`GlobalFiles` 和 `GlobalEnv` 保存全局预置。

## 声明软件行为

需要模拟一个简单命令时，在“模拟软件模板”选择“快速新增命令…”，填写命令名和终端输出。如果需要生成文件，再填虚拟路径和文件内容。学生可用 `-o` 或 `--output` 更改写入路径，父目录须存在。需要按参数或输入文件决定运行结果时，再用“编辑…”补充规则。

| 字段 | 写法和行为 |
| --- | --- |
| `Name`、`Aliases` | 命令名和可选别名，区分大小写。命令名、别名和内置命令不能重名。 |
| `Arguments` | 参数由唯一 `Id` 标识。`Kind` 支持 `positional`、`option`、`switch`，省略时为 `positional`。按声明顺序读取位置参数。 |
| `Flags` | `option` 与 `switch` 的等价写法，例如 `["-o", "--output"]` 中的两个选项。赋值选项支持 `--output FILE` 与 `--output=FILE`。同一选项重复时取最后一个值。`--` 之后的词按位置参数处理。 |
| `Required`、`Default`、`Choices` | `Required` 要求显式给出参数。可选参数可配置默认值和合法值。开关的占位符值为 `true` 或 `false`。未提供默认值的可选位置参数或赋值选项展开为空字符串。 |
| `Help`、`Version` | 配置 `Help` 后，单独传入 `-h` 或 `--help` 显示帮助。配置 `Version` 后，单独传入 `--version` 显示版本。 |
| `UsageError` | 参数无效时追加到错误信息，退出状态为 `2`。 |
| `Rules` | 从上到下执行首条匹配规则。`When` 中的条件需要同时成立。无条件规则放在最后，省略 `When` 或写空数组。 |
| `NoMatchError`、`NoMatchExitCode` | 所有规则都未匹配时的错误消息与退出状态，状态默认为 `1`。 |

规则的 `Output` 写入标准输出，`Error` 写入标准错误，`ExitCode` 默认为 `0`。需要换行时在字符串中写 `\n`。`{{参数Id}}`、`{{cwd}}` 和 `{{host}}` 可用于输出、条件、无匹配错误和副作用字段。`cwd` 为当前虚拟目录，`host` 为虚拟主机名。参数占位符只做一次文本替换。

在模板编辑器勾选“启用 basename、html 占位符过滤”，或设置 `EnablePlaceholderFilters: true`，即可按输入文件名生成输出。随包 FastQC 已启用此项。`{{input|basename:.fastq.gz,.fq.gz,.fastq,.fq}}` 取虚拟输入路径的文件名并去掉匹配的后缀，例如 `raw/S1.fastq.gz` 得到 `S1`。将输入名写入虚拟 HTML 正文时可用 `{{input|html}}` 转义。

### 条件

| `Kind` | `Value` 和 `Expected` |
| --- | --- |
| `equals` | 比较展开后的 `Value` 与 `Expected`，区分大小写。 |
| `present` | `Value` 写参数 ID，例如 `check`。只有调用时显式提供参数才成立。 |
| `path-exists`、`file-exists`、`directory-exists` | `Value` 为虚拟路径。相对路径从当前虚拟目录计算。 |
| `file-readable` | 检查虚拟文件存在且当前模拟用户有读取权限。 |
| `gpu-exists` | `Value` 为 `nvidia-smi` 所列物理 GPU 编号。 |
| `gpu-visible` | `Value` 为当前 CUDA 进程的逻辑 GPU 编号，按 `CUDA_VISIBLE_DEVICES` 选择并重新编号。 |

下面的缺失文件规则用 `Negate: true` 反转存在性检查。

```json
{
  "When": [{"Kind": "file-exists", "Value": "{{input}}", "Negate": true}],
  "Error": "input missing: {{input}}\n",
  "ExitCode": 1
}
```

### 虚拟文件与进程

- `mkdir` 根据 `Path` 创建一级目录，父目录须存在。同名目录已存在时继续执行后续效果。
- `write-file` 根据 `Path` 和 `Content` 创建或覆盖虚拟文件，父目录须存在。
- `start-process` 根据 `Process` 创建一条进程记录。`Pid: 0` 选择当前最大 PID 加一。给定 `GpuIndex` 时使用该物理 GPU。给定效果字段 `VisibleGpuIndex` 时根据 CUDA 逻辑编号和环境变量选择物理 GPU，此时在 `Process` 中省略 `GpuIndex`。

`Effects` 按数组顺序执行。仅退出状态为 `0` 的规则可以配置效果。一项效果出错时，本次规则的效果全部撤销，返回状态 `1`。文件和进程均保存在当前题的虚拟场景内。

随包提供一个 [FastQC 教学模板](../examples/templates/fastqc.json)。演示卷第三题预置 `S1.fastq.gz`、`S2.fastq.gz` 和 `S3.fastq.gz`。创建输出目录后，每次运行 `fastqc -o qc 样本文件` 都会在虚拟目录中生成该样本自己的 HTML 报告，可从交卷文件核对报告名及内容。报告内容为教学模拟。教师仍可自行编写或导入其他命令模板。

## 每题配置资源

复制 [`machines/lab-node.json`](../examples/machines/lab-node.json) 对象至该题的 `Initial.Machine`。省略 `Machine` 时使用含一块根磁盘的默认 CPU 场景。演示卷第 2 题采用两块磁盘、两张 GPU 和四个进程。

- `Sockets`、`CoresPerSocket`、`ThreadsPerCore` 决定 `lscpu` 和 `nproc` 的逻辑 CPU 数。`CpuSystemPercent` 与 `CpuWaitPercent` 配置 `top` 汇总，`CpuUserPercent` 可指定固定值，省略时从可见进程的 CPU 使用率计算用户态百分比。空闲率为扣除用户态、系统态和等待后的比例。
- `MemoryMiB` 与 `MemoryUsedMiB` 是总内存与已用内存。已用内存包含 `Processes` 的内存。磁盘配置使用 MiB，例如 `8388608` 表示 8 TiB。`df` 和 `lsblk` 查看容量与挂载点，`du` 按当前虚拟文件的大小统计目录。
- `DriverCudaVersion` 显示在 `nvidia-smi` 面板，`ToolkitCudaVersion` 由 `nvcc --version` 显示。每块 GPU 的已用显存等于 `ReservedMiB` 加该 GPU 上各进程的 `GpuMemoryMiB`。
- `ps aux`、`ps -ef` 与 `top` 查看进程。`top` 和 `nvidia-smi -l 1` 进入交互刷新界面，可按 `q` 或 `Ctrl+C` 退出。`top -b -n 2` 输出两帧并回到提示符。`nvidia-smi` 支持 `-L`、`-i`、`--query-gpu` 或 `--query-compute-apps` 配合 `--format=csv`。
- `kill PID` 和 `kill -9 PID` 移除允许停止的虚拟进程并归还该进程的内存和显存。`Killable: false` 可配置拒绝停止的进程。驱动保留显存在用户进程结束后仍占用。
- `export CUDA_VISIBLE_DEVICES=1` 或命令前加 `CUDA_VISIBLE_DEVICES=1`，均可让使用 `VisibleGpuIndex` 的命令将逻辑 GPU `0` 映射到物理 GPU `1`。`nvidia-smi` 显示物理设备列表，可用 `-i 1` 查看指定设备。可见设备顺序支持逗号分隔的物理编号或 UUID；空值和 `-1` 隐藏所有设备。
