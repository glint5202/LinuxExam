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
- [Full 1.0.0 known issues list](https://github.com/glint5202/LinuxExam/blob/main/KNOWN-ISSUES.md) · [Earlier findings and fixes](docs/known-issues.md), [verification](docs/verification.md) and [privacy and retention](docs/privacy.md)
- [License](LICENSE), [component notices](THIRD-PARTY-NOTICES.md) and [provenance](docs/provenance.md)

## Build from the source ZIP

In Windows PowerShell 5.1 or PowerShell 7, run these commands from the extracted source directory.

```powershell
.\build.ps1
.\test.ps1 -CheckClosedDeadline
.\tools\package.ps1
```

The build uses the Windows x64 .NET Framework C# compiler and system libraries. It writes the four application entry points under `artifacts/portable`. The packaging script writes the English teacher and source ZIPs and a SHA-256 manifest under `artifacts/release`. Append `-Network` to the test command for live HTTPS clock tests and `-CheckJunction` for junction tests. [Microsoft .NET Framework installation guide](https://learn.microsoft.com/en-us/dotnet/framework/install/on-windows-and-server)

## Why I made LinuxExam

I work in bioinformatics. Sooner or later, everyone who joins our lab needs Linux. Now that AI can give you a list of commands in seconds, I’ve noticed less incentive to learn the basics from scratch. We share a computing cluster. If someone runs a command from an AI answer before they understand which files it will change, a single mistake could affect someone else’s work. I want new lab members to pass a basic Linux exam before using the server.

I want to see students use Linux for themselves. A few short written answers also let me hear, in their own words, what they think their commands did. Under our school’s network security requirements, we don’t have a machine available to host an online exam. That’s why I wrote LinuxExam. On a Windows PC that meets the requirements, students can unzip the exam and start, without installing Linux or a virtual machine.

I set up the simulated Linux environment and write the questions in the teacher application. Each exam gets its own student package. Students finish on their own computers and email me their encrypted submissions. I can see which commands they ran and which files they left behind, then grade the work myself or export it for AI-assisted grading. The application also records local time, network time checks and exam activity so I can look back if something needs a closer look. For a small lab like ours, it’s enough to run a practical exam and see who’s ready to use the server.

**On AI:** Apart from this author’s note, everything in this repository was made by AI. Even this note was polished by AI on its own initiative.
