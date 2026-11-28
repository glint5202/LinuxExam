# LinuxExam — English edition

LinuxExam is a portable Windows application for teaching and assessing practical Linux skills. A teacher prepares an exam with a simulated terminal for each question, distributes a student ZIP, and grades the encrypted submissions locally. Students work without a Linux installation, virtual machine or exam server.

## Run a demonstration

1. Extract the **teacher ZIP** into a short, writable local folder on Windows 10 or 11 x64 with .NET Framework 4.8 or a later 4.x release. Keep the application, templates, examples and docs together.
2. Open **teacher.exe**, select **Load demo**, then **Student preview...**. Create a preview from the draft. Enter the displayed password and a fictional name, student ID and phone number.
3. Try a command, enter a written answer and submit. In the preview manager, choose **Import and grade test submissions**. Review the terminal history and virtual files, record a score, and export a readable report.
4. For a real exam, choose **Publish student ZIP...**. Give students the generated **student.zip** and supply the opening password at the start. Keep **teacher.key** and **teacher-source.json** with the teacher.

The example covers filtering a tab-separated manifest, archiving a directory, inspecting CPU/GPU and disk resources, running a simulated FastQC job for three samples and using Vim for a handoff note. Each question has its own filesystem and machine state. The terminal implements the course's Shell and Vim subsets.

## Student workstation

Extract the entire student ZIP. Start **student.exe** and choose **Check environment**. If the application cannot start, run **check-environment.cmd**. The checker looks for the required Windows desktop, architecture, .NET installation, files and writable storage. The application also checks the exam package. No registration or password is required for a pre-exam check.

Use the same registration details, password and local data folder to resume. Time continues to run while the application is closed. Submit the encrypted **.examanswer** file using the channel specified by the teacher.

## Guides

- [Teacher guide](docs/teacher-guide.md) and [student guide](docs/student-guide.md)
- [CLI reference](docs/cli.md), [draft authoring](docs/cli-authoring.md), [student previews](docs/cli-preview.md) and [publication and grading](docs/cli-workflow.md)
- [Simulated software and machines](docs/templates.md)
- [Known issues in this build](docs/known-issues.md), [verification](docs/verification.md) and [privacy and retention](docs/privacy.md)
- [License](LICENSE), [component notices](THIRD-PARTY-NOTICES.md) and [provenance](docs/provenance.md)

## Build from the source ZIP

In Windows PowerShell 5.1 or PowerShell 7, run these commands from the extracted source directory.

```powershell
.\build.ps1
.\test.ps1 -CheckClosedDeadline
.\tools\package.ps1
```

The build uses the Windows x64 .NET Framework C# compiler and system libraries. It writes the four application entry points under `artifacts/portable`. The packaging script writes the English teacher and source ZIPs and a SHA-256 manifest under `artifacts/release`. Append `-Network` to the test command for live HTTPS clock tests and `-CheckJunction` for junction tests. [Microsoft .NET Framework installation guide](https://learn.microsoft.com/en-us/dotnet/framework/install/on-windows-and-server)

## Why the project exists

The author works in bioinformatics and wants new lab members to practise Linux before using a shared cluster. A practical exam shows what students actually typed, the files they produced, and how they explain their work. A portable offline application fits a lab without an approved online exam service. Local timestamps and optional network time give the teacher context when reviewing attempts. The author credits AI with producing the repository's implementation and teaching materials and assisting with the original project description.
