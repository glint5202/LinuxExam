# Teacher guide

## Prepare the exam

Extract the teacher ZIP to a short, writable local directory. Open **teacher.exe**, choose **Load demo**, and save a draft to your teaching folder. In **Exam details**, set the title, time limit, submission email and instructions. Pre-exam instructions are public before sign-in. Exam instructions and question prompts appear after sign-in. Choose whether students see point values.

Configure registration fields separately for required input, attachment filenames, duplicate detection and score reports. Readable Markdown identifies the student using every registration field. Only collect details needed for the course.

Edit **Global Linux settings** to set shared CPU, memory, GPU, storage, virtual files and environment variables. In **Questions and environments**, edit prompts, parts, points and starting state. Each question keeps independent changes. The bundled FastQC template is an editable teaching example. [Template guide](templates.md)

## Try the student workflow

1. Open **Student preview...**, create a preview from the current draft and use the password shown. The preview GUI and CLI share the attempt and deadline.
2. Sign in with fictional details. In the demo, try `pwd`, `mkdir review` and `ls -l`. Write an answer and submit.
3. In the preview manager, select that instance and choose **Import and grade test submissions**. Check identity, commands and the new directory, add a grade and export a readable report.
4. Close the student app before removing a preview. Removing it deletes its private key, exam, attempts, grading file and exports. Save any reports you want to retain outside the workspace. [Preview commands](cli-preview.md)

## Distribute and grade

Save the final draft and choose **Publish student ZIP...**. Use a dedicated destination. Keep each publication's private key and teacher copy together, even for exams with the same title. Distribute only the student ZIP and the opening password.

Collect attachments into the submission directory. On **Grading**, select that directory and the corresponding teacher key. Import, check the count and import log, and switch students with **Current submission**. Review written answers, terminal output, virtual file changes and **Exam timeline**. A comment can be saved before assigning points. A recorded zero counts as graded.

Different parts can be graded concurrently from the GUI and CLI. Conflicting edits to the same part stop the save and retain the current changes in the window. Use **Save grades as...** to keep a separate copy. Choose the correct grading file for the exam and check the number of graded parts.

Export scores and evidence for local grading. **Export readable reports...** rescans for new submissions and produces one Markdown file per attempt. Check the resulting count, import messages and identity details before sharing. [Grading and export](cli-workflow.md) · [Known issues](known-issues.md) · [Privacy](privacy.md)
