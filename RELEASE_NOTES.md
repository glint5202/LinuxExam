# LinuxExam 1.0.0 · 中文版与英文版 / Chinese and English editions

本次提供两套独立的 Windows x64 教师发行包和相应源码。教师端可以出卷、预演、发布学生程序、收卷、人工评分，并导出 CSV、HTML、Markdown 和作答证据。英文版包含英文教师端、学生端、命令行帮助、示例卷和手册。修订后的英文预演手册将四个教师专用诊断动作列在 `teacher-cli.exe preview-run` 下。

This distribution includes separate Chinese and English Windows x64 teacher packages with matching source archives. Both editions support exam preparation, preview, publication, submission, manual grading and export. The English edition includes localized applications, CLI help, sample exams and guides. The revised preview guide documents `scene`, `focus`, `blur` and `checkpoint` under the teacher's `preview-run` command.

| 用途 / Purpose | 中文 / Chinese | English |
| --- | --- | --- |
| 教师程序 / Teacher application | `LinuxExam-Teacher-Windows-x64-1.0.0.zip` | `LinuxExam-Teacher-Windows-x64-EN-1.0.0.zip` |
| 对应源码 / Source | `LinuxExam-Source-1.0.0.zip` | `LinuxExam-Source-EN-1.0.0.zip` |

完整解压教师包后打开 `teacher.exe`。可先载入示例卷，启动学生预演，提交一份合成答卷，再回教师端试评。学生从教师处领取针对该场考试发布的学生 ZIP。

Extract the entire teacher ZIP and open `teacher.exe`. To try the workflow, load the demo, start a student preview, submit a practice attempt and grade it in the teacher workbench. For an actual exam, distribute the student ZIP generated for that exam.

实测覆盖 Windows 11 x64、七种中英文区域设置下的评分与导出，以及中英文版之间的续答、交卷和解密。Windows 10 x64 是目标平台，尚缺独立实机验收；本轮未验收 SMB 双机共享。随发行附件提供 `KNOWN-ISSUES.md` 和 `SHA256SUMS.txt`。用 PowerShell 的 `Get-FileHash -Algorithm SHA256` 核对下载文件。

Testing covered Windows 11 x64, grading and export under seven Chinese and English regional settings, and cross-edition resume, submission and decryption. Windows 10 x64 is a target without a separate hardware acceptance run. Two-machine SMB sharing was outside the test scope. The release assets include `KNOWN-ISSUES.md` and `SHA256SUMS.txt`. Use PowerShell's `Get-FileHash -Algorithm SHA256` to check downloaded files.

教师包与配套源码包已更新随包文档。解压后，从 README 打开 `docs/known-issues.md` 即可离线阅读完整清单。程序版本仍为 1.0.0。GitHub 自动生成的源码归档保留初次发布时的标签快照；含本次文档修订的分语言源码请选上表的 ZIP。

The teacher and matching source ZIPs include the revised documentation. After extraction, open `docs/known-issues.md` from the README for the complete offline list. The application version remains 1.0.0. GitHub’s automatically generated source archives reflect the original release tag. For source with the revised guides, choose the language-specific ZIP in the table above.
