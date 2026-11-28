# LinuxExam 1.0.0 baseline findings and fixes

For findings from both editions, see the [full 1.0.0 known issues list](https://github.com/glint5202/LinuxExam/blob/main/KNOWN-ISSUES.md). The Release also includes an offline copy named `KNOWN-ISSUES.md`.

The English edition is based on the final Chinese build. The following findings were recorded on that build and are carried forward. The issue numbers below refer to the final exploratory review. The earlier fixes listed at the end are already included.

| # | Reproduction and effect |
|---|---|
| 1 | In hand-written exam JSON, writing `Minute: 65` instead of `Minutes: 65` passes the application check and publishes a 40-minute exam. Omitting a part's `Points` publishes it with zero points. The bundled schema detects those mistakes; it also permits some question IDs that publication rejects. Check the published settings. |
| 2 | A teacher can publish a 241- or 256-character ASCII password. Normal typing in the student password field stops at 240 characters, and the truncated password fails. |
| 3 | An initial environment with `Mode="vim"` or `"top"` and an empty `Editor` can pass publication checks. Viewing Vim or refreshing top then fails because the required state is absent. |
| 4 | The grading CLI accepts strings in some typed fields. In a batch, `"Clear":"true"` clears a saved score and comment, and `"Score":"1.5"` saves a number. Other valid items in the batch are also committed. |
| 5 | A score of `-1e-40` can underflow to zero before range validation and replace an existing grade. |
| 6 | In an already interactive environment, the legacy single-`Command` trial treats text as keystrokes. Multi-action trials and student previews require an explicit `keys` operation. |
| 7 | A misspelled template filter such as `basenaem` or `htlm` can pass checks and publication. The student's terminal displays the literal placeholder and reports success. |
| 8 | Duplicating a quick command retains the original command name in its generated help. After editing the copy, following its help can run a different command. |
| 9 | Simulated `bash -c` can send a child command's standard error to standard output. Diagnostics can reach a pipe or output file while the file selected by `2>` stays empty. |
| 10 | Simulated `ls -S` may retain argument order for an explicit list of filenames. Listing the directory containing the same files sorts them by size. |
| 11 | With several file arguments, simulated `cat` and `head` can discard readable output if one input is missing. The diagnostic is still reported. |
| 12 | After editing a saved draft, the teacher status bar can still show the previous save message. Closing or starting another draft prompts for unsaved changes. |
| 13 | In a three-line file, start at the first column with `gg0` and enter `/$<Enter>ndd`. The simulated editor deletes the first line. Vim advances to the next end-of-line match and deletes the second line. |

## Format and display observations

- A simulated NVIDIA CSV query that puts a device name containing a comma in the second column can produce `0, "GPU, lab"`. Python's default CSV reader splits this into three fields. Setting `skipinitialspace=True` reads two.
- CommonMark rendering of a readable report can omit blank lines at the very start or end of a written answer. The Markdown source and structured evidence retain them.

## Changes already included from earlier builds

| Area | Current behavior |
|---|---|
| Concurrent grading | GUI and CLI merge edits to different parts. A conflicting edit to the same part is reported; the GUI retains its pending changes. |
| Late submissions | Exporting readable reports from the GUI rescans the submission directory. Check the count and any import messages. |
| Storage paths | The application probes representative checkpoint and submission paths and checks actual identity values before starting. The standalone CMD checker tests the basic environment. |
| Save failures | Messages distinguish applied actions from unapplied actions. Keep the application open to retry saving. After an abrupt exit only persisted work can be recovered. |
| Comments without scores | Comments can be saved while a part is pending. An explicit zero is graded. |
| Grading and export paths | An explicitly selected grading file must exist. Use `grades-save` to create one. A previous results directory is protected; `NewRun=true` creates a separate export. |
| Virtual filesystem | Modification order drives `ls -t`. `df` and `lsblk -f` adjust initial usage by logical byte changes within each mount. `du` shows current sizes. |

Ordinary Vim key events retain the input and timestamp. Short feedback records option queries, search wraps, writes, exits and errors. The live viewport can be reconstructed from editor state. Historical submissions keep the viewport text they originally recorded.

Verification used a Windows 11 x64 workstation. Windows 10 x64 is a target without a separate hardware acceptance run. [Verification](verification.md)
