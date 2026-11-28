# LinuxExam

LinuxExam 是一款 Windows 便携式 Linux 实操考试工具。教师配置试题和虚拟环境，学生在模拟终端操作并提交加密答卷，教师在本地查看命令、文件变化和文字答案并评分。

LinuxExam is a portable Windows application for practical Linux exams. Teachers prepare questions and simulated environments. Students work in a terminal and submit encrypted answers. Teachers review terminal history, virtual files and written responses locally.

## 下载与使用 · Download and run

教师从 GitHub Releases 选择对应语言的教师包，完整解压到可写目录，运行 `teacher.exe`。学生从任课教师处领取本场考试生成的学生 ZIP 和开考口令。教师保管本场的 `teacher.key` 和 `teacher-source.json`。[下载 / Downloads](https://github.com/glint5202/LinuxExam/releases)

Choose the teacher ZIP for your language under Releases. Extract the entire archive to a writable folder and launch `teacher.exe`. Students receive the exam-specific student ZIP and password from their teacher. Keep the matching private key and teacher copy for grading.

| Edition | Teacher ZIP (1.0.0) | Guides |
| --- | --- | --- |
| 中文 | `LinuxExam-Teacher-Windows-x64-1.0.0.zip` | [教师手册](editions/zh-CN/docs/teacher-guide.md) · [学生手册](editions/zh-CN/docs/student-guide.md) · [命令行](editions/zh-CN/docs/cli.md) |
| English | `LinuxExam-Teacher-Windows-x64-EN-1.0.0.zip` | [Teacher guide](editions/en/docs/teacher-guide.md) · [Student guide](editions/en/docs/student-guide.md) · [CLI reference](editions/en/docs/cli.md) |

两种版本均支持中英文试题和答案。系统目标为 Windows 10/11 x64 与 .NET Framework 4.8 或更高的 4.x 版本。实机验收环境为 Windows 11 x64。两种版本的交叉测试覆盖了续答、交卷和教师解密回读。[版本说明](RELEASE_NOTES.md) · [当前已知问题](KNOWN-ISSUES.md)

Both editions accept English and Chinese exam content. They target Windows 10/11 x64 with .NET Framework 4.8 or a later 4.x version. Workstation testing used Windows 11 x64 and included cross-edition resume, submission and grading. [Release notes](RELEASE_NOTES.md) · [Known issues](KNOWN-ISSUES.md)

## 源码与构建 · Source and build

每个语言目录都是完整源码，含示例、测试与打包脚本。在 Windows PowerShell 中从仓库根目录运行以下命令可构建并测试英文版。构建中文版时，将首行目录换为 `editions/zh-CN`。

Each edition contains its own source, examples, tests and packaging script. Run the following from the repository root for English, or choose `editions/zh-CN` for Chinese.

```powershell
Set-Location editions/en
.\build.ps1
.\test.ps1
.\tools\package.ps1
```

构建结果位于该语言目录的 `artifacts/portable`，ZIP 位于 `artifacts/release`。Builds write the portable application to `artifacts/portable` and the archives to `artifacts/release` under the selected edition. [中文项目说明](editions/zh-CN/README.md) · [English project guide](editions/en/README.md)

## 作者的话 · Author’s note

**关于 AI：** 除了这段作者的话，这个仓库里的其他内容都是 AI 制作的。就连这段话，也是 AI 主动帮我润色的。

**On AI:** Apart from this author’s note, everything in this repository was made by AI. Even this note was polished by AI on its own initiative.

[为什么做这个项目](editions/zh-CN/README.md#为什么做这个项目)

## 许可 · License

[MIT License](LICENSE) · [中文第三方说明](editions/zh-CN/THIRD-PARTY-NOTICES.md) · [Third-party notices](editions/en/THIRD-PARTY-NOTICES.md)
