# Command-line reference

The teacher distribution includes teacher-cli.exe. Managed student previews also include student-cli.exe. Run either executable with --help or --version. Use teacher-cli.exe help COMMAND to print its signature and a JSON example.

Pass one UTF-8 JSON object on stdin or use --request FILE. Relative paths use the calling process working directory. Success writes an object containing ok and result to stdout. Failure writes structured error information to stderr. Process exit codes are 0 for success, 2 for invalid arguments and 1 for other failures. Simulated shell exit codes are reported inside the result.

In Windows PowerShell 5.1, use a UTF-8 request file or set the pipeline encoding to UTF-8 when sending non-ASCII input. Handle passwords in memory when practical.

[Draft editing](cli-authoring.md) · [Teacher trials and student sessions](cli-preview.md) · [Publication, grading and exports](cli-workflow.md) · [Machine-readable examples](../examples/teacher-commands.json) · [Request schema](../examples/cli-request.schema.json)

## Teacher commands

Brackets indicate optional fields. A vertical bar indicates alternatives. Replace sample paths and identifiers with the values returned for your exam.

| Command | Request | Purpose |
| --- | --- | --- |
| `demo` | `[Out]` | Load the bundled example exam and optionally save it as an editable draft. |
| `draft-new` | `[Out]` | Create the same blank draft as the teacher workbench. |
| `draft-get` | `Source [Out]` | Open, read or save a copy of an entire draft. |
| `draft-copy` | `Source [Out]` | Duplicate the exam and assign a new exam ID. |
| `draft-set` | `Source Input Out` | Update basic information, duration, opening instructions, exam instructions and display options. |
| `check` | `Source` | Check whether an exam can be published and report problems with questions, environments or templates. |
| `field-list` | `Source` | List student registration fields in draft order. |
| `field-get` | `Source Name [Out]` | Read a registration field and optionally export it as JSON. |
| `field-put` | `Source Out Input [Name]` | Add or update a registration field using the input object. |
| `field-remove` | `Source Name Out` | Remove the selected registration field. |
| `field-move` | `Source Name Index Out` | Move a registration field to the one-based Index. |
| `question-list` | `Source` | List questions in draft order. |
| `question-get` | `Source Question [Out]` | Read a question and optionally export it as JSON. |
| `question-put` | `Source Out [Input] [Question]` | Add or update a question using the input object. |
| `question-remove` | `Source Question Out` | Remove the selected question. |
| `question-move` | `Source Question Index Out` | Move a question to the one-based Index. |
| `question-copy` | `Source Question [NewId] Out` | Duplicate a question under a new ID and retain its contents. |
| `part-list` | `Source Question` | List parts in draft order. |
| `part-get` | `Source Question Part [Out]` | Read a part and optionally export it as JSON. |
| `part-put` | `Source Question Out Input [Part]` | Add or update a part using the input object. |
| `part-remove` | `Source Question Part Out` | Remove the selected part. |
| `part-move` | `Source Question Part Index Out` | Move a part to the one-based Index. |
| `part-copy` | `Source Question Part NewId Out` | Duplicate a part under a new ID and retain its contents. |
| `scene-get` | `Source Question [Out]` | Read a question's local initial environment. |
| `scene-put` | `Source Question Input Out` | Replace the entire initial environment for a question. |
| `set-machine` | `Source Out [Question] (Machine \| Reset=true \| CopyGlobal=true)` | Configure the exam or question machine, copy the global machine to a question, or remove an override. |
| `set-global-scene` | `Source Out (Files and/or Env)` | Update shared files, directories and environment variables. Each supplied map replaces the corresponding map. |
| `template-list` | `Source [Question]` | List global software templates, or specify Question to list its local templates. |
| `template-get` | `Source Name [Question] [Out]` | Read or export a simulated program's rules, arguments and effects. |
| `template-put` | `Source Out (Template \| Input) [Question] [Name]` | Import, replace or update a template from JSON using its original name. |
| `template-new` | `Source Out [Name] [Question]` | Add an editable starter template. |
| `template-quick` | `Source Out Name [Input] [Question]` | Create a simulated command with terminal output and an optional virtual output file. |
| `template-copy` | `Source Out Name [NewId] [Question]` | Copy a software template and clear the copy's aliases. |
| `template-remove` | `Source Out Name [Question]` | Remove a software template. |
| `template-move` | `Source Out Name Index [Question]` | Move a template to the one-based Index. |
| `trial` | `Source [Question] [Command \| Actions] [Work] [Reset]` | Run successive commands, inspect files and check interactive state in the question's effective environment. |
| `template-trial` | `Source Name [Question] [Command \| Actions] [Work] [Reset]` | Read template help and run it in a test environment. |
| `preview-start` | `Source [Password] [Identity Actions] [Work]` | Create a student preview (GUI and CLI) with a separate exam and teacher private key. |
| `preview-list` | `[Work]` | List student previews shared by the GUI and CLI in this teacher workspace. |
| `preview-info` | `Preview [Work] [IncludePassword]` | Show the paths for the student app, exam, work and teacher key. Optionally retrieve the password. |
| `preview-run` | `Preview Password Identity [Actions] [Work]` | Start, resume or submit in the same student preview. Teacher diagnostics also support scene, focus, blur and checkpoint. |
| `preview-cleanup` | `(Preview \| All=true) [Work]` | Remove the selected student preview or all removable previews in the workspace. |
| `password-generate` | `{}` | Generate a random exam password. |
| `publish` | `Source Out [Password]` | Publish the formal student GUI package. A password is generated when none is supplied. |
| `import` | `Directory [Key] [IncludeIdentity]` | Recursively import and decrypt submissions, listing attempts and import messages. |
| `evidence` | `Directory [Key] Attempt [Question [Part] [IncludeNotes=true [Source]]]` | Read evidence by attempt ID, optionally filtered by question or part. |
| `grade-list` | `Directory [Key] [Grades] [Attempt] [Question [Part]]` | Read questions, saved scores and comments. Grades may specify an existing grading file. |
| `grade` | `Directory [Key] Grades Attempt Question Part (Score [Comment] \| Comment)` | Save the score or comment for one part. Grades must already exist; use grades-save to create it. |
| `grade-clear` | `Directory [Key] Grades Attempt Question Part` | Clear the score and comment for one part and return it to pending. Grades must already exist. |
| `grade-batch` | `Directory [Key] Grades Scores [Attempt] [Question]` | Apply multiple grading, comment or clear operations to one existing Grades file. |
| `export` | `Directory [Key] Out [Grades] [NewRun]` | Export scores as CSV, individual HTML reports and full evidence JSON. Supply Grades for saved grades; set NewRun=true for a new results directory. |
| `export-review` | `Directory [Key] Out [Source \| IncludeNotes=true]` | Export readable Markdown per student, optionally including verified marking notes. |
| `grades-open` | `Grades` | Open a grading file independently and read its saved entries. |
| `grades-save` | `Out [Grades]` | Create an empty grading file or copy existing grades to a new output path. |
| `preview-import` | `Preview [IncludeIdentity] [Work]` | Import submissions using this preview's teacher key. If the returned grades file does not exist, initialize it using grades-save. |

## Student CLI

Use environment for an offline readiness report, selfcheck for the paper and environment checks, and session for an authenticated student session. The formal student ZIP contains the GUI. See the [preview guide](cli-preview.md) for action names, arguments and recovery behavior.
