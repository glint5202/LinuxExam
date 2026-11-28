# Teacher trials and student previews

## Try a virtual command

`trial` takes Source and an optional Question (the first by default). A single Command runs in a fresh copy of the effective scene and returns output, exit and scene. Alternatively pass Actions to make several changes in one scene. A command's nonzero exit is part of the simulated result. A successful CLI request can contain a simulated failure.

```json
{"Source":"course.json","Question":"q1","Work":"trial-state.json","Actions":[{"Op":"command","Value":"vim note.txt"},{"Op":"keys","Value":"ihello<Esc>:wq<Enter>"},{"Op":"files"}]}
```

Available trial actions are command, keys, view, files, scene, status and reset. An optional Work file preserves files, the current directory and interactive mode for the next call with the same paper and question. Use a fresh Work path or Reset=true after changing the initial scene. `template-trial` additionally takes Name. With Question it looks up the local command before the exam-level one. Omit Question to test an exam-level command in a blank scene.

## Run a student preview

1. Call `preview-start` with Source and optionally Password and Work. Save the preview identifier, generated or supplied password, registration field definitions, and paths to student, studentCli, package and teacherKey. Omitting both Identity and Actions creates the instance without starting an attempt.
2. Use the returned student executable, or call `preview-run` with Preview, Password, Identity and Actions. The GUI and CLI share the attempt and its deadline. Use the same Work value on subsequent teacher requests if you chose a custom workspace.
3. Examine the unlocked paper, select a question, enter text and run commands. Close and reopen using the original identity and password. Submit to obtain an encrypted answer.
4. Call `preview-import` with Preview and optionally IncludeIdentity=true. The response supplies the directory, key and attempt ID for grading. Use `grades-save` to initialize the grading file and then `grade` or `export-review`. [Grading workflow](cli-workflow.md)
5. `preview-list` lists managed instances. `preview-info` retrieves paths, and IncludePassword=true can retrieve the password for the creating Windows user. Close the student before `preview-cleanup`. This removes the selected instance, including keys, attempts, grades and reports inside it. Preserve desired reports elsewhere beforehand.

For teacher-only diagnostics, pass actions to `teacher-cli.exe preview-run`. Use `scene` to inspect the current virtual scene, `focus` and `blur` to simulate gaining and losing exam-window focus, and `checkpoint` to save the current attempt.

## Use the standalone student CLI

The standalone preview CLI supports `environment`, `selfcheck` and `session`. Environment checks may complete even when Ready is false. Inspect Checks for the individual results. Selfcheck can request a network time probe. A session requires Password and Identity. For separate attempts in one preview, use separate student Work directories inside its data directory.

| `student-cli.exe session` actions | Use |
| --- | --- |
| paper, select | Read the unlocked exam or select Question. |
| text, answers | Set a written answer by Part or inspect saved answers. |
| command, keys, view | Run a virtual command, send interactive keys, or read the screen. |
| complete, history | Complete a command or read the current question's command history. |
| status, submit | Inspect remaining time and sealing status or generate the attachment. |

A persistent write failure returns an error. Read persistence.completedActions, actionIndex (1-based), operationApplied, operationPersisted, stage and answerSealed. After storage is available again, inspect status, history, answers or view before resending pending actions. Replaying the entire batch can duplicate saved commands. Repeating submit on a sealed attempt can retrieve its attachment. [Request syntax](cli.md)
