using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]

public sealed class PreviewUiParity : MarshalByRefObject
{
    private delegate bool VisitWindow(IntPtr window, IntPtr unused);
    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")]
    private static extern bool EnumThreadWindows(uint threadId, VisitWindow visitor, IntPtr unused);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, StringBuilder value, int capacity);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr window, StringBuilder value, int capacity);
    [DllImport("user32.dll")]
    private static extern IntPtr GetDlgItem(IntPtr window, int id);
    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    private string confirmation;
    private string unexpectedDialog;

    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            Console.InputEncoding = new UTF8Encoding(false);
            Console.OutputEncoding = new UTF8Encoding(false);
            var executable = Path.GetFullPath(args[0]);
            var settings = new AppDomainSetup { ApplicationBase = Path.GetDirectoryName(executable), ConfigurationFile = executable + ".config" };
            var domain = AppDomain.CreateDomain("published student GUI", null, settings);
            try
            {
                var driver = (PreviewUiParity)domain.CreateInstanceFromAndUnwrap(typeof(PreviewUiParity).Assembly.Location, typeof(PreviewUiParity).FullName);
                foreach (var value in driver.Run(executable, args[1], Console.ReadLine(), Console.ReadLine(), Console.ReadLine(), args.Length > 2 ? args[2] : null))
                    Console.WriteLine(value);
            }
            finally { AppDomain.Unload(domain); }
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    public string[] Run(string executable, string phase, string password, string name, string id, string gate)
    {
        var program = Assembly.LoadFrom(executable);
        var threadId = GetCurrentThreadId();
        Exception failure = null;
        string[] result = null;
        using (var clock = new Timer { Interval = 35 })
        {
            clock.Tick += delegate { DismissDialogs(threadId); };
            EventHandler onIdle = null;
            onIdle = delegate
            {
                if (Application.OpenForms.Count == 0) return;
                Application.Idle -= onIdle;
                clock.Start();
                var window = Application.OpenForms[0];
                window.Opacity = 0;
                window.ShowInTaskbar = false;
                window.Location = new Point(-20000, -20000);
                try { result = Exercise(window, phase, password, name, id, gate); }
                catch (Exception error)
                {
                    failure = error;
                    confirmation = "Save and exit";
                    if (!window.IsDisposed) window.Close();
                    Application.ExitThread();
                }
            };
            Application.Idle += onIdle;
            var exitCode = (int)program.EntryPoint.Invoke(null, new object[] { new string[0] });
            Application.Idle -= onIdle;
            if (failure != null) throw new InvalidOperationException("Student GUI check failed during " + phase, failure);
            Require(exitCode == 0 && result != null, "student.exe returned before completing the test (exit " + exitCode + ")");
            return result;
        }
    }

    private string[] Exercise(Form window, string phase, string password, string name, string id, string gate)
    {
        Find(window, "Name").Text = name;
        Find(window, "Student ID").Text = id;
        Find(window, "Exam password").Text = password;
        Click(window, phase == "submit" ? "Resume attempt" : "Start exam");

        var session = window.GetType().GetField("session", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(window);
        Require(session != null, "GUI did not open the exam session");
        var data = Property(session, "Data");
        string attempt = (string)Property(data, "Attempt");
        string deadline = (string)Property(data, "Deadline");

        if (phase == "start")
        {
            Command(window, "printf gui-written > gui.txt");
            Find(window, "(1) written answer").Text = "PARITY-GUI-TEXT";
            if (gate != null)
            {
                File.WriteAllText(gate + ".ready", attempt);
                var wait = System.Diagnostics.Stopwatch.StartNew();
                while (!File.Exists(gate + ".release") && wait.ElapsedMilliseconds < 20000)
                {
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(20);
                }
                Require(File.Exists(gate + ".release"), "timed out waiting for cleanup checks");
            }
            confirmation = "Save and exit";
            window.Close();
            Require(window.IsDisposed && confirmation == null && unexpectedDialog == null, "GUI did not save and close the attempt");
            return new[] { attempt, deadline };
        }

        if (phase == "submit")
        {
            Require(Find(window, "(1) written answer").Text == "PARITY-STUDENT-TEXT", "GUI did not restore CLI-written text");
            var terminal = (RichTextBox)Find(window, "Rocky Linux terminal");
            Require(terminal.Text.Contains("PARITY-TEMPLATE-OUTPUT"), "GUI did not restore the CLI command transcript");
            Command(window, "cat submission.tsv");
            Require(terminal.Text.Contains("template 中文"), "GUI did not restore the CLI-created virtual file");
            Find(window, "(2) written answer").Text = "PARITY-GUI-SEALED";
        }
        else
        {
            Require(phase == "formal", "unknown test phase");
            Find(window, "(1) written answer").Text = "PARITY-FORMAL-TEXT";
        }

        confirmation = "Submit exam";
        Click(window, "Submit exam");
        var answer = Find(window, "Submission file path").Text;
        Require(confirmation == null && File.Exists(answer) && Path.GetExtension(answer) == ".examanswer", "GUI did not submit an encrypted answer");
        Click(window, "Close");
        return new[] { attempt, deadline, answer };
    }

    private static object Property(object value, string name)
    {
        return value.GetType().GetProperty(name).GetValue(value, null);
    }

    private void DismissDialogs(uint threadId)
    {
        EnumThreadWindows(threadId, delegate(IntPtr window, IntPtr unused)
        {
            var title = new StringBuilder(256);
            GetClassName(window, title, title.Capacity);
            if (title.ToString() != "#32770") return true;
            title.Clear();
            GetWindowText(window, title, title.Capacity);
            var yes = GetDlgItem(window, 6);
            if (confirmation == title.ToString() && yes != IntPtr.Zero)
            {
                confirmation = null;
                PostMessage(yes, 0x00f5, IntPtr.Zero, IntPtr.Zero);
            }
            else
            {
                unexpectedDialog = title.ToString();
                PostMessage(window, 0x0010, IntPtr.Zero, IntPtr.Zero);
            }
            return true;
        }, IntPtr.Zero);
    }

    private void Click(Control root, string label)
    {
        All(root).OfType<Button>().Single(button => button.Text == label).PerformClick();
        Require(unexpectedDialog == null, "Unexpected student dialog: " + unexpectedDialog);
    }

    private static Control Find(Control root, string label)
    {
        return All(root).Single(control => control.AccessibleName == label);
    }

    private static IEnumerable<Control> All(Control root)
    {
        foreach (Control control in root.Controls)
        {
            yield return control;
            foreach (var child in All(control)) yield return child;
        }
    }

    private static void Command(Control root, string command)
    {
        var terminal = (RichTextBox)Find(root, "Rocky Linux terminal");
        terminal.Select(terminal.TextLength, 0);
        foreach (var character in command) SendMessage(terminal.Handle, 0x0102, new IntPtr(character), IntPtr.Zero);
        var enter = Message.Create(terminal.Handle, 0x0100, new IntPtr((int)Keys.Enter), IntPtr.Zero);
        if (!terminal.PreProcessMessage(ref enter)) SendMessage(terminal.Handle, 0x0100, enter.WParam, enter.LParam);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
