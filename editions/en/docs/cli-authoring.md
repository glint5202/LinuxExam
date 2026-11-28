# Author an exam from the command line

The teacher workbench and CLI read the same version 1 draft JSON. A draft may temporarily contain an empty prompt or missing fields. Use `check` before publication. [Command signatures and examples](../examples/teacher-commands.json) · [Exam schema](../examples/exam.schema.json)

## Draft and registration

Start with `draft-new` or `demo`. Use `draft-get` to read or save a draft with the same ID, and `draft-copy` to create an independent exam ID. Editing commands take the existing draft as Source and the output draft as Out. Input points to a UTF-8 JSON file. For edits, Out may point back to Source. A get command can optionally write the selected object to Out.

Use `draft-set` with an object containing only the properties to change. Supported options include Id, Title, Email, Minutes (1–10080), NetworkTime, ShowPoints, PreExamInstructions and Instructions. Example settings file:

```json
{"Title":"Linux practical","Minutes":90,"ShowPoints":true,"NetworkTime":false}
```

Manage fields with `field-list/get/put/remove/move`. Each field has an Id and a student-facing Label. Required, Filename, Match and Report independently control registration, attachment naming, duplicate matching and inclusion in score summaries.

```json
{"Id":"seat","Label":"Seat number","Required":true,"Filename":false,"Match":false,"Report":true}
```

## Questions, parts and scenes

Use `question-list/get/put/copy/remove/move` for questions and the corresponding `part-*` commands within a selected Question. A put takes a complete replacement object. Without a selector it adds or replaces by the input ID. With a selector it can rename the selected object. Field, question and part IDs are matched without case sensitivity. Index is the final 1-based position after a move. Keep private grading notes in the teacher-only field.

Use `scene-get` and `scene-put` for the initial virtual environment, `set-machine` for shared or per-question hardware, and `set-global-scene` for shared files and environment variables. For a machine request choose one of Machine (a JSON path), CopyGlobal or Reset. An empty Files or Env object clears that shared configuration. A question may override matching paths and variable names. Inspect the effective state with a [trial](cli-preview.md).

## Command templates

Use `template-list/get/put/copy/remove/move` where listed in the command reference. Select a question to edit its local templates; omit it to use exam-wide templates. Template command names are case-sensitive. The quick command interface creates a command with output and optional file writing. Edit its full JSON to add named arguments, conditions or process effects. Use `template-trial` to exercise a command before publishing. [Template properties and examples](templates.md) · [Full command reference](cli.md)
