# Project verification

The portable application targets Windows x64 with .NET Framework 4.8 or later. Run the following from a writable source checkout. Each GUI test uses an STA WinForms harness. Fixtures, keys and attempts are generated locally.

```powershell
.\test.ps1 -CheckClosedDeadline
.\tests\security.ps1 -Network
.\tests\cli-preview.ps1 -Distribution .\artifacts\portable -CheckJunction
```

| Check | Observed behavior or assertion |
| --- | --- |
| Student environment diagnostics | The standalone checker runs through cmd.exe. The student GUI and temporary student CLI report missing files, a damaged exam package and unusable storage before login. Tests use synthetic packages and preserve existing files when a path is blocked. |
| Resource and template tests | Virtual CPU/memory, 8 TiB filesystem, NVIDIA query and loop, PID, device selection, software input checks, file and process effects, rollback |
| Shell tests | Quotes, globbing, loops, script arguments, redirection, pipelines, POSIX character classes, tar content round trip, Vim save/discard, top exit, simulated FastQC |
| Command inventory | `command-matrix.cs` exercises all 36 registered shell names plus `:`, `[`, `.`, `for` and `if`. The check compares the exercised names with the runtime registry. Resource tests cover all 12 machine/process commands, the bundled FastQC template and test fixtures for teacher-defined commands. |
| Permissions | Octal and symbolic chmod, recursive changes, read/write/execute checks, directory traversal, scripts, copy and archive operations. The GUI and encrypted-answer tests check the initial file mode, resume, teacher evidence and the final file mode. |
| Student form harness | Identity, notes hidden before exam, internal editing, command and text persistence, recovery, final button, timer submission, decrypting the same sealed attachment |
| Teacher form harness | GUI and JSON editing, new virtual file and template parameter/rule, simulated execution, evidence lookup, private teacher notes, manual scores and persisted comments |
| Crypto and clock | Wrong password/key, modified package/answer, authenticated mode, encrypted primary/backup, abrupt child exit recovery, replay after seal, negative local clock delta, simulated suspend, real HTTPS sampling when requested |
| Recovery and evidence | Missing or mismatched identity at formal resume, retry after a transient checkpoint write failure, interrupted delivery after sealing, incomplete identity match fields, per-student clock and focus history in the grading UI |
| End-to-end CLI | New command supplied by JSON, formal ZIP and managed temporary student isolation, commands plus text across sessions, attachment deduplication, partial batch error, teacher scoring, contact field omitted from CSV |
| Managed temporary student | The teacher GUI and CLI discover the same managed student. Mixed GUI/CLI calls exercise shared identity, answers, terminal state and the deadline. The temporary key opens the submitted answer in the teacher grader. Tests check cleanup around active and unrelated files and compare both GUI binaries. |
| Closed deadline | A one-minute exam is opened and the client process exits. After 62 seconds of actual elapsed time the next launch seals the last saved attempt |
| Global Linux settings | Inheritance, per-question hardware overrides, shared virtual files and environment variables, independent question state, save/reload and simulated commands. Legacy paper digests are checked for default and custom opening text. |
| Headless teacher workflows | The teacher CLI authoring, preview and parity suites drive real executables. They exercise command discovery, editing incomplete drafts, scene inheritance, persisted trial state, student-visible questions, formal package isolation, grade rollback, and optional private notes. |
| Teacher workflows | Field deletion, two-candidate navigation while scoring, direct review export, quick command creation, and full template editing. The student login check inspects the text and position of the published notice. |
| Readable answer export | Markdown can be exported before any grades exist. Tests check question text, student answers, terminal evidence, final virtual files, ordered candidate identity fields, missing optional values, identity isolation across attempts, CSV and graded HTML privacy settings and opt-in matching teacher notes. |

### Local repair build

- The storage-path suite uses a .NET client configured with the legacy Windows path limit. It checks the longest possible answer name before login, the actual name and checkpoint paths before an attempt starts, and delivery for a shorter identity in the same directory.
- The grading checks exercise two writers, same-item conflicts, comment-only entries, recorded zero scores, late answer arrivals, missing grade files and concurrent exports to one destination.
- The persistence harness injects filesystem write failures and checks operation and event counts after retry, expiry and restart. The Vim checks compare retained key input and action outcomes with the live terminal output.
- Filesystem tests exercise modification ordering and changes in logical disk usage with nested mounts and moves. Separate-process preview and resume checks use the initial paper as the disk usage baseline.
- The readable-report checks compare the final disk totals and a touch-only change with the student's terminal, including a case where disk usage is the only changed machine resource. A historical submission keeps its original terminal events when the teacher recalculates usage from the file snapshots.
- Vim checks cover option queries, searches that wrap, writing a modified buffer, and closing an unmodified buffer. A write-and-exit event requires a successful write to a virtual file.
- Path tests cover a one-character student work directory among occupied sibling names and a valid 257-character teacher grade path. The grading tests read and update the file after creation.

The local acceptance tests also cover separate working directories and environments for shell pipeline stages, left-to-right redirections, and successive `tar -C` operands. The authoring checks exercise the field-label and UTF-8 opening-information limits at publication. Vim tests exercise the saved text limit with LF and CRLF line endings.

The compatibility checks cover historical identity-field property orders in version 1 papers and teacher-key digests. Field values and the order of the identity form still matter. The student form tests include pasting near the input limit with a supplementary Unicode character and a literal less-than sign. The teacher CLI tests include exporting multiple reports in a deep local directory.

Regional verification covers Chinese and English settings. Tests exercise decimal scores in zh-CN, zh-TW, zh-HK, en-US, en-GB, en-CA and en-BE without changing the workstation settings. The grader uses the current region's decimal separator. CSV uses an invariant numeric format. The English edition accepts both English and Chinese exam content. The regional measurements in this section were recorded for the Chinese baseline.

Attachment naming tests include Chinese characters outside the Basic Multilingual Plane. The filename prefix is bounded in UTF-16 code units without splitting a character. Reopening older sealed submissions preserves the filename recorded at submission.

The following byte counts were measured on Windows 11 x64 with the original build and the local repair build using the same paper and 135 Vim key events. The CLI returned identical viewport bytes in both runs. These measurements describe this fixture.

| Measured object | Original (bytes) | Repair (bytes) |
| --- | ---: | ---: |
| JSON for the 135 key events | 245181 | 38052 |
| JSON for all events | 248179 | 41140 |
| Saved checkpoint | 254269 | 47213 |
| Authenticated seal | 255005 | 47981 |
| Encrypted answer attachment | 255133 | 48109 |

The Chinese baseline was exercised on a Windows x64 workstation (build 26300). Windows 10 compatibility is a target without a separate machine test. Offscreen form harnesses do not test physical IME composition, a human interacting with native file pickers, or visual layout on every display scale. The sleep/clock test advances the test fixture state; it does not suspend the user's computer or alter its clock. The public schema and deployment materials use independently written test content.

The package uses PBKDF2-HMAC-SHA256 with a random 32-byte salt and 600,000 iterations. The paper, checkpoint and answer use AES-256-CBC and separate HMAC-SHA256 keys derived for each purpose. The reader verifies the header and ciphertext MAC before decrypting. Each published package has a fresh RSA-3072 key pair. Each submission uses a fresh random secret wrapped with RSA-OAEP-SHA256 for the teacher. Successful decryption checks the archived paper against the digest held with the teacher's private key. The pre-login checksum detects damage and does not authenticate the publisher. [Microsoft guidance on authenticating CBC ciphertext before decryption](https://learn.microsoft.com/en-us/dotnet/standard/security/vulnerabilities-cbc-mode)
