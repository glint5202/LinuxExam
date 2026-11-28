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
                throw new ArgumentException("缺少参数 " + label);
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
                    if (args.Length > 2) throw new ArgumentException("用法：help [命令]");
                    result = StudentHelp(args.Length == 2 ? args[1] : null);
#else
                    if (args.Length > 2) throw new ArgumentException("用法：help [命令]");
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
                        throw new ArgumentException("用法见 --help");
                    string raw = args.Length == 3 ? File.ReadAllText(args[2]) : Console.IsInputRedirected ? Console.In.ReadToEnd() : "";
                    Request r = String.IsNullOrWhiteSpace(raw) ? new Request() : Json.Parse<Request>(raw.TrimStart('\uFEFF'));
                    if (r == null)
                        throw new ArgumentException("请求不能为空。");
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
                        recovery = "恢复写入后用同一身份和目录查看 status、history、answers 或 view，封存后可再次调用 submit 取得附件。重新发送整批操作可能重复执行已存操作。进程退出时，内存中未写盘的操作结果会丢失。"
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
                    workflow = "用 selfcheck 查看登记字段，用 session 开考、继续作答和交卷。",
                    request = "one UTF-8 JSON object via stdin or --request FILE" };
            if (command == "environment")
                return new { command, request = "[Work]", result = "Ready, Checks (Id, Label, Required, Status, Detail, Remediation)",
                    usage = "离线检测。即使缺少或损坏考试文件，也会返回逐项结果。自动化请读取 result.Ready。",
                    example = new { } };
            if (command == "selfcheck")
                return new { command, request = "[ProbeTime]", result = "package, instructions, fields, writable, framework, architecture, clock, network, environment",
                    example = new { ProbeTime = false } };
            if (command != "session" && command != "validate-session") throw new ArgumentException("未知学生端命令 " + command);
            return new { command = "session", request = "Password Identity [Actions] [Work]",
                identity = "按 selfcheck 的 fields 填写登记值，续答时使用同一身份和开考口令。",
                work = "默认使用 GUI 的 data；独立试考使用 data 内子目录的路径。",
                workflow = "首次调用开始考试，之后调用恢复同一份作答。每次调用结束自动保存，截止时间继续生效。",
                actions = StudentPreviewActions.ExamActions,
                result = "attempt, deadline, submitted, reason, answerPath, replies",
                example = new { Password = "<临时开考口令>", Identity = new { name = "测试考生", student_id = "TEST-01", phone = "TEST" },
                    Actions = new[] { new { Op = "status" }, new { Op = "paper" } } } };
        }

        static object Student(string cmd, Request r)
        {
            string pkg = Path.GetFullPath(Path.Combine(BaseDir, "exam.package"));
            if (r.Package != null && !String.Equals(pkg, Path.GetFullPath(r.Package), StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("请运行目标临时学生端目录内的 student-cli.exe。");
            string data = Path.GetFullPath(Path.Combine(BaseDir, "data"));
            string work = Path.GetFullPath(r.Work ?? data).TrimEnd(Path.DirectorySeparatorChar);
            if (!String.Equals(work, data, StringComparison.OrdinalIgnoreCase) &&
                !work.StartsWith(data + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Work 必须位于本临时学生端的 data 目录内。");
            if (cmd == "environment" || cmd == "selfcheck")
            {
                var report = StudentEnvironment.Check(BaseDir, work);
                if (report.PackageSummary != null && !report.Validation)
                    throw new InvalidOperationException("命令行仅供临时学生端使用。");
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
                    network = r.ProbeTime ? Secure.ProbeTimeStatus() : "未发起网络测试；可设置 ProbeTime=true",
                    ui = "GUI 正常显示需在图形会话中验证"
                };
            }

            if (cmd != "session" && cmd != "validate-session")
                throw new ArgumentException("未知学生端命令。");
            for (var folder = new DirectoryInfo(work); folder != null && folder.FullName.Length >= data.Length; folder = folder.Parent)
                if (folder.Exists && (folder.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new ArgumentException("临时学生端的作答目录包含重解析点。");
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

            throw new ArgumentException("未知教师端命令。");
        }
#endif
    }
}

