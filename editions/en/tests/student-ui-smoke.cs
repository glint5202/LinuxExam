using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using LinuxExam;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

internal static class StudentUiSmoke
{
    private const string Password = "student-smoke-password";
    private delegate bool VisitWindow(IntPtr handle, IntPtr unused);
    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")]
    private static extern bool EnumThreadWindows(uint threadId, VisitWindow visitor, IntPtr unused);
    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(IntPtr parent, VisitWindow visitor, IntPtr unused);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr handle, StringBuilder text, int capacity);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr handle, StringBuilder text, int capacity);
    [DllImport("user32.dll")]
    private static extern IntPtr GetDlgItem(IntPtr handle, int id);
    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr handle, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr handle, uint message, IntPtr wParam, IntPtr lParam);
    private static string unexpectedDialog;
    private static string expectedConfirmation;

    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (var guard = new Timer { Interval = 250 })
            {
                var threadId = GetCurrentThreadId();
                guard.Tick += delegate { DismissUnexpectedDialogs(threadId); };
                guard.Start();
                CheckUnavailablePackage(Path.Combine(args[0], "unavailable-package"));
                foreach (bool validation in new[] { false, true })
                {
                    Console.WriteLine("Exercising the full student GUI in {0} mode…", validation ? "temporary" : "formal");
                    var path = validation ? ManagedPackageDirectory(args[0]) : Path.Combine(args[0], "formal");
                    Directory.CreateDirectory(path);
                    InstallStudentFiles(path);
                    Secure.Publish(Fixture(), Password, path, validation);
                    string deadline;
                    var attempt = RunAndSave(path, out deadline);
                    RequireStudentLease(path, false);
                    ResumeAndSeal(path, attempt, deadline);
                    RequireStudentLease(path, false);
                    SubmitManually(Path.Combine(args[0], validation ? "manual-temporary" : "manual-formal"), validation);
                }
            }
            Console.WriteLine("Student UI smoke passed: package and environment checks, login, terminal layout, shell editing, completion, history, colors, Vim, top, internal clipboard, autosave, resume, timed/manual seal, and sealed answer readback.");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static void DismissUnexpectedDialogs(uint threadId)
    {
        EnumThreadWindows(threadId, delegate(IntPtr window, IntPtr unused)
        {
            var text = new StringBuilder(1024);
            GetClassName(window, text, text.Capacity);
            if (text.ToString() != "#32770") return true;
            text.Clear();
            GetWindowText(window, text, text.Capacity);
            var yes = GetDlgItem(window, 6);
            if (expectedConfirmation == text.ToString() && yes != IntPtr.Zero)
            {
                expectedConfirmation = null;
                PostMessage(yes, 0x00f5, IntPtr.Zero, IntPtr.Zero);
                return true;
            }
            var contents = new List<string>();
            EnumChildWindows(window, delegate(IntPtr child, IntPtr arg)
            {
                text.Clear();
                GetWindowText(child, text, text.Capacity);
                if (text.Length > 0) contents.Add(text.ToString());
                return true;
            }, IntPtr.Zero);
            unexpectedDialog = String.Join(" | ", contents);
            PostMessage(window, 0x0010, IntPtr.Zero, IntPtr.Zero);
            return true;
        }, IntPtr.Zero);
    }

    private static Exam Fixture()
    {
        var paper = new Exam { Id = "ui-smoke", Title = "Linux skills assessment", Minutes = 2, NetworkTime = false, Email = "course@example.org", PreExamInstructions = "Read these instructions & check your details.\r\nYou can begin when ready.", Instructions = "Complete both parts of each question." };
        paper.Fields.Add(new Field { Id = "student", Label = "Student ID", Required = true, Filename = true });
        paper.Fields.Add(new Field { Id = "name", Label = "Name", Required = true, Filename = true });
        var first = new Question { Id = "q1", Prompt = "Using the Linux terminal" };
        first.Initial.Files["/long-output.txt"] = new Node { Text = String.Join("\n", Enumerable.Range(1, 1800).Select(i => "output row " + i)) };
        first.Initial.Files["/samples"] = new Node { Dir = true };
        first.Initial.Files["/scripts"] = new Node { Dir = true };
        first.Initial.Files["/run.sh"] = new Node { Executable = true, Text = "echo run\n" };
        first.Initial.Machine.Processes.Add(new ProcessResource { Pid = 1, User = "root", Command = "systemd", Arguments = "/usr/lib/systemd/systemd", MemoryMiB = 52 });
        first.Initial.Machine.Processes.Add(new ProcessResource { Pid = 2836, Command = "python", Arguments = "python analyze.py", MemoryMiB = 461, State = "R", CpuPercent = 84.1 });
        first.Parts.Add(new Part { Id = "a", Prompt = "Run a shell command and describe the result.", Points = 3 });
        first.Parts.Add(new Part { Id = "b", Prompt = "Inspect a running process.", Points = 2 });
        var second = new Question { Id = "q2", Prompt = "Explore the lab node", Bonus = true };
        second.Initial.Env["USER"] = "candidate";
        second.Initial.Machine.Hostname = "rocky-lab";
        second.Parts.Add(new Part { Id = "a", Prompt = "Identify the host.", Points = 1 });
        paper.Questions.Add(first);
        paper.Questions.Add(second);
        return paper;
    }

    private static StudentWindow OpenWindow(string path)
    {
        var window = new StudentWindow(path) { Opacity = 0, ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-20000, -20000) };
        window.Show();
        Application.DoEvents();
        return window;
    }

    private static void InstallStudentFiles(string directory)
    {
        File.Copy(Application.ExecutablePath, Path.Combine(directory, "student.exe"));
        File.Copy(AppDomain.CurrentDomain.SetupInformation.ConfigurationFile, Path.Combine(directory, "student.exe.config"));
    }

    private static string ReadEnvironmentReport(StudentWindow window)
    {
        string report = null;
        Exception failure = null;
        using (var inspect = new Timer { Interval = 40 })
        {
            inspect.Tick += delegate
            {
                var dialog = Application.OpenForms.Cast<Form>().SingleOrDefault(form => form.Text == "Environment check");
                if (dialog == null) return;
                inspect.Stop();
                try
                {
                    var text = Find<TextBox>(dialog, "Environment report");
                    Require(text.ReadOnly && text.Visible && All(dialog).OfType<Button>().Any(button => button.Text == "Copy report" && button.Enabled),
                        "environment report is visible, read-only and copyable");
                    report = text.Text;
                }
                catch (Exception error) { failure = error; }
                finally { dialog.Close(); }
            };
            inspect.Start();
            Click(window, "Check environment");
        }
        if (failure != null) throw failure;
        Require(!String.IsNullOrWhiteSpace(report), "environment report opened before login");
        return report;
    }

    private static void CheckUnavailablePackage(string path)
    {
        Directory.CreateDirectory(path);
        InstallStudentFiles(path);
        using (var window = OpenWindow(path))
        {
            var missing = ReadEnvironmentReport(window);
            Require(missing.Contains("[Fail] exam.package File missing") && missing.Contains("[Pass] student.exe.config") &&
                !missing.Contains(path), "report identifies missing package without its absolute path");
            File.WriteAllText(Path.Combine(path, "exam.package"), "corrupt package fixture");
            Click(window, "Check exam package");
            var corrupt = ReadEnvironmentReport(window);
            Require(corrupt.Contains("[Fail] exam.package Invalid exam format or checksum") && !corrupt.Contains("corrupt package fixture"),
                "report identifies corrupt package without including the file content");
            Require(!Directory.Exists(Path.Combine(path, "data")), "environment checks start no attempt and clean up probes");
        }
    }

    private static string ManagedPackageDirectory(string directory)
    {
        var root = Path.Combine(directory, "LinuxExam-TeacherPreview");
        var id = Guid.NewGuid().ToString("N");
        var preview = Path.Combine(root, id);
        Directory.CreateDirectory(preview);
        File.WriteAllText(Path.Combine(preview, ".teacher-preview"), id);
        File.WriteAllText(Path.Combine(root, id + ".use.lock"), String.Empty);
        return Path.Combine(preview, "student");
    }

    private static void RequireStudentLease(string path, bool held)
    {
        var student = new DirectoryInfo(path);
        if (student.Name != "student") return;
        var cleanupLock = Path.Combine(student.Parent.Parent.FullName, student.Parent.Name + ".use.lock");
        bool busy = false;
        try { using (File.Open(cleanupLock, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { } }
        catch (IOException) { busy = true; }
        Require(busy == held, "student window usage lock has the expected lifetime");
    }

    private static string RunAndSave(string path, out string deadline)
    {
        using (var window = OpenWindow(path))
        {
            RequireStudentLease(path, true);
            Require(!Directory.Exists(Path.Combine(path, "data")), "opening the login screen starts no attempt");
            Require(All(window).OfType<Label>().Any(label => label.Text.Contains("checksum passed")), "package self-check");
            var loginLabels = All(window).OfType<Label>().Select(l => l.Text).ToList();
            Require(!loginLabels.Any(label => label.Contains("validation package") || label.Contains("formal edition")), "package mode is absent from the login view");
            var notice = Find<RichTextBox>(window, "Teacher's pre-exam instructions");
            Require(notice.Visible && notice.ReadOnly && notice.Lines.SequenceEqual(new[] { "Read these instructions & check your details.", "You can begin when ready." }) &&
                !loginLabels.Contains("Complete both parts of each question.") && !loginLabels.Contains("Using the Linux terminal"), "public instructions are visible verbatim before login");
            var noticeBounds = notice.RectangleToScreen(notice.ClientRectangle);
            Require(window.RectangleToScreen(window.ClientRectangle).Contains(noticeBounds) &&
                noticeBounds.Bottom < Find<StudentTextBox>(window, "Student ID").PointToScreen(Point.Empty).Y,
                "the published notice is in the initial viewport before the identity form");
            Find<StudentTextBox>(window, "Student ID").Text = "2026001";
            Find<StudentTextBox>(window, "Name").Text = "Test学生";
            var password = Find<StudentSecretBox>(window, "Exam password");
            var copyKey = All(window).OfType<Button>().Single(button => button.Text == "Copy password");
            Require(!password.UseSystemPasswordChar && password.ShortcutsEnabled && !copyKey.Enabled, "plain editable password and disabled empty copy action");
            password.Text = Password;
            Require(copyKey.Enabled && copyKey.Visible, "nonempty password can be copied before login");
            var report = ReadEnvironmentReport(window);
            Require(report.Contains("All required checks passed") && report.Contains("[Pass] Attempt directory") && report.Contains("[Pass] Submission directory") &&
                report.Contains("[Note] Network time") && !report.Contains(path) && !report.Contains(Password) &&
                !report.Contains("Read these instructions") && !report.Contains("Test学生") && !report.Contains("2026001"),
                "healthy report lists local checks without exposing paths, public instructions or filled login values");
            Require(!Directory.Exists(Path.Combine(path, "data")), "healthy report does not leave attempt state or newly made directories");
            var submission = Path.Combine(path, "data", "submitted");
            Directory.CreateDirectory(Path.GetDirectoryName(submission));
            File.WriteAllText(submission, "blocked output fixture");
            var blocked = ReadEnvironmentReport(window);
            Require(blocked.Contains("[Pass] Attempt directory") && blocked.Contains("[Fail] Submission directory") &&
                File.ReadAllText(submission) == "blocked output fixture" && Directory.GetFileSystemEntries(Path.GetDirectoryName(submission)).Length == 1,
                "output check detects a blocked submission directory and leaves existing files intact");
            File.Delete(submission);
            Directory.Delete(Path.GetDirectoryName(submission));
            Require(password.Text == Password && Find<StudentTextBox>(window, "Name").Text == "Test学生", "report preserves login entries");
            Click(window, "Start exam");
            RequireStudentLease(path, true);
            var session = GetSession(window);
            deadline = session.Data.Deadline;
            Require(session.Data.Identity["name"] == "Test学生", "dynamic identity");
            Require(All(window).OfType<Label>().Any(label => label.Text == session.Exam.Title), "exam caption matches the paper title in both modes");
            Require(All(window).OfType<Label>().Any(label => label.Text.StartsWith("Time left: ")), "countdown display");
            var terminal = Terminal(window);
            var answer = Find<StudentTextBox>(window, "(1) written answer");
            CheckPartPrompt(window, "(1)", "Run a shell command and describe the result.", " (3 points)");
            CheckPartPrompt(window, "(2)", "Inspect a running process.", " (2 points)");
            var originalSize = terminal.Size;
            Require(terminal.Width > 500 && terminal.Height > answer.Height * 2, "terminal dominates normal layout");
            Require(answer.Visible && answer.Width > 100 && !All(window).OfType<Button>().Any(button => button.Text == "执行" || button.Text == "发送"), "accessible answer and inline prompt");
            Require(terminal.Text.StartsWith("[student@lab-node ") && terminal.Text.EndsWith("]$ "), "Linux prompt");
            window.Width += 120;
            window.Height += 90;
            Application.DoEvents();
            Require(terminal.Width > originalSize.Width && terminal.Height > originalSize.Height, "terminal grows with window");
            var split = Find<SplitContainer>(window, "Terminal and question divider");
            split.SplitterDistance -= 45;
            Application.DoEvents();
            var unexpandedHeight = terminal.Height;
            PressKey(window, Keys.F11);
            Require(terminal.Height > unexpandedHeight && split.Panel2Collapsed, "keyboard maximize terminal");
            PressKey(window, Keys.F6);
            Require(!split.Panel2Collapsed && answer.Visible, "answer accessible from maximized terminal");
            PressKey(window, Keys.Home);
            var firstPrompt = terminal.Text;
            terminal.Select(0, 4);
            SendMessage(terminal.Handle, 0x0303, IntPtr.Zero, IntPtr.Zero);
            Require(terminal.Text == firstPrompt, "history and prompt cannot be modified");
            terminal.Select(terminal.TextLength, 0);

            TypeText(window, "ls s");
            PressKey(window, Keys.Tab);
            Require(terminal.Text.EndsWith("ls s", StringComparison.Ordinal), "ambiguous first Tab stays at prompt");
            PressKey(window, Keys.Tab);
            Require(terminal.Text.Contains("samples/") && terminal.Text.Contains("scripts/"), "double Tab lists candidates");
            PressKey(window, Keys.Back);
            TypeText(window, "scr");
            PressKey(window, Keys.Tab);
            Require(terminal.Text.EndsWith("ls scripts/", StringComparison.Ordinal), "single Tab completes directory");
            Require(!session.Data.Events.Any(record => record.Kind == "command"), "completion does not create graded command");
            PressKey(window, Keys.Enter);
            CheckScrollback(window, terminal);
            Command(window, "ls -l");
            Require(terminal.Text.Contains("drwxr-xr-x") && terminal.Text.Contains("-rwxr-xr-x"), "ls content");
            Require(ColorOfLast(terminal, "scripts") != terminal.ForeColor && ColorOfLast(terminal, "run.sh") != terminal.ForeColor
                && ColorOfLast(terminal, "scripts") != ColorOfLast(terminal, "run.sh"), "semantic directory and executable colors");
            Require(!session.Data.Events.Any(record => record.Output != null && record.Output.Contains("\u001b")), "presentation colors absent from graded transcript");
            terminal.Select(terminal.TextLength, 0);

            Command(window, "echo smoke-test");
            Require(terminal.Text.Contains("smoke-test"), "terminal display");
            TypeText(window, "draft");
            PressKey(window, Keys.Up);
            Require(terminal.Text.EndsWith("echo smoke-test", StringComparison.Ordinal), "Up recalls last command");
            PressKey(window, Keys.Down);
            Require(terminal.Text.EndsWith("draft", StringComparison.Ordinal), "Down restores draft");
            PressKey(window, Keys.Home);
            PressKey(window, Keys.Back);
            Require(terminal.Text.EndsWith("]$ draft", StringComparison.Ordinal), "Backspace stops at prompt");
            for (int i = 0; i < 5; i++) PressKey(window, Keys.Delete);
            Preview(window, "student-terminal.png");
            Command(window, "ls --color=never");
            Require(ColorOfLast(terminal, "scripts") == terminal.ForeColor, "ls respects explicit no-color option");
            terminal.Select(terminal.Text.LastIndexOf("smoke-test", StringComparison.Ordinal), "smoke-test".Length);
            terminal.ContextMenuStrip.Items[0].PerformClick();
            answer.ContextMenuStrip.Items[2].PerformClick();
            Require(answer.Text == "smoke-test", "internal clipboard transfer");
            answer.AppendText("，中文回答");

            Command(window, "vim notes.txt");
            TypeKey(window, 'i');
            Require(terminal.Text.Contains("-- INSERT --") && !terminal.Text.Contains("[student@"), "Vim full terminal and mode line");
            TypeText(window, "你好，ViX");
            PressKey(window, Keys.Left);
            PressKey(window, Keys.Delete);
            TypeKey(window, 'm');
            var modePosition = terminal.GetPositionFromCharIndex(terminal.Text.IndexOf("-- INSERT --", StringComparison.Ordinal));
            Require(modePosition.Y + terminal.Font.Height <= terminal.ClientSize.Height, "Vim status row fits with Chinese font fallback");
            Preview(window, "student-vim-insert.png");
            PressKey(window, Keys.Escape);
            Require(terminal.Text.StartsWith("你好，Vim", StringComparison.Ordinal), "Vim edits at cursor without sending an extra command line");
            var block = terminal.Text.IndexOf('m');
            terminal.Select(block, 1);
            Require(terminal.SelectionBackColor == terminal.ForeColor, "Vim cursor highlights actual cell");
            terminal.Select(block, 0);
            Preview(window, "student-vim.png");
            foreach (var key in ":wq") TypeKey(window, key);
            PressKey(window, Keys.Enter);
            Require(session.Data.Scenes["q1"].Files["/notes.txt"].Text.Contains("你好，Vim"), "Vim saved simulated file");
            CheckPasteLimits(window, terminal, session);

            var otherAnswer = Find<StudentTextBox>(window, "(2) written answer");
            Require(otherAnswer.Visible && answer.Visible && !All(window).OfType<Button>().Any(b => b.Text == "小题 1" || b.Text == "小题 2"), "parts shown together without selectors");
            Require(Find<StudentTextBox>(window, "(1) prompt").Visible && Find<StudentTextBox>(window, "(2) prompt").Visible, "both prompts present in the same view");
            otherAnswer.Text = "第二小题";
            otherAnswer.Focus();
            Preview(window, "student-grouped-parts.png");
            Command(window, "top -d 0.1");
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < 1100 && session.Data.Scenes["q1"].Editor["liveRefresh"] == "0")
            {
                System.Threading.Thread.Sleep(10);
                Application.DoEvents();
            }
            Require(session.Data.Scenes["q1"].Editor["liveRefresh"] != "0", "top -d schedules live frames at the requested interval");
            Require(session.Data.Scenes["q1"].Mode == "top", "top entered live mode");
            Require(Terminal(window).Text.StartsWith("top - ") && !Terminal(window).Text.Contains("[student@"), "top occupies full terminal");
            Preview(window, "student-top.png");
            TypeKey(window, 'q');
            Require(session.Data.Scenes["q1"].Mode == String.Empty, "top exited live mode");
            Require(Terminal(window).Text.Contains("]$ top -d 0.1\n") && !Terminal(window).Text.Contains("top - "), "live frame does not stay in scrollback");
            Find<ListBox>(window, "Question list").SelectedIndex = 1;
            Require(session.Data.Text["q1/b"] == "第二小题", "text flushed before changing questions");
            Require(Terminal(window).Text.StartsWith("[candidate@rocky-lab "), "prompt uses simulated machine identity");
            Find<StudentTextBox>(window, "(1) written answer").Text = "Bonus";
            Click(window, "Exam instructions");
            Require(All(window).OfType<Label>().Any(label => label.Text == "Complete both parts of each question."), "instructions screen");
            Click(window, "Back to questions");
            Require(Find<StudentTextBox>(window, "(1) written answer").Text == "Bonus", "returned to current question");
            Invoke(window, "TrackFocus", true);
            Invoke(window, "TrackFocus", false);
            Secure.Close(session);
            return session.Data.Attempt;
        }
    }

    private static void ResumeAndSeal(string path, string attempt, string deadline)
    {
        string answerPath;
        using (var window = OpenWindow(path))
        {
            Find<StudentTextBox>(window, "Student ID").Text = "2026001";
            Find<StudentTextBox>(window, "Name").Text = "Test学生";
            Find<StudentSecretBox>(window, "Exam password").Text = Password;
            Click(window, "Resume attempt");
            var session = GetSession(window);
            Require(session.Data.Attempt == attempt && session.Data.Deadline == deadline && session.Data.Current == "q2",
                "resume keeps identity, deadline and current question");
            Require(Find<StudentTextBox>(window, "(1) written answer").Text == "Bonus", "restored answer editor");
            var questions = Find<ListBox>(window, "Question list");
            questions.SelectedIndex = 0;
            Require(Find<StudentTextBox>(window, "(2) written answer").Text == "第二小题" && Find<StudentTextBox>(window, "(1) written answer").Text == "smoke-test，中文回答", "both answers restored without switching parts");
            PressKey(window, Keys.Up);
            Require(Terminal(window).Text.EndsWith("]$ top -d 0.1", StringComparison.Ordinal), "restored terminal history");
            questions.SelectedIndex = 1;

            session.Stored.Elapsed = TimeSpan.FromMinutes(session.Exam.Minutes).Ticks;
            Invoke(window, "OnExamTick");
            answerPath = session.AnswerPath;
            RequireStudentLease(path, true);
            Require(File.Exists(answerPath) && Path.GetExtension(answerPath) == ".examanswer", "timed sealed artifact");
            Require(Find<TextBox>(window, "Submission email address").Text == "course@example.org", "submission email instructions");
            Require(!All(window).OfType<StudentTextBox>().Any(), "exam inputs removed after seal");
            Require(All(window).OfType<Label>().Any(label => label.Text == session.Exam.Title) &&
                !All(window).OfType<Label>().Any(label => label.Text.Contains("validation package")), "mode-neutral receipt view");
            Secure.Close(session);
        }

        var sealedAnswer = Secure.ReadAnswer(answerPath, Path.Combine(path, "teacher.key"));
        Require(sealedAnswer.Text["q1/a"] == "smoke-test，中文回答", "sealed text readback");
        Require(sealedAnswer.Text["q1/b"] == "第二小题", "second sealed answer independent of first");
        Require(sealedAnswer.Events.Any(record => record.Kind == "command" && record.Question == "q1" && record.Part == "" && record.Input == "top -d 0.1"), "shared terminal evidence belongs to the question");
        Require(new[] { "focus", "blur" }.All(kind => sealedAnswer.Events.Any(record => record.Kind == kind && record.Question == "q2")),
            "window focus changes survive sealed readback in both modes");
    }

    private static void SubmitManually(string path, bool validation)
    {
        Directory.CreateDirectory(path);
        InstallStudentFiles(path);
        var paper = Fixture();
        paper.ShowPoints = false;
        var longPrompt = String.Concat(Enumerable.Repeat("查看输出并解释结果。", 18)) + "\n记录最后一项。";
        paper.Questions[0].Parts[1].Prompt = longPrompt;
        Secure.Publish(paper, Password, path, validation);
        string sealedPath;
        using (var window = OpenWindow(path))
        {
            Find<StudentTextBox>(window, "Student ID").Text = "2026002";
            Find<StudentTextBox>(window, "Name").Text = "手动提交学生";
            Find<StudentSecretBox>(window, "Exam password").Text = Password;
            Click(window, "Start exam");
            CheckPartPrompt(window, "(1)", "Run a shell command and describe the result.", "");
            CheckPartPrompt(window, "(2)", longPrompt, "");
            var prompt = Find<StudentTextBox>(window, "(2) prompt");
            var last = prompt.GetPositionFromCharIndex(prompt.TextLength - 1);
            Require(last.Y > prompt.Font.Height && last.Y + prompt.Font.Height <= prompt.ClientSize.Height, "wrapped multiline prompt fits its row");
            var session = GetSession(window);
            const string accepted = "echo accepted >> /persistence.txt";
            const string blocked = "echo blocked >> /persistence.txt";
            var answerInput = Find<StudentTextBox>(window, "(1) written answer");
            using (var file = new FileStream(session.StatePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Command(window, accepted);
                Require(All(window).OfType<Label>().Any(label => label.Text.Contains("Action applied")) &&
                    Terminal(window).Text.Contains("]$ " + accepted + "\n"), "applied command enters scrollback with pending write status");
                Command(window, blocked);
                Require(All(window).OfType<Label>().Any(label => label.Text.Contains("Action not applied")) &&
                    Terminal(window).Text.EndsWith(blocked, StringComparison.Ordinal) &&
                    session.Data.Scenes["q1"].Files["/persistence.txt"].Text == "accepted\n", "blocked command remains a draft");
                answerInput.Text = "try editing before retry";
                Require(answerInput.Text == "", "unaccepted text does not replace the pending checkpoint");
            }
            Click(window, "Retry save");
            Require(!session.NeedsSave && session.Data.Events.Count(item => item.Input == accepted) == 1 &&
                session.Data.Scenes["q1"].Files["/persistence.txt"].Text == "accepted\n" &&
                !All(window).OfType<Button>().Single(button => button.Text == "Retry save").Visible,
                "manual retry saves the original operation once and clears its status");
            PressKey(window, Keys.Enter);
            Require(session.Data.Events.Count(item => item.Input == blocked) == 1 &&
                session.Data.Scenes["q1"].Files["/persistence.txt"].Text == "accepted\nblocked\n", "explicitly resubmitting the draft executes it once");
            answerInput.Text = "提交前即时作答";
            expectedConfirmation = "Submit exam";
            Click(window, "Submit exam");
            Require(expectedConfirmation == null, "manual submit confirmation");
            sealedPath = session.AnswerPath;
            Require(File.Exists(sealedPath) && session.Data.Reason == "manual", "manually sealed file");
            Require(session.Data.Text["q1/a"] == "提交前即时作答", "pending text included in manual seal");
            Click(window, "Close");
        }
        var archived = Secure.ReadAnswer(sealedPath, Path.Combine(path, "teacher.key"));
        Require(!archived.Paper.ShowPoints && archived.Paper.Questions[0].Parts[0].Points == 3, "hidden scores retained for the teacher");
        using (var window = OpenWindow(path))
        {
            Find<StudentTextBox>(window, "Student ID").Text = "2026002";
            Find<StudentTextBox>(window, "Name").Text = "手动提交学生";
            Find<StudentSecretBox>(window, "Exam password").Text = Password;
            Click(window, "Resume attempt");
            Require(Find<TextBox>(window, "Submission file path").Text == sealedPath, "same artifact on sealed reopen");
            Click(window, "Close");
        }
    }

    private static void CheckPartPrompt(Control window, string number, string body, string points)
    {
        var prompt = Find<StudentTextBox>(window, number + " prompt");
        Require(prompt.Text == number + " " + body + points && prompt.ReadOnly, "single inline prompt with configured score visibility");
        foreach (int index in new[] { 0, number.Length, prompt.TextLength - 1 })
        {
            prompt.Select(index, 1);
            using (var style = prompt.SelectionFont)
            {
                Require(style != null && Math.Abs(style.SizeInPoints - window.Font.SizeInPoints) < 0.1f &&
                    style.Bold == (index < number.Length || index >= number.Length + 1 + body.Length),
                    "inline style at " + index + ": " + style + ", expected body size " + window.Font.SizeInPoints);
            }
        }
        prompt.Select(0, 0);
    }

    private static void Require(bool result, string context)
    {
        if (!result) throw new InvalidOperationException("Failed: " + context);
    }

    private static IEnumerable<Control> All(Control root)
    {
        foreach (Control control in root.Controls)
        {
            yield return control;
            foreach (var child in All(control)) yield return child;
        }
    }

    private static T Find<T>(Control root, string name) where T : Control
    {
        return All(root).OfType<T>().Single(control => control.AccessibleName == name);
    }

    private static void Click(Control root, string text)
    {
        All(root).OfType<Button>().Single(button => button.Text == text).PerformClick();
        Application.DoEvents();
        Require(unexpectedDialog == null, unexpectedDialog);
    }

    private static Session GetSession(StudentWindow window)
    {
        return (Session)typeof(StudentWindow).GetField("session", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(window);
    }

    private static void Invoke(Control control, string name, params object[] args)
    {
        control.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(control, args);
        Application.DoEvents();
    }

    private sealed class TranscriptWrites : NativeWindow
    {
        internal int FullReplacements;

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == 0x000C) FullReplacements++; // WM_SETTEXT replaces the entire native buffer.
            base.WndProc(ref message);
        }
    }

    private static void CheckScrollback(StudentWindow window, StudentTerminal terminal)
    {
        Command(window, "cat /long-output.txt");
        Require(terminal.Text.Contains("output row 1800"), "last line of long output reaches the screen buffer");
        var writes = new TranscriptWrites();
        writes.AssignHandle(terminal.Handle);
        try
        {
            for (int i = 0; i < 4; i++)
            {
                Command(window, "echo follow-" + i);
                var caret = terminal.GetPositionFromCharIndex(terminal.SelectionStart);
                Require(terminal.GetCharIndexFromPosition(Point.Empty) > 0 && caret.Y >= 0 &&
                    caret.Y + terminal.Font.Height <= terminal.ClientSize.Height + 2, "viewport follows the active prompt after overflow");
            }
            PressKey(window, Keys.Up);
            Require(terminal.Text.EndsWith("echo follow-3") && writes.FullReplacements == 0, "history recall and new lines keep the native scrollback");
            PressKey(window, Keys.Control | Keys.U);
            PressKey(window, Keys.Enter);
            Require(terminal.Text.Contains("follow-3") && terminal.Text.EndsWith("]$ "), "blank Enter advances to the next prompt");
            PressKey(window, Keys.Control | Keys.L);
            Require(!terminal.Text.Contains("follow-3") && terminal.Text.EndsWith("]$ "), "clear screen starts fresh at the prompt");
            terminal.Focus();
            TypeText(window, new string('x', 2500));
            TypeKey(window, 'z');
            var end = terminal.GetPositionFromCharIndex(terminal.SelectionStart);
            Require(terminal.GetCharIndexFromPosition(Point.Empty) > 0 && terminal.Text.EndsWith("xz") &&
                end.Y >= 0 && end.Y + terminal.Font.Height <= terminal.ClientSize.Height + 2, "a command wrapping across screens keeps the insertion point visible");
            PressKey(window, Keys.Control | Keys.U);
        }
        finally { writes.ReleaseHandle(); }
    }

    private static void Command(StudentWindow window, string command)
    {
        Terminal(window).Select(Terminal(window).TextLength, 0);
        TypeText(window, command);
        PressKey(window, Keys.Enter);
    }

    private static void PasteToTerminal(StudentTerminal terminal, string text)
    {
        typeof(StudentTextBox).GetField("examClipboard", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, text);
        terminal.ContextMenuStrip.Items[2].PerformClick();
        Application.DoEvents();
    }

    private static void CheckPasteLimits(StudentWindow window, StudentTerminal terminal, Session session)
    {
        const string emoji = "\U0001f642";
        int promptEnd = terminal.TextLength;
        string shellPrefix = new string('x', 4095);
        terminal.Select(promptEnd, 0);
        PasteToTerminal(terminal, shellPrefix + emoji);
        Require(terminal.Text.Substring(promptEnd) == shellPrefix, "shell paste trims a complete character at its capacity");
        terminal.Select(promptEnd, terminal.TextLength - promptEnd);
        PasteToTerminal(terminal, shellPrefix.Substring(1) + emoji);
        Require(terminal.Text.Substring(promptEnd) == shellPrefix.Substring(1) + emoji, "shell paste keeps a full character that fits");
        terminal.Select(promptEnd, terminal.TextLength - promptEnd);
        terminal.SelectedText = "";

        var scene = session.Data.Scenes["q1"];
        Command(window, "vim paste-check.txt");
        TypeKey(window, 'i');
        string vimPrefix = new string('v', 65535);
        PasteToTerminal(terminal, vimPrefix + emoji);
        TypeKey(window, 'z');
        Require(!session.WriteFailed && scene.Editor["buffer"] == vimPrefix + "z",
            "Vim paste at a surrogate boundary preserves the prefix and the next keystroke is saved");
        PressKey(window, Keys.Escape);
        TypeText(window, ":q!");
        PressKey(window, Keys.Enter);

        Command(window, "vim paste-check.txt");
        TypeKey(window, 'i');
        vimPrefix = new string('v', 65533);
        PasteToTerminal(terminal, vimPrefix + "<Esc>");
        Require(!session.WriteFailed && scene.Editor["buffer"] == vimPrefix,
            "Vim paste trims an entire literal escape at its capacity");
        PasteToTerminal(terminal, "<Esc>" + emoji);
        Require(!session.WriteFailed && scene.Editor["buffer"] == vimPrefix + "<Esc>" + emoji,
            "Vim pastes complete escaped symbols and non-BMP characters literally");
        PressKey(window, Keys.Escape);
        TypeText(window, ":q!");
        PressKey(window, Keys.Enter);
        StudentTextBox.ClearExamClipboard();
    }

    private static void TypeKey(StudentWindow window, char key)
    {
        SendMessage(Terminal(window).Handle, 0x0102, new IntPtr(key), IntPtr.Zero);
    }

    private static void PressKey(StudentWindow window, Keys key)
    {
        var terminal = Terminal(window);
        var message = Message.Create(terminal.Handle, 0x0100, new IntPtr((int)key), IntPtr.Zero);
        if (!terminal.PreProcessMessage(ref message))
            SendMessage(terminal.Handle, 0x0100, message.WParam, message.LParam);
        Application.DoEvents();
    }

    private static StudentTerminal Terminal(StudentWindow window)
    {
        return Find<StudentTerminal>(window, "Rocky Linux terminal");
    }

    private static void TypeText(StudentWindow window, string text)
    {
        foreach (var key in text) TypeKey(window, key);
    }

    private static Color ColorOfLast(StudentTerminal terminal, string text)
    {
        terminal.Select(terminal.Text.LastIndexOf(text, StringComparison.Ordinal), text.Length);
        return terminal.SelectionColor;
    }

    private static void Preview(StudentWindow window, string name)
    {
        var folder = Environment.GetEnvironmentVariable("LINUXEXAM_PREVIEW_DIR");
        if (String.IsNullOrEmpty(folder)) return;
        Directory.CreateDirectory(folder);
        using (var image = new Bitmap(window.Width, window.Height))
        {
            window.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size));
            image.Save(Path.Combine(folder, name), System.Drawing.Imaging.ImageFormat.Png);
        }
    }
}
