# LinuxExam

LinuxExam 是一款 Windows 便携式 Linux 实操考试工具。教师配置试题和虚拟环境，学生在模拟终端操作并提交加密答卷，教师在本地查看命令、文件变化和文字答案并评分。

LinuxExam is a portable Windows application for practical Linux exams. Teachers prepare questions and simulated environments. Students work in a terminal and submit encrypted answers. Teachers review terminal history, virtual files and written responses locally.

## 下载与使用 · Download and run

教师从 GitHub Releases 选择对应语言的教师包，完整解压到可写目录，运行 `teacher.exe`。学生从任课教师处领取本场考试生成的学生 ZIP 和开考口令。教师保管本场的 `teacher.key` 和 `teacher-source.json`。[下载 / Downloads](https://github.com/glint5202/LinuxExam/releases/tag/v1.0.0-bilingual)

Choose the teacher ZIP for your language under Releases. Extract the entire archive to a writable folder and launch `teacher.exe`. Students receive the exam-specific student ZIP and password from their teacher. Keep the matching private key and teacher copy for grading.

| Edition | Teacher ZIP (1.0.0) | Guides |
| --- | --- | --- |
| 中文 | [LinuxExam-Teacher-Windows-x64-1.0.0.zip](https://github.com/glint5202/LinuxExam/releases/download/v1.0.0-bilingual/LinuxExam-Teacher-Windows-x64-1.0.0.zip) | [教师手册](editions/zh-CN/docs/teacher-guide.md) · [学生手册](editions/zh-CN/docs/student-guide.md) · [命令行](editions/zh-CN/docs/cli.md) |
| English | [LinuxExam-Teacher-Windows-x64-EN-1.0.0.zip](https://github.com/glint5202/LinuxExam/releases/download/v1.0.0-bilingual/LinuxExam-Teacher-Windows-x64-EN-1.0.0.zip) | [Teacher guide](editions/en/docs/teacher-guide.md) · [Student guide](editions/en/docs/student-guide.md) · [CLI reference](editions/en/docs/cli.md) |

两种版本均支持中英文试题和答案。系统目标为 Windows 10/11 x64 与 .NET Framework 4.8 或更高的 4.x 版本。实机验收环境为 Windows 11 x64。两种版本的交叉测试覆盖了续答、交卷和教师解密回读。[版本说明](RELEASE_NOTES.md) · [当前已知问题](KNOWN-ISSUES.md)

Both editions accept English and Chinese exam content. They target Windows 10/11 x64 with .NET Framework 4.8 or a later 4.x version. Workstation testing used Windows 11 x64 and included cross-edition resume, submission and grading. [Release notes](RELEASE_NOTES.md) · [Known issues](KNOWN-ISSUES.md)

## 源码与构建 · Source and build

每个语言目录都是完整源码，含示例、测试与打包脚本。请将源码放在较短的可写路径下，过深的测试目录可能导致学生端无法写入答卷。从仓库根目录打开 PowerShell，运行以下命令可构建并测试英文版。构建中文版时，将首行目录换为 `editions/zh-CN`。

Each edition contains its own source, examples, tests and packaging script. Use a short, writable checkout path so the student application can create submission files during testing. Run the following from the repository root for English, or choose `editions/zh-CN` for Chinese.

```powershell
Set-Location editions/en
.\build.ps1
.\test.ps1
.\tools\package.ps1
```

构建结果位于该语言目录的 `artifacts/portable`，ZIP 位于 `artifacts/release`。Builds write the portable application to `artifacts/portable` and the archives to `artifacts/release` under the selected edition. [中文项目说明](editions/zh-CN/README.md) · [English project guide](editions/en/README.md)

## 作者的话 · Author’s note

我是做生物信息的。刚进实验室的学生，迟早要用到 Linux。现在问 AI 就能拿到一串命令，我发现大家从头学 Linux 基础的动力比以前少了。可实验室用的是公用集群，如果还没弄清一条命令会改哪些文件，就照着 AI 的回答去跑，我担心一次误操作会影响其他人的工作。所以我打算让新同学先过一次 Linux 基础考试，通过了再用服务器。

考 Linux，我还是想看学生实际动手，也想通过几道简答题听听他们怎么理解自己的操作。考虑到学校的网络安全要求，我们没有能拿来提供在线考试服务的机器，这才有了 LinuxExam。在满足运行要求的 Windows 电脑上，学生把考试包解压就能答题，不用另外安装 Linux 或虚拟机。

我在教师端设好模拟的 Linux 环境、出好题，一张卷子生成一个学生端。学生在自己的电脑上答完，把加密答卷用邮件发给我。我可以在教师端看他们敲了哪些命令、最后留下了哪些文件，自己批改，也可以把答卷导出来交给 AI 辅助批改。程序还会记录本地时间、联网校时结果和考试中的操作，遇到疑点时可以回头核对。对我们这样的小实验室，能办一场实操考试，知道哪些同学已经可以上服务器，就够用了。

**关于 AI：** 除了这段作者的话，这个仓库里的其他内容都是 AI 制作的。就连这段话，也是 AI 主动帮我润色的。

### Why I made LinuxExam

I work in bioinformatics. Sooner or later, everyone who joins our lab needs Linux. Now that AI can give you a list of commands in seconds, I’ve noticed less incentive to learn the basics from scratch. We share a computing cluster. If someone runs a command from an AI answer before they understand which files it will change, a single mistake could affect someone else’s work. I want new lab members to pass a basic Linux exam before using the server.

I want to see students use Linux for themselves. A few short written answers also let me hear, in their own words, what they think their commands did. Under our school’s network security requirements, we don’t have a machine available to host an online exam. That’s why I wrote LinuxExam. On a Windows PC that meets the requirements, students can unzip the exam and start, without installing Linux or a virtual machine.

I set up the simulated Linux environment and write the questions in the teacher application. Each exam gets its own student package. Students finish on their own computers and email me their encrypted submissions. I can see which commands they ran and which files they left behind, then grade the work myself or export it for AI-assisted grading. The application also records local time, network time checks and exam activity so I can look back if something needs a closer look. For a small lab like ours, it’s enough to run a practical exam and see who’s ready to use the server.

**On AI:** Apart from this author’s note, everything in this repository was made by AI. Even this note was polished by AI on its own initiative.

## 许可 · License

[MIT License](LICENSE) · [中文第三方说明](editions/zh-CN/THIRD-PARTY-NOTICES.md) · [Third-party notices](editions/en/THIRD-PARTY-NOTICES.md)
