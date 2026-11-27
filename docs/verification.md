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

This release was exercised on a Windows x64 workstation (build 26300). Windows 10 compatibility is a target without a separate machine test. Offscreen form harnesses do not test physical IME composition, a human interacting with native file pickers, or visual layout on every display scale. The sleep/clock test advances the test fixture state; it does not suspend the user's computer or alter its clock. The public schema and deployment materials use independently written test content.

The package uses PBKDF2-HMAC-SHA256 with a random 32-byte salt and 600,000 iterations. The paper, checkpoint and answer use AES-256-CBC and separate HMAC-SHA256 keys derived for each purpose. The reader verifies the header and ciphertext MAC before decrypting. Each published package has a fresh RSA-3072 key pair. Each submission uses a fresh random secret wrapped with RSA-OAEP-SHA256 for the teacher. Successful decryption checks the archived paper against the digest held with the teacher's private key. The pre-login checksum detects damage and does not authenticate the publisher. [Microsoft guidance on authenticating CBC ciphertext before decryption](https://learn.microsoft.com/en-us/dotnet/standard/security/vulnerabilities-cbc-mode)
