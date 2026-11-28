# Privacy, exam records and retention

## What is recorded

Before sign-in, the student app displays the teacher's pre-exam instructions and registration fields. The exam instructions, questions and parts become visible after the exam opens. The submission includes the exam and attempt IDs, registration values, current question, simulated commands and arguments, output and errors, interactive events, virtual files, written answers and time samples. Focus events record when the exam window loses or regains focus. Terminal usernames, process IDs and devices belong to the simulation.

The application does not collect titles of other windows, real system commands, screenshots, browser history or contacts. The formal answer area restricts the external clipboard and drag-and-drop. It supports an internal clipboard, Vim editing and Unicode text input.

Vim events record keys, question and time. Option queries, searches that wrap, writes, exits and errors also record short feedback. Ordinary key events use the live editor state to restore the display. Older attempts retain their original recorded viewport.

## Clocks and networking

When enabled, the app samples HTTPS time at start, resume, approximately once per minute during work, and submission. Taobao's millisecond timestamp endpoint is the primary source. Tencent Cloud's HTTP Date header is the fallback. Set `NetworkTime=false` in the draft to disable these requests. They contain no name, student ID, exam ID or answer. Providers can see the source IP and request time. The student's mail service handles the submission email under its own terms. [Taobao endpoint](https://h5api.m.taobao.com/h5/mtop.common.gettimestamp/1.0/) · [Tencent Cloud endpoint](https://cloud.tencent.com/robots.txt)

Samples retain local time and UTC offset. Successful checks also store source, network UTC and the network-minus-local difference in seconds. Failed, timed-out and disabled checks carry their own status. The active timer uses a monotonic Windows clock. Time spent suspended or closed still counts. On resume, the program compares saved local time and uptime and, if a network baseline exists, attempts a bounded network check. If offline, it retains the baseline and can compare it to a later sample. On a fully offline machine that reboots, time spent powered off lacks an independent measurement.

The teacher can review samples, focus, resume and submission events in **Grading → Exam timeline**, Markdown and full evidence. An abrupt shutdown may leave no normal exit event. Interpret focus, clock differences and network failures in context.

## Who can read the files

The student ZIP contains the password-protected paper and the public key for encrypting submissions. Distribute the password at the start. Students resume using the original registration values and password. Incomplete duplicate-matching fields prompt manual review. Local encryption, checksums, clipboard controls and timestamps cannot independently establish the student's identity or prove how the work was performed.

Keep **teacher.key** private. It has no separate password; anyone holding it can read submissions for that publication. Distribute the student ZIP through the institution's approved channel. Pre-exam integrity checks detect file damage; the distribution channel establishes the publisher's identity.

Encrypted checkpoints live in `data`, with attachments under `data/submitted`. If names or IDs are selected for attachment filenames, recipients and mail providers can see them. Treat the private key, drafts, teacher copy, grading files, CSV, HTML and evidence JSON as private teacher material. CSV and HTML identity summaries use the fields selected for reporting. Complete evidence and readable Markdown contain every registered field.

## Sharing and cleanup

Readable reports contain student-entered text, paths and command output as well as registration details. Marking notes are included only when requested. Inspect and redact as appropriate before sharing reports, including with external AI services.

Set the purpose, custodian, retention period and deletion arrangements according to institutional requirements. Inform students before the exam. Back up the key and required submissions. When retention ends, handle teacher workspaces, exports, backups, mail attachments and student folders separately. Removing an exam folder does not remove mail, backups, recycle-bin items or operating-system records. Use synthetic cases and redacted diagnostics in public issue reports.
