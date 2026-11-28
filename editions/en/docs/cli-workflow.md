# Publish, collect and grade

Run `teacher-cli.exe COMMAND` with one UTF-8 JSON request on standard input, or add `--request FILE`. Relative paths are resolved from the current working directory. Read the process exit code and the JSON response.

## Publish

```json
{"Source":"./course.exam.json","Out":"./published"}
```

`publish` generates a formal student ZIP. The result holds `zip`, `key` and `source`. Omit `Password` or pass an empty string to generate one; the generated value is returned as `password`. An explicit password needs at least ten characters and at least one non-whitespace character. `password-generate` also generates a random password. Keep the returned password, private key and teacher copy private. For testing use a managed [student preview](cli-preview.md).

## Import and inspect

`import` recursively reads `.examanswer` files under `Directory`. Supply `Key` or place `teacher.key` directly in that directory. Read the import messages and use the returned `Attempt` IDs. Conflicting submissions are assigned separate review IDs. With `IncludeIdentity=true`, each imported attempt includes registration fields in form order with Id, Label and Value.

```json
{"Directory":"./inbox","Key":"./published/formal-EXAM-ID/teacher.key","IncludeIdentity":true}
```

`evidence` requires `Attempt`. A complete response includes identity, timestamps, events and virtual files. Add `Question` to inspect one question or also `Part` to narrow its prompt and written answer. With a question and `IncludeNotes=true`, use `Source` to select the issued teacher copy or keep `teacher-source.json` beside the key. The grader checks the exam and question IDs.

## Save and continue grading

Use `grades-save` with a new `Out` to create an empty progress file. Supply both `Grades` and a new `Out` to make a byte-for-byte backup. `grades-open` returns the saved entries and count, including comment-only entries. These two commands can run before submissions arrive.

`grade-list` returns parts, maximum points, bonus status, saved scores and comments. Filter by `Attempt`, `Question` or a question and `Part`. A pending score is null. A recorded zero counts as graded.

`grade` updates a part identified by `Attempt`, `Question` and `Part` in an existing `Grades` file. Supply `Score`, `Comment` or both. A comment alone leaves the score pending. `grade-clear` removes both; omit Score and Comment. The GUI can use the same progress file.

`grade-batch` accepts several operations. Each item specifies a part. Defaults for Attempt and Question may be supplied at request level. Scores range from zero to the part maximum. The batch is validated before it is written. Concurrent edits to different parts can merge; conflicts on the same part reject the save.

```json
{"Directory":"./inbox","Grades":"./course.grades.json","Attempt":"ATTEMPT-ID","Question":"q1","Scores":[{"Part":"q1.1","Score":6,"Comment":"Correct output file"},{"Part":"q1.2","Clear":true}]}
```

## Export

`export` requires `Out`. Optionally specify `Grades`. The output includes **scores.csv**, an individual HTML report per attempt, and **evidence.json**. A score counts toward the total; a comment without a score is shown as pending in the HTML. Existing results are protected. Use `NewRun=true` for a new results subdirectory and read its path from `result.directory`.

`export-review` writes one UTF-8 Markdown report per attempt and returns the paths in `result.files`. Marking notes are omitted by default. Supply `Source` or set `IncludeNotes=true` to use the matched teacher copy beside the private key. Check registration fields and student-entered content before sharing. [Privacy](privacy.md)
