using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Forms;
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]
[assembly: System.Reflection.AssemblyInformationalVersion("1.0.0")]

namespace LinuxExam
{
    public class ActionItem
    {
        public int? Cursor { get; set; }
        public string Op { get; set; }
        public string Question { get; set; }
        public string Part { get; set; }
        public string Value { get; set; }
    }

    public class Request
    {
#if !STUDENT
        public string Input { get; set; }
        public string NewId { get; set; }
        public int? Index { get; set; }
        public string Preview { get; set; }
        public bool All { get; set; }
        public bool IncludePassword { get; set; }
        public bool IncludeNotes { get; set; }
        public bool IncludeIdentity { get; set; }
        public bool NewRun { get; set; }
        public bool CopyGlobal { get; set; }
        public List<GradeChange> Scores { get; set; }
#endif
        public string Source { get; set; }
        public string Out { get; set; }
        public string Password { get; set; }
        public string Directory { get; set; }
        public string Key { get; set; }
        public string Grades { get; set; }
        public string Attempt { get; set; }
        public string Question { get; set; }
        public string Part { get; set; }
        public decimal? Score { get; set; }
        public string Comment { get; set; }
        public string Package { get; set; }
        public string Work { get; set; }
        public string Template { get; set; }
        public string Machine { get; set; }
        public string Files { get; set; }
        public string Env { get; set; }
        public bool Reset { get; set; }
        public string Command { get; set; }
        public string Name { get; set; }
        public bool ProbeTime { get; set; }
        public bool Validation { get; set; }
        public Dictionary<string, string> Identity { get; set; }
        public List<ActionItem> Actions { get; set; }
    }

    public static class Entry
    {
        static string BaseDir
        {
            get
            {
                return AppDomain.CurrentDomain.BaseDirectory;
            }
        }

        static string Need(string v, string label)
        {
            if (String.IsNullOrWhiteSpace(v))
                throw new ArgumentException("Missing argument: " + label);
            return v;
        }

        [STAThread]
        public static int Main(string[] args)
        {
#if !CONSOLE
            if (args.Length == 0)
            {
                try
                {
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
#if STUDENT
                    StudentUI.Start(BaseDir);
#else
                    TeacherUI.Start(BaseDir);
#endif
                    return 0;
                }
                catch (Exception ex)
                {
                    MessageBox.Show(ex.Message, "LinuxExam", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return 1;
                }
            }

#endif
#if STUDENT && !CONSOLE
            return 2;
#else
            try
            {
                Console.InputEncoding = new UTF8Encoding(false);
                Console.OutputEncoding = new UTF8Encoding(false);
                string cmd = args.Length == 0 ? "--help" : args[0];
                object result;
                if (cmd == "--version")
                    result = new
                    {
                        version = typeof(Entry).Assembly.GetName().Version.ToString(3),
                        schema = 1
                    };
                else if (cmd == "--help" || cmd == "help")
                {
#if STUDENT
                    if (args.Length > 2) throw new ArgumentException("Usage: help [command]");
                    result = StudentHelp(args.Length == 2 ? args[1] : null);
#else
                    if (args.Length > 2) throw new ArgumentException("Usage: help [command]");
                    result = args.Length == 2 ? TeacherCliHelp.Describe(args[1]) : TeacherCliHelp.Overview();
#endif
                }
#if STUDENT
                else if (args.Length == 2 && args[1] == "--help")
                    result = StudentHelp(cmd);
#else
                else if (args.Length == 2 && args[1] == "--help")
                    result = TeacherCliHelp.Describe(cmd);
#endif
                else
                {
                    if (args.Length != 1 && !(args.Length == 3 && args[1] == "--request"))
                        throw new ArgumentException("See --help for usage.");
                    string raw = args.Length == 3 ? File.ReadAllText(args[2]) : Console.IsInputRedirected ? Console.In.ReadToEnd() : "";
                    Request r = String.IsNullOrWhiteSpace(raw) ? new Request() : Json.Parse<Request>(raw.TrimStart('\uFEFF'));
                    if (r == null)
                        throw new ArgumentException("The request cannot be empty.");
#if STUDENT
                    using (Secure.HoldStudentAccess(BaseDir))
                        result = Student(cmd, r);
#else
                    result = TeacherCli(cmd, r);
#endif
                }

                Console.WriteLine(Json.Dump(new { ok = true, result = result }));
                return 0;
            }
            catch (SessionWriteException e)
            {
                Console.Error.WriteLine(Json.Dump(new
                {
                    ok = false, error = e.Message, type = e.GetType().Name,
                    persistence = new
                    {
                        stage = e.Stage, attempt = e.Attempt, actionIndex = e.ActionIndex, action = e.Action,
                        completedActions = e.CompletedActions, selectionApplied = e.SelectionApplied,
                        selectionPersisted = e.SelectionPersisted, operationApplied = e.OperationApplied,
                        operationPersisted = e.OperationPersisted, answerSealed = e.AnswerSealed, retried = e.Retried,
                        output = e.Output,
                        recovery = "When storage is writable again, reopen with the same identity and directory. Check status, history, answers or view. After sealing, run submit again to retrieve the attachment. Replaying the whole batch may repeat saved actions. Unsaved changes are lost when the process exits."
                    }
                }));
                return 1;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine(Json.Dump(new { ok = false, error = e.Message, type = e.GetType().Name }));
                return e is ArgumentException || e is FormatException ? 2 : 1;
            }
#endif
        }

#if STUDENT && CONSOLE
        static object StudentHelp(string command)
        {
            if (command == null)
                return new { commands = new[] { "environment", "selfcheck", "session" }, help = "student-cli.exe help session",
                    workflow = "Use selfcheck to inspect registration fields. Use session to start, resume and submit an exam.",
                    request = "one UTF-8 JSON object via stdin or --request FILE" };
            if (command == "environment")
                return new { command, request = "[Work]", result = "Ready, Checks (Id, Label, Required, Status, Detail, Remediation)",
                    usage = "Offline check. Returns individual results even if exam files are missing or damaged. Automation should read result.Ready.",
                    example = new { } };
            if (command == "selfcheck")
                return new { command, request = "[ProbeTime]", result = "package, instructions, fields, writable, framework, architecture, clock, network, environment",
                    example = new { ProbeTime = false } };
            if (command != "session" && command != "validate-session") throw new ArgumentException("Unknown student command: " + command);
            return new { command = "session", request = "Password Identity [Actions] [Work]",
                identity = "Enter the fields listed by selfcheck. Use the same identity and password to resume.",
                work = "Uses the GUI's data directory by default. For separate test attempts, use subdirectories of data.",
                workflow = "The first call starts the exam. Later calls resume the same attempt. Each call saves before exiting. The deadline continues to apply.",
                actions = StudentPreviewActions.ExamActions,
                result = "attempt, deadline, submitted, reason, answerPath, replies",
                example = new { Password = "<preview password>", Identity = new { name = "Test Student", student_id = "TEST-01", phone = "TEST" },
                    Actions = new[] { new { Op = "status" }, new { Op = "paper" } } } };
        }

        static object Student(string cmd, Request r)
        {
            string pkg = Path.GetFullPath(Path.Combine(BaseDir, "exam.package"));
            if (r.Package != null && !String.Equals(pkg, Path.GetFullPath(r.Package), StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Run student-cli.exe from the intended student preview directory.");
            string data = Path.GetFullPath(Path.Combine(BaseDir, "data"));
            string work = Path.GetFullPath(r.Work ?? data).TrimEnd(Path.DirectorySeparatorChar);
            if (!String.Equals(work, data, StringComparison.OrdinalIgnoreCase) &&
                !work.StartsWith(data + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Work must be inside this preview's data directory.");
            if (cmd == "environment" || cmd == "selfcheck")
            {
                var report = StudentEnvironment.Check(BaseDir, work);
                if (report.PackageSummary != null && !report.Validation)
                    throw new InvalidOperationException("The student CLI is available only in a preview.");
                if (cmd == "environment") return report;
                if (report.PackageSummary == null) throw new InvalidDataException(report.ToDisplayText());
                return new
                {
                    package = report.PackageSummary,
                    instructions = report.Instructions,
                    fields = report.Fields.Select(field => new { field.Id, field.Label, field.Required }).ToList(),
                    environment = report,
                    writable = report.Writable,
                    framework = Environment.Version.ToString(),
                    architecture = Environment.Is64BitProcess ? "x64" : "x86",
                    clock = System.Diagnostics.Stopwatch.IsHighResolution,
                    network = r.ProbeTime ? Secure.ProbeTimeStatus() : "Network check skipped. Set ProbeTime=true to enable it.",
                    ui = "Check GUI rendering in a desktop session."
                };
            }

            if (cmd != "session" && cmd != "validate-session")
                throw new ArgumentException("Unknown student command.");
            for (var folder = new DirectoryInfo(work); folder != null && folder.FullName.Length >= data.Length; folder = folder.Parent)
                if (folder.Exists && (folder.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new ArgumentException("The preview data directory contains a reparse point.");
            return StudentPreviewActions.Run(pkg, work, r);
        }
#elif !STUDENT
        static Exam Load(Request r)
        {
            return Json.Load<Exam>(Need(r.Source, "Source"));
        }

        static object TeacherCli(string cmd, Request r)
        {
            object draftResult;
            if (TeacherDraftCli.TryRun(cmd, r, out draftResult)) return draftResult;
            if (TeacherWorkflowCli.Handles(cmd)) return TeacherWorkflowCli.Run(cmd, r);
            if (cmd == "trial" || cmd == "template-trial" || cmd.StartsWith("preview-", StringComparison.Ordinal))
                return TeacherPreviewCli.Run(cmd, r);
            if (cmd == "demo")
            {
                var e = Teacher.Demo(BaseDir);
                if (!String.IsNullOrEmpty(r.Out))
                    Teacher.AtomicText(r.Out, Json.Dump(e));
                return e;
            }

            if (cmd == "check")
            {
                Teacher.Validate(Load(r));
                return new
                {
                    valid = true
                };
            }

            throw new ArgumentException("Unknown teacher command.");
        }
#endif
    }
}

