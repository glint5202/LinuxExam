using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace LinuxExam
{
    public static class StudentUI
    {
        public static void Start(string baseDir)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new StudentWindow(baseDir));
        }
    }

    internal class StudentTextBox : RichTextBox
    {
        private static string examClipboard = String.Empty;
        public Func<Keys, bool> SpecialKey { get; set; }
        public Action<string> ExamPaste { get; set; }
        public bool DisableCut { get; set; }

        public StudentTextBox()
        {
            AcceptsTab = false;
            AutoWordSelection = false;
            DetectUrls = false;
            EnableAutoDragDrop = false;
            AllowDrop = false;
            ShortcutsEnabled = true;
            BorderStyle = BorderStyle.FixedSingle;
            BackColor = Color.White;
            var menu = new ContextMenuStrip();
            menu.Items.Add("Copy to exam clipboard", null, delegate { CopyWithinExam(false); });
            menu.Items.Add("Cut to exam clipboard", null, delegate { CopyWithinExam(true); });
            menu.Items.Add("Paste from exam clipboard", null, delegate { PasteWithinExam(); });
            menu.Items.Add("Select all", null, delegate { SelectAll(); });
            menu.Opening += delegate
            {
                menu.Items[0].Enabled = SelectionLength > 0;
                menu.Items[1].Enabled = !DisableCut && !ReadOnly && SelectionLength > 0;
                menu.Items[2].Enabled = (ExamPaste != null || !ReadOnly) && examClipboard.Length > 0;
                menu.Items[3].Enabled = TextLength > 0;
            };
            ContextMenuStrip = menu;
            Disposed += delegate { menu.Dispose(); };
        }

        public static void ClearExamClipboard()
        {
            examClipboard = String.Empty;
        }

        private void CopyWithinExam(bool cut)
        {
            if (SelectionLength == 0 || (cut && (DisableCut || ReadOnly))) return;
            examClipboard = SelectedText;
            if (cut) SelectedText = String.Empty;
        }

        private void PasteWithinExam()
        {
            if (examClipboard.Length == 0) return;
            if (ExamPaste != null) { ExamPaste(examClipboard); return; }
            if (ReadOnly) return;
            var value = Multiline ? examClipboard : examClipboard.Replace("\r", String.Empty).Replace('\n', ' ');
            var space = MaxLength - TextLength + SelectionLength;
            if (space > 0) SelectedText = PastePrefix(value, space);
        }

        protected static string PastePrefix(string text, int available)
        {
            if (text.Length <= available) return text;
            if (Char.IsSurrogatePair(text, available - 1)) available--;
            return text.Substring(0, available);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (SpecialKey != null && SpecialKey(keyData)) return true;
            switch (keyData)
            {
                case Keys.Control | Keys.C:
                case Keys.Control | Keys.Shift | Keys.C:
                case Keys.Control | Keys.Insert:
                    CopyWithinExam(false);
                    return true;
                case Keys.Control | Keys.X:
                case Keys.Shift | Keys.Delete:
                    CopyWithinExam(true);
                    return true;
                case Keys.Control | Keys.V:
                case Keys.Control | Keys.Shift | Keys.V:
                case Keys.Shift | Keys.Insert:
                    PasteWithinExam();
                    return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void WndProc(ref Message message)
        {
            const int copy = 0x0301, cut = 0x0300, paste = 0x0302, pasteSpecial = 0x0440;
            switch (message.Msg)
            {
                case copy: CopyWithinExam(false); return;
                case cut: CopyWithinExam(true); return;
                case paste: PasteWithinExam(); return;
                case pasteSpecial: return;
            }
            base.WndProc(ref message);
        }
    }

    internal sealed class StudentSecretBox : TextBox
    {
        public StudentSecretBox()
        {
            AllowDrop = false;
            MaxLength = 240;
        }
    }

    internal sealed class StudentTerminal : StudentTextBox
    {
        private static readonly Color Paper = Color.FromArgb(20, 20, 22);
        private static readonly Color TextInk = Color.FromArgb(236, 234, 233);
        private static readonly Color Green = Color.FromArgb(132, 221, 121);
        private static readonly Color Blue = Color.FromArgb(120, 176, 255);
        private static readonly Color Red = Color.FromArgb(255, 130, 127);
        private static readonly Color Dim = Color.FromArgb(172, 172, 179);
        private static readonly Regex LongListing = new Regex(@"^([d-])[rwxsStT-]{9} +\d+ +student +student +\S+ +(.+)$");
        private readonly Scene scene;
        private readonly Func<IEnumerable<Record>> commands;
        private int promptEnd;
        private int historyIndex = -1;
        private string historyDraft = "";
        private string waitingCompletion;
        private int waitingCaret;
        private readonly Dictionary<int, string> localOutput = new Dictionary<int, string>();
        private int clearedCommands;
        private int renderedCommands = -1;
        private int shellTailStart;
        private const int ScrollbackLimit = 20000;
        private string renderedMode = "";
        private bool renderingLive;
        private bool composing;
        private char pendingSurrogate;
        public Func<string, bool> Execute { get; set; }
        public Action<string> SendKey { get; set; }
        public Action ToggleExpansion { get; set; }
        public Action FocusAnswer { get; set; }

        [DllImport("imm32.dll")]
        private static extern IntPtr ImmGetContext(IntPtr window);
        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")]
        private static extern bool RedrawWindow(IntPtr window, IntPtr rect, IntPtr region, uint flags);
        [DllImport("imm32.dll")]
        private static extern bool ImmReleaseContext(IntPtr window, IntPtr context);
        [DllImport("imm32.dll", CharSet = CharSet.Unicode)]
        private static extern int ImmGetCompositionString(IntPtr context, uint index, byte[] buffer, uint bufferLength);

        public StudentTerminal(Scene scene, Font font, Func<IEnumerable<Record>> commands)
        {
            this.scene = scene;
            this.commands = commands;
            AccessibleName = "Rocky Linux terminal";
            AccessibleDescription = "Enter runs a command, Tab completes it, Up/Down browse history, F6 switches to written answers, F11 expands or restores the terminal.";
            Name = "ExamTerminal";
            Dock = DockStyle.Fill;
            Font = font;
            Margin = Padding.Empty;
            BorderStyle = BorderStyle.None;
            ForeColor = TextInk;
            BackColor = Paper;
            HideSelection = false;
            AcceptsTab = true;
            DisableCut = true;
            ExamPaste = PasteAtCursor;
            SpecialKey = HandleKey;
        }

        private string Prompt()
        {
            return Prompt(scene.Cwd);
        }

        private string Prompt(string path)
        {
            string user;
            if (!scene.Env.TryGetValue("USER", out user) || String.IsNullOrEmpty(user)) user = "student";
            string home;
            if (!scene.Env.TryGetValue("HOME", out home)) home = "/home/student";
            var name = path == "/" ? "/" : path.Substring(path.LastIndexOf('/') + 1);
            return "[" + user + "@" + scene.Machine.Hostname + " " + (path == home ? "~" : name) + "]$ ";
        }

        private sealed class Span
        {
            public int Start;
            public int Length;
            public Color Foreground;
            public Color Background;
        }

        private sealed class Display
        {
            public readonly StringBuilder Text = new StringBuilder();
            public readonly List<Span> Colors = new List<Span>();

            public void Add(string value, Color color)
            {
                int start = Text.Length;
                foreach (char c in value)
                {
                    if (c == '\n' || c == '\t' || !Char.IsControl(c)) Text.Append(c);
                }
                Mark(start, Text.Length - start, color, Paper);
            }

            public void Mark(int start, int length, Color foreground, Color background)
            {
                if (length > 0 && (foreground != TextInk || background != Paper))
                    Colors.Add(new Span { Start = start, Length = length, Foreground = foreground, Background = background });
            }
        }

        private static bool WasInteractive(Record record)
        {
            if (record.Status != 0) return false;
            var argv = record.Input.Split((char[])null, StringSplitOptions.RemoveEmptyEntries).ToList();
            return argv.Count > 0 && (argv[0] == "vim" || argv[0] == "vi" || Programs.IsLiveCommand(argv));
        }

        private Color ListingColor(string line, string cwd, ref string directory, out int start)
        {
            start = 0;
            if (line.Length == 0 || line.Length > 4096 || line.IndexOf('\0') >= 0) return TextInk;
            var longItem = LongListing.Match(line);
            if (longItem.Success)
            {
                start = longItem.Groups[2].Index;
                return line[0] == 'd' ? Blue : (line[3] == 'x' || line[3] == 's') ? Green : TextInk;
            }
            var fullPath = line.StartsWith("/") ? line : directory.TrimEnd('/') + "/" + line;
            var candidate = fullPath.Length <= 4096 ? Shell.Path(scene, fullPath) : "";
            Node node;
            if (scene.Files.TryGetValue(candidate, out node)) return node.Dir ? Blue : node.Executable ? Green : TextInk;
            if (line.EndsWith(":", StringComparison.Ordinal))
            {
                var operand = line.Substring(0, line.Length - 1);
                var target = operand.StartsWith("/") ? operand : cwd.TrimEnd('/') + "/" + operand;
                if (target.Length > 0 && target.Length <= 4096) directory = Shell.Path(scene, target);
                return Blue;
            }
            var matches = scene.Files.Where(pair => pair.Key.EndsWith("/" + line, StringComparison.Ordinal))
                .Select(pair => pair.Value.Dir ? Blue : pair.Value.Executable ? Green : TextInk).Distinct().Take(2).ToArray();
            return matches.Length == 1 ? matches[0] : TextInk;
        }

        private int ScrollbackStart(List<Record> all)
        {
            var size = 0;
            var first = all.Count;
            while (first > clearedCommands && size < ScrollbackLimit)
            {
                var record = all[first - 1];
                if (record.Status == 0 && record.Input.Trim() == "clear") break;
                size += record.Input.Length + (record.Output ?? "").Length + 35;
                first--;
            }
            return first;
        }

        private Display Transcript(List<Record> all, int first)
        {
            var result = new Display();
            for (int i = first; i < all.Count; i++)
            {
                string local;
                if (localOutput.TryGetValue(i, out local)) result.Add(local, Dim);
                var record = all[i];
                result.Add(Prompt(record.Cwd ?? "/"), Green);
                result.Add(record.Input + "\n", TextInk);
                if (String.IsNullOrEmpty(record.Output) || WasInteractive(record)) continue;
                var output = record.Output;
                if (output.Length > ScrollbackLimit) output = "…\n" + output.Substring(output.Length - ScrollbackLimit);
                if (record.Status == 0 && Regex.IsMatch(record.Input, @"^\s*ls(?:\s|$)") &&
                    !Regex.IsMatch(record.Input, @"(?<!\S)--color=never(?=\s|$)") &&
                    record.Input.IndexOfAny(new[] { '|', '>', '<', ';' }) < 0)
                {
                    var directory = record.Cwd;
                    foreach (var line in output.TrimEnd('\r', '\n').Split('\n'))
                    {
                        int marker;
                        var color = ListingColor(line.TrimEnd('\r'), record.Cwd, ref directory, out marker);
                        result.Add(line.Substring(0, marker), TextInk);
                        result.Add(line.Substring(marker) + "\n", color);
                    }
                }
                else result.Add(output.TrimEnd('\r', '\n') + "\n", record.Status == 0 ? TextInk : Red);
            }
            return result;
        }

        private void EchoToScreen(string text)
        {
            var index = commands().Count();
            string previous;
            localOutput.TryGetValue(index, out previous);
            var value = previous + text;
            localOutput[index] = value.Length > 6000 ? value.Substring(value.Length - 6000) : value;
            if (localOutput.Count > 128) localOutput.Remove(localOutput.Keys.Min());
        }

        private void ApplyDisplay(Display display, int cursor, bool protect, int start = 0)
        {
            if (start == 0)
                Text = display.Text.ToString();
            else
            {
                Select(start, TextLength - start);
                SelectionProtected = false;
                SelectedText = display.Text.ToString();
            }
            Select(start, TextLength - start);
            SelectionProtected = false;
            SelectionColor = TextInk;
            SelectionBackColor = Paper;
            foreach (var span in display.Colors)
            {
                Select(start + span.Start, span.Length);
                SelectionColor = span.Foreground;
                SelectionBackColor = span.Background;
            }
            if (protect)
            {
                Select(start, promptEnd - start);
                SelectionProtected = true;
                Select(TextLength, 0);
                SelectionProtected = false;
                SelectionColor = TextInk;
                SelectionBackColor = Paper;
            }
            Select(cursor, 0);
            ClearUndo();
        }

        private string CurrentLine()
        {
            return Text.Substring(promptEnd);
        }

        private void RenderShell(string command, int caret)
        {
            var all = commands().ToList();
            // Keep the native scrollback intact when appending commands. Rebuild only
            // for a mode switch, a clear, or a periodic trim of the display buffer.
            bool rebuild = renderedMode != "" || renderedCommands < 0 || shellTailStart > ScrollbackLimit * 2 ||
                all.Skip(Math.Max(0, renderedCommands)).Any(r => r.Status == 0 && r.Input.Trim() == "clear");
            int start = rebuild ? 0 : shellTailStart;
            var display = Transcript(all, rebuild ? ScrollbackStart(all) : renderedCommands);
            shellTailStart = start + display.Text.Length;
            renderedCommands = all.Count;
            string local;
            if (localOutput.TryGetValue(all.Count, out local)) display.Add(local, Dim);
            display.Add(Prompt(), Green);
            promptEnd = start + display.Text.Length;
            display.Add(command, TextInk);

            renderedMode = "";
            ReadOnly = false;
            WordWrap = true;
            ScrollBars = RichTextBoxScrollBars.Vertical;
            ImeMode = ImeMode.Inherit;
            MaxLength = promptEnd + 4096;
            // RichEdit scrolls its selection into view during formatting. Paint only
            // the finished frame, including the scrollbar's final thumb position.
            const int WM_SETREDRAW = 0x000B, EM_SCROLLCARET = 0x00B7, WM_VSCROLL = 0x0115, SB_BOTTOM = 7;
            bool visible = Visible;
            if (visible) SendMessage(Handle, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
            try
            {
                ApplyDisplay(display, promptEnd + caret, true, start);
                if (caret == command.Length) SendMessage(Handle, WM_VSCROLL, new IntPtr(SB_BOTTOM), IntPtr.Zero);
                else SendMessage(Handle, EM_SCROLLCARET, IntPtr.Zero, IntPtr.Zero);
            }
            finally
            {
                if (visible)
                {
                    SendMessage(Handle, WM_SETREDRAW, new IntPtr(1), IntPtr.Zero);
                    RedrawWindow(Handle, IntPtr.Zero, IntPtr.Zero, 0x0401); // RDW_FRAME | RDW_INVALIDATE
                }
            }
        }

        public void UpdateFromScene()
        {
            if (scene.Mode.Length == 0) RenderShell("", 0);
            else RenderLive();
        }

        private bool VimAcceptsText()
        {
            string mode;
            return scene.Mode == "vim" && scene.Editor.TryGetValue("mode", out mode) && (mode == "insert" || mode == "command" || mode == "search");
        }

        public void RenderLive()
        {
            if (renderingLive || composing || IsDisposed || scene.Mode.Length == 0) return;
            // Changing RichEdit styles can recreate its handle and raise Resize synchronously.
            renderingLive = true;
            try { RenderLiveScene(); }
            finally { renderingLive = false; }
        }

        private void RenderLiveScene()
        {
            renderedMode = scene.Mode;
            bool textEntry = VimAcceptsText();
            ReadOnly = !textEntry;
            ImeMode = textEntry ? ImeMode.Inherit : ImeMode.Disable;
            WordWrap = false;
            ScrollBars = RichTextBoxScrollBars.None;
            MaxLength = 65536;
            var cell = TextRenderer.MeasureText("M", Font, new Size(100, 100), TextFormatFlags.NoPadding);
            int rows = Math.Max(2, (ClientSize.Height - 3) / cell.Height);
            int columns = Math.Max(1, (ClientSize.Width - 5) / cell.Width);
            if (scene.Mode == "vim")
            {
                RenderVim(rows, columns, cell.Height, textEntry);
                return;
            }
            var display = new Display();
            foreach (var line in Shell.View(scene).TrimEnd('\r', '\n').Split('\n').Take(rows))
            {
                var start = display.Text.Length;
                var header = line.TrimStart().StartsWith("PID ", StringComparison.Ordinal);
                display.Add(line + "\n", line.StartsWith("top - ", StringComparison.Ordinal) ? Green : TextInk);
                if (header) display.Mark(start, display.Text.Length - start - 1, Paper, TextInk);
            }
            ApplyDisplay(display, 0, false);
        }

        private void RenderVim(int rows, int columns, int lineHeight, bool textEntry)
        {
            while (true)
            {
                var viewport = Shell.VimViewport(scene, rows, columns);
                var display = new Display();
                display.Text.Append(viewport.Text);
                if (viewport.StatusStart == display.Text.Length) display.Text.Append(' ');
                var cursor = Math.Max(0, viewport.CursorIndex);
                display.Mark(viewport.StatusStart, display.Text.Length - viewport.StatusStart, Green, Paper);
                if (viewport.CursorLength > 0) display.Mark(cursor, viewport.CursorLength, Paper, TextInk);
                promptEnd = display.Text.Length;
                ApplyDisplay(display, cursor, textEntry);
                // RichEdit can expand rows that use a fallback font. Keep Vim's command line in view.
                int bottom = GetPositionFromCharIndex(viewport.StatusStart).Y + lineHeight;
                int overflow = bottom - ClientSize.Height;
                if (overflow <= 0 || rows == 2) return;
                rows = Math.Max(2, rows - (overflow + lineHeight - 1) / lineHeight);
            }
        }

        protected override void OnResize(EventArgs args)
        {
            base.OnResize(args);
            if (!String.IsNullOrEmpty(renderedMode)) RenderLive();
        }

        private void VimText(string text)
        {
            // Only the terminal itself creates named key notation. Pasted '<Esc>' stays literal.
            const int limit = 65536;
            const string escapedLt = "<lt>";
            text = text.Replace("\r\n", "\n").Replace('\r', '\n');
            var clean = new StringBuilder(Math.Min(text.Length, limit));
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (Char.IsControl(c) && c != '\n' && c != '\t') continue;
                int width = Char.IsSurrogatePair(text, i) ? 2 : 1;
                int keyLength = c == '<' ? escapedLt.Length : width;
                if (keyLength > limit - clean.Length) break;
                if (c == '<') clean.Append(escapedLt);
                else if (width == 1 && Char.IsSurrogate(c)) clean.Append('\ufffd');
                else clean.Append(text, i, width);
                i += width - 1;
            }
            if (clean.Length > 0) Dispatch(clean.ToString());
        }

        private void Dispatch(string key)
        {
            SendKey(key);
            if (!IsDisposed) UpdateFromScene();
        }

        private void PasteAtCursor(string data)
        {
            if (VimAcceptsText()) { VimText(data); return; }
            if (scene.Mode.Length > 0) return;
            if (SelectionStart < promptEnd) Select(TextLength, 0);
            var text = data.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ');
            var available = MaxLength - TextLength + SelectionLength;
            if (available > 0) SelectedText = PastePrefix(text, available);
        }

        private void NavigateHistory(int change)
        {
            var history = commands().Select(record => record.Input).ToList();
            if (history.Count == 0) return;
            if (historyIndex < 0)
            {
                if (change > 0) return;
                historyDraft = CurrentLine();
                historyIndex = history.Count;
            }
            historyIndex = Math.Max(0, Math.Min(history.Count, historyIndex + change));
            var command = historyIndex == history.Count ? historyDraft : history[historyIndex];
            RenderShell(command, command.Length);
        }

        private void CompleteLine()
        {
            var line = CurrentLine();
            int caret = Math.Max(0, SelectionStart - promptEnd);
            var completion = Shell.Complete(scene, line, caret);
            if (completion.Line != line || completion.Caret != caret)
            {
                waitingCompletion = null;
                RenderShell(completion.Line, completion.Caret);
            }
            else if (completion.Candidates.Length > 0 && waitingCompletion == line && waitingCaret == caret)
            {
                EchoToScreen(Prompt() + line + "\n" + String.Join("  ", completion.Candidates) + "\n");
                waitingCompletion = null;
                RenderShell(line, caret);
            }
            else
            {
                waitingCompletion = line;
                waitingCaret = caret;
            }
        }

        private bool HandleKey(Keys key)
        {
            if (composing) return false;
            if (key == Keys.F6) { FocusAnswer(); return true; }
            if (key == Keys.F11) { ToggleExpansion(); return true; }
            if (key == (Keys.Control | Keys.C) && SelectionLength > 0) return false;
            if (scene.Mode.Length > 0)
            {
                string code;
                switch (key)
                {
                    case Keys.Enter: code = "<Enter>"; break;
                    case Keys.Escape: code = "<Esc>"; break;
                    case Keys.Back: code = "<Backspace>"; break;
                    case Keys.Delete: code = "<Delete>"; break;
                    case Keys.Left: code = "<Left>"; break;
                    case Keys.Right: code = "<Right>"; break;
                    case Keys.Up: code = "<Up>"; break;
                    case Keys.Down: code = "<Down>"; break;
                    case Keys.Home: code = "<Home>"; break;
                    case Keys.End: code = "<End>"; break;
                    case Keys.Tab: code = "<Tab>"; break;
                    case Keys.PageUp: code = "<PageUp>"; break;
                    case Keys.PageDown: code = "<PageDown>"; break;
                    case Keys.Control | Keys.C: code = "<Ctrl+C>"; break;
                    case Keys.Control | Keys.R: code = "<C-r>"; break;
                    case Keys.Control | Keys.F: code = "<C-f>"; break;
                    case Keys.Control | Keys.B: code = "<C-b>"; break;
                    default: return false;
                }
                if (scene.Mode == "vim" || key == (Keys.Control | Keys.C)) Dispatch(code);
                return true;
            }
            if (key != Keys.Tab) waitingCompletion = null;
            switch (key)
            {
                case Keys.Enter:
                    var line = CurrentLine();
                    historyIndex = -1;
                    if (String.IsNullOrWhiteSpace(line))
                        EchoToScreen(Prompt() + line + "\n");
                    else if (!Execute(line))
                        return true;
                    if (!IsDisposed) UpdateFromScene();
                    return true;
                case Keys.Back:
                case Keys.Left:
                    return SelectionStart <= promptEnd && SelectionLength == 0;
                case Keys.Home: Select(promptEnd, 0); return true;
                case Keys.End: Select(TextLength, 0); return true;
                case Keys.Up: NavigateHistory(-1); return true;
                case Keys.Down: NavigateHistory(1); return true;
                case Keys.Tab: CompleteLine(); return true;
                case Keys.Control | Keys.C:
                    EchoToScreen(Prompt() + CurrentLine() + "^C\n");
                    historyIndex = -1;
                    RenderShell("", 0);
                    return true;
                case Keys.Control | Keys.L:
                    line = CurrentLine();
                    clearedCommands = commands().Count();
                    renderedCommands = -1;
                    localOutput.Clear();
                    RenderShell(line, line.Length);
                    return true;
                case Keys.Control | Keys.U:
                    line = CurrentLine().Substring(Math.Max(0, SelectionStart - promptEnd));
                    RenderShell(line, 0);
                    return true;
                default: return false;
            }
        }

        protected override void OnKeyDown(KeyEventArgs args)
        {
            if (HandleKey(args.KeyData)) args.SuppressKeyPress = true;
            base.OnKeyDown(args);
        }

        protected override void OnKeyPress(KeyPressEventArgs args)
        {
            if (!Char.IsControl(args.KeyChar))
            {
                if (scene.Mode.Length != 0)
                {
                    args.Handled = true;
                    if (Char.IsHighSurrogate(args.KeyChar)) pendingSurrogate = args.KeyChar;
                    else
                    {
                        var value = (Char.IsLowSurrogate(args.KeyChar) && pendingSurrogate != '\0' ? pendingSurrogate.ToString() : "") + args.KeyChar;
                        pendingSurrogate = '\0';
                        if (scene.Mode == "vim") VimText(value);
                        else if (value == "q" || value == "Q") Dispatch(value);
                    }
                }
                else
                {
                    waitingCompletion = null;
                    if (SelectionStart < promptEnd) Select(TextLength, 0);
                }
            }
            base.OnKeyPress(args);
        }

        protected override void WndProc(ref Message message)
        {
            const int startComposition = 0x010d, endComposition = 0x010e, composition = 0x010f;
            const uint resultString = 0x0800;
            if (message.Msg == startComposition && VimAcceptsText()) composing = true;
            if (message.Msg == endComposition) composing = false;
            if (message.Msg == composition && VimAcceptsText() && (message.LParam.ToInt64() & resultString) != 0)
            {
                var context = ImmGetContext(Handle);
                if (context != IntPtr.Zero)
                {
                    string value = "";
                    try
                    {
                        int size = ImmGetCompositionString(context, resultString, null, 0);
                        if (size > 0)
                        {
                            var bytes = new byte[size];
                            ImmGetCompositionString(context, resultString, bytes, (uint)size);
                            value = Encoding.Unicode.GetString(bytes);
                        }
                    }
                    finally { ImmReleaseContext(Handle, context); }
                    if (value.Length > 0)
                    {
                        composing = false;
                        VimText(value);
                        return;
                    }
                }
            }
            base.WndProc(ref message);
        }
    }

    internal sealed class StudentWindow : Form
    {
        private static readonly Color Ink = Color.FromArgb(30, 42, 54);
        private static readonly Color Muted = Color.FromArgb(77, 94, 110);
        private static readonly Color Accent = Color.FromArgb(12, 95, 103);
        private static readonly Color Surface = Color.FromArgb(240, 245, 246);
        private static readonly Color Navy = Color.FromArgb(19, 34, 48);
        private static readonly Color Alert = Color.FromArgb(170, 59, 37);
        private readonly string baseDir;
        private readonly string packagePath;
        private readonly string workDir;
        private readonly FileStream studentAccess;
        private readonly Panel content;
        private readonly Label caption;
        private readonly Label countdown;
        private readonly Label footer;
        private readonly Button retrySave;
        private readonly Timer timer;
        private readonly Timer textTimer;
        private readonly Font titleFont = new Font("Microsoft YaHei UI", 24f, FontStyle.Bold);
        private readonly Font headingFont = new Font("Microsoft YaHei UI", 14f, FontStyle.Bold);
        private readonly Font bodyFont = new Font("Microsoft YaHei UI", 11f);
        private readonly Font monoFont = new Font("Consolas", 13f);
        private readonly Dictionary<string, StudentTextBox> identityInputs = new Dictionary<string, StudentTextBox>();
        private readonly Dictionary<string, string> lastFocusedParts = new Dictionary<string, string>();
        private List<Field> publicFields;
        private Session session;
        private Panel questionContent;
        private ListBox questionList;
        private StudentSecretBox passwordInput;
        private Label openingStatus;
        private bool validationPackage;
        private bool transition;
        private bool localDialog;
        private bool syncingQuestion;
        private bool pendingAnswers;

        public StudentWindow(string baseDir)
        {
            this.baseDir = baseDir;
            this.packagePath = Path.Combine(baseDir, "exam.package");
            this.workDir = Path.Combine(baseDir, "data");
            Text = "Linux Practical Exam - Student";
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(1110, 820);
            MinimumSize = new Size(760, 570);
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96f, 96f);
            BackColor = Surface;
            ForeColor = Ink;
            Font = bodyFont;
            AllowDrop = false;

            var chrome = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1, BackColor = Surface };
            chrome.RowStyles.Add(new RowStyle(SizeType.Absolute, 64));
            chrome.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            chrome.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
            var bar = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, BackColor = Navy, Padding = new Padding(22, 0, 22, 0), Margin = Padding.Empty };
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 265));
            caption = LabelLine("Linux Practical Exam", Color.White);
            caption.Font = headingFont;
            countdown = LabelLine(String.Empty, Color.White);
            countdown.TextAlign = ContentAlignment.MiddleRight;
            countdown.Font = headingFont;
            bar.Controls.Add(caption, 0, 0);
            bar.Controls.Add(countdown, 1, 0);
            footer = LabelLine("Offline exam", Muted);
            footer.Margin = Padding.Empty;
            retrySave = ActionButton("Retry save", false);
            retrySave.MinimumSize = Size.Empty;
            retrySave.Margin = new Padding(8, 2, 0, 2);
            retrySave.Dock = DockStyle.Fill;
            retrySave.Visible = false;
            retrySave.Click += delegate { OnExamTick(); };
            var status = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1,
                Padding = new Padding(22, 0, 22, 0), Margin = Padding.Empty };
            status.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            status.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            status.Controls.Add(footer, 0, 0);
            status.Controls.Add(retrySave, 1, 0);
            content = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
            chrome.Controls.Add(bar, 0, 0);
            chrome.Controls.Add(content, 0, 1);
            chrome.Controls.Add(status, 0, 2);
            Controls.Add(chrome);

            timer = new Timer { Interval = 1000 };
            timer.Tick += delegate { OnExamTick(); };
            textTimer = new Timer { Interval = 330 };
            textTimer.Tick += delegate { WhileActive(delegate { FlushPending(); }); };
            Shown += delegate { ShowOpening(); };
            Activated += delegate { TrackFocus(true); };
            Deactivate += delegate { TrackFocus(false); };
            FormClosing += OnExamClosing;
            studentAccess = Secure.HoldStudentAccess(baseDir);
        }

        private static Label LabelLine(string text, Color color)
        {
            return new Label { Text = text, ForeColor = color, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        }

        private static Label Paragraph(string text, Color color, Font font)
        {
            return new Label { Text = text ?? String.Empty, ForeColor = color, Font = font, AutoSize = true, UseMnemonic = false, Margin = new Padding(0, 0, 0, 10) };
        }

        private static Button ActionButton(string text, bool primary)
        {
            var button = new Button
            {
                Text = text,
                AutoSize = true,
                MinimumSize = new Size(100, 36),
                FlatStyle = FlatStyle.Flat,
                BackColor = primary ? Accent : Color.White,
                ForeColor = primary ? Color.White : Ink,
                UseVisualStyleBackColor = false,
                Padding = new Padding(9, 0, 9, 0),
                Margin = new Padding(0, 0, 10, 0)
            };
            button.FlatAppearance.BorderColor = primary ? Accent : Color.FromArgb(182, 199, 204);
            return button;
        }

        private static TableLayoutPanel VerticalPanel()
        {
            var panel = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, Margin = Padding.Empty, GrowStyle = TableLayoutPanelGrowStyle.AddRows };
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            return panel;
        }

        private static void AddRow(TableLayoutPanel panel, Control control)
        {
            var row = panel.RowCount++;
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            panel.Controls.Add(control, 0, row);
        }

        private static void AddParagraph(TableLayoutPanel panel, string value, Color color, Font font)
        {
            if (String.IsNullOrWhiteSpace(value)) return;
            var label = Paragraph(value, color, font);
            EventHandler wrap = delegate { label.MaximumSize = new Size(Math.Max(100, panel.ClientSize.Width - 20), 0); };
            panel.SizeChanged += wrap;
            label.Disposed += delegate { panel.SizeChanged -= wrap; };
            wrap(panel, EventArgs.Empty);
            AddRow(panel, label);
        }

        private static FlowLayoutPanel ButtonRow()
        {
            return new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 8, 0, 14), WrapContents = true };
        }

        private StudentTextBox PartPrompt(string number, Part part)
        {
            var prompt = new StudentTextBox
            {
                AccessibleName = number + " prompt", AccessibleRole = AccessibleRole.StaticText,
                ReadOnly = true, TabStop = false, BorderStyle = BorderStyle.None,
                ScrollBars = RichTextBoxScrollBars.None, Dock = DockStyle.Top,
                BackColor = Surface, ForeColor = Ink, Font = bodyFont,
                Margin = new Padding(0, 0, 12, 0)
            };
            prompt.ContentsResized += delegate(object sender, ContentsResizedEventArgs e)
            {
                prompt.Height = e.NewRectangle.Height + 2;
            };
            string points = session.Exam.ShowPoints ? " (" + part.Points.ToString("0.##") + (part.Points == 1 ? " point)" : " points)") : String.Empty;
            prompt.Text = number + " " + part.Prompt.TrimEnd('\r', '\n') + points;
            prompt.SelectAll();
            prompt.SelectionFont = bodyFont;
            using (var bold = new Font(bodyFont, FontStyle.Bold))
            {
                prompt.Select(0, number.Length);
                prompt.SelectionFont = bold;
                if (points.Length > 0)
                {
                    prompt.Select(prompt.TextLength - points.Length, points.Length);
                    prompt.SelectionFont = bold;
                }
            }
            prompt.Select(0, 0);
            return prompt;
        }

        private static StudentTextBox AnswerInput(string name, bool multiline, int height, int maxLength)
        {
            return new StudentTextBox
            {
                AccessibleName = name,
                Multiline = multiline,
                Height = height,
                MaxLength = maxLength,
                Margin = new Padding(0, 0, 0, 14),
                Dock = DockStyle.Top,
                ScrollBars = multiline ? RichTextBoxScrollBars.Vertical : RichTextBoxScrollBars.None
            };
        }

        private static void AddInputLabel(TableLayoutPanel page, string text)
        {
            var label = Paragraph(text, Ink, null);
            label.Margin = new Padding(0, 3, 0, 5);
            AddRow(page, label);
        }

        private void ReplaceContent(Control view)
        {
            content.SuspendLayout();
            while (content.Controls.Count > 0) content.Controls[0].Dispose();
            content.Controls.Add(view);
            content.ResumeLayout();
        }

        private static Panel ScrollPage(TableLayoutPanel layout, int blockPadding)
        {
            var view = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(blockPadding), BackColor = Surface, Margin = Padding.Empty };
            view.Controls.Add(layout);
            return view;
        }

        private void ShowOpening()
        {
            var page = VerticalPanel();
            var intro = Paragraph("Exam sign-in", Ink, titleFont);
            AddRow(page, intro);
            var noticeTitle = Paragraph("Before you start", Ink, headingFont);
            AddRow(page, noticeTitle);
            var notice = new RichTextBox
            {
                AccessibleName = "Teacher's pre-exam instructions", ReadOnly = true, DetectUrls = false, WordWrap = true,
                ScrollBars = RichTextBoxScrollBars.Vertical, BorderStyle = BorderStyle.None,
                Dock = DockStyle.Top, Font = bodyFont, BackColor = Surface, ForeColor = Ink,
                Margin = new Padding(0, 0, 0, 14)
            };
            AddRow(page, notice);
            Action sizeNotice = delegate
            {
                int width = Math.Max(100, page.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 16);
                var size = TextRenderer.MeasureText(notice.Text, notice.Font, new Size(width, Int32.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix);
                notice.Height = Math.Min(8 * notice.Font.Height, Math.Max(notice.Font.Height, size.Height)) + 8;
            };
            page.SizeChanged += delegate { sizeNotice(); };

            var check = ActionButton("Check exam package", false);
            var environment = ActionButton("Check environment", false);
            environment.Click += delegate { ShowEnvironmentReport(); };
            var openingActions = ButtonRow();
            openingActions.Controls.Add(check);
            openingActions.Controls.Add(environment);
            AddRow(page, openingActions);
            openingStatus = Paragraph(String.Empty, Alert, bodyFont);
            EventHandler wrap = delegate { openingStatus.MaximumSize = new Size(Math.Max(100, page.ClientSize.Width - 20), 0); };
            page.SizeChanged += wrap;
            AddRow(page, openingStatus);

            AddParagraph(page, "This program records your registration details, terminal actions, written answers, exam window focus changes and local time (including the time zone). If network time is enabled, it queries Taobao or Tencent Cloud and saves the result with your submission. You can also work offline.", Muted, bodyFont);
            AddParagraph(page, "Your encrypted work is saved in the data folder next to the application. Keep the exam and that folder. After submission, follow the on-screen delivery instructions.", Muted, bodyFont);
            var details = VerticalPanel();
            AddRow(page, details);
            Action load = delegate
            {
                details.SuspendLayout();
                try
                {
                    while (details.Controls.Count > 0) details.Controls[0].Dispose();
                    details.RowStyles.Clear();
                    details.RowCount = 0;
                    identityInputs.Clear();
                    AcceptButton = null;
                    passwordInput = null;
                    noticeTitle.Visible = notice.Visible = false;
                    notice.Clear();
                    string instructions;
                    var summary = Secure.ReadOpening(packagePath, out publicFields, out validationPackage, out instructions);
                    openingStatus.ForeColor = Accent;
                    openingStatus.Text = summary;

                    if (!String.IsNullOrWhiteSpace(instructions))
                    {
                        notice.Text = instructions;
                        notice.Select(0, 0);
                        sizeNotice();
                        noticeTitle.Visible = notice.Visible = true;
                    }
                    foreach (var field in publicFields)
                    {
                        var input = AnswerInput(field.Label, false, 31, 256);
                        input.MaximumSize = new Size(480, 31);
                        identityInputs.Add(field.Id, input);
                        AddInputLabel(details, field.Label + (field.Required ? " (required)" : String.Empty));
                        AddRow(details, input);
                    }

                    AddInputLabel(details, "Exam password");
                    passwordInput = new StudentSecretBox { Dock = DockStyle.Top, Width = 480, MaximumSize = new Size(480, 0), AccessibleName = "Exam password", Margin = new Padding(0, 0, 0, 12) };
                    var keyRow = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Margin = Padding.Empty, MaximumSize = new Size(620, 0) };
                    keyRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                    keyRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                    var copyKey = ActionButton("Copy password", false);
                    copyKey.Enabled = false;
                    passwordInput.TextChanged += delegate { copyKey.Enabled = passwordInput.TextLength > 0; };
                    copyKey.Click += delegate
                    {
                        try { Clipboard.SetText(passwordInput.Text); }
                        catch (System.Runtime.InteropServices.ExternalException) { Warn("System clipboard is busy. Try again."); }
                    };
                    keyRow.Controls.Add(passwordInput, 0, 0);
                    keyRow.Controls.Add(copyKey, 1, 0);
                    AddRow(details, keyRow);
                    var actions = ButtonRow();
                    var start = ActionButton("Start exam", true);
                    var resume = ActionButton("Resume attempt", false);
                    start.Click += delegate { OpenExam(false); };
                    resume.Click += delegate { OpenExam(true); };
                    actions.Controls.Add(start);
                    actions.Controls.Add(resume);
                    AddRow(details, actions);
                    AcceptButton = start;
                }
                catch (Exception error)
                {
                    openingStatus.ForeColor = Alert;
                    openingStatus.Text = "Exam package check failed. Make sure exam.package is next to the student application.\n" + error.Message;
                }
                finally { details.ResumeLayout(); }
            };

            check.Click += delegate { load(); };
            ReplaceContent(ScrollPage(page, 34));
            load();
        }

        private void ShowEnvironmentReport()
        {
            StudentEnvironmentReport report;
            UseWaitCursor = true;
            try { report = StudentEnvironment.Check(baseDir, workDir); }
            finally { UseWaitCursor = false; }

            using (var dialog = new Form
            {
                Text = "Environment check", StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false,
                Size = new Size(720, 620), MinimumSize = new Size(500, 380),
                AutoScaleMode = AutoScaleMode.Dpi, AutoScaleDimensions = new SizeF(96f, 96f),
                BackColor = Surface, ForeColor = Ink, Font = bodyFont
            })
            {
                var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Padding = new Padding(18) };
                layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                var output = new TextBox
                {
                    AccessibleName = "Environment report", Dock = DockStyle.Fill, Multiline = true, ReadOnly = true,
                    ScrollBars = ScrollBars.Vertical, Text = report.ToDisplayText(), BackColor = Color.White, ForeColor = Ink
                };
                var actions = ButtonRow();
                var copy = ActionButton("Copy report", true);
                var close = ActionButton("Close", false);
                close.DialogResult = DialogResult.Cancel;
                var status = Paragraph(String.Empty, Muted, bodyFont);
                status.Margin = new Padding(0, 8, 0, 0);
                copy.Click += delegate
                {
                    try { Clipboard.SetText(output.Text); status.Text = "Report copied."; }
                    catch (ExternalException) { status.Text = "System clipboard is busy. Try again."; }
                };
                actions.Controls.Add(copy);
                actions.Controls.Add(close);
                actions.Controls.Add(status);
                layout.Controls.Add(output, 0, 0);
                layout.Controls.Add(actions, 0, 1);
                dialog.Controls.Add(layout);
                dialog.CancelButton = close;
                dialog.ActiveControl = output;
                output.Select(0, 0);
                dialog.ShowDialog(this);
            }
        }

        private void OpenExam(bool resume)
        {
            if (transition || passwordInput == null) return;
            if (String.IsNullOrWhiteSpace(passwordInput.Text))
            {
                Warn("Enter the exam password.");
                passwordInput.Focus();
                return;
            }
            var identity = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var field in publicFields)
            {
                var value = identityInputs[field.Id].Text.Trim();
                if (field.Required && value.Length == 0)
                {
                    Warn("Please enter " + field.Label + ".");
                    identityInputs[field.Id].Focus();
                    return;
                }
                identity.Add(field.Id, value);
            }
            transition = true;
            UseWaitCursor = true;
            try
            {
                session = resume
                    ? Secure.Resume(packagePath, passwordInput.Text, identity, workDir, validationPackage)
                    : Secure.Open(packagePath, passwordInput.Text, identity, workDir, validationPackage);
                passwordInput.Clear();
                StudentTextBox.ClearExamClipboard();
                AcceptButton = null;
                if (!String.IsNullOrEmpty(session.Data.Submitted))
                {
                    ShowSubmitted(session.AnswerPath);
                    return;
                }
                ShowExam();
                timer.Start();
            }
            catch (Exception error) { Warn(error.Message); }
            finally
            {
                UseWaitCursor = false;
                transition = false;
            }
        }

        private void ShowExam()
        {
            caption.Text = session.Exam.Title;
            footer.Text = "Offline exam - Autosave";
            RefreshCountdown();
            var workspace = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 240));
            workspace.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            var side = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, BackColor = Color.FromArgb(226, 236, 238), Padding = new Padding(14), Margin = Padding.Empty };
            side.RowStyles.Add(new RowStyle(SizeType.Absolute, 43));
            side.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            side.RowStyles.Add(new RowStyle(SizeType.Absolute, 43));
            side.RowStyles.Add(new RowStyle(SizeType.Absolute, 43));
            var navCaption = LabelLine("Questions", Ink);
            navCaption.Font = headingFont;
            side.Controls.Add(navCaption, 0, 0);
            questionList = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, BorderStyle = BorderStyle.None, AccessibleName = "Question list", ItemHeight = 29, DrawMode = DrawMode.OwnerDrawFixed, BackColor = Color.White };
            for (int i = 0; i < session.Exam.Questions.Count; i++)
                questionList.Items.Add("Q" + (i + 1).ToString() + (session.Exam.Questions[i].Bonus ? " - Bonus" : String.Empty));
            questionList.DrawItem += delegate(object sender, DrawItemEventArgs args)
            {
                if (args.Index < 0) return;
                var selected = (args.State & DrawItemState.Selected) != 0;
                using (var brush = new SolidBrush(selected ? Accent : Color.White)) args.Graphics.FillRectangle(brush, args.Bounds);
                var area = args.Bounds;
                area.Inflate(-10, 0);
                TextRenderer.DrawText(args.Graphics, questionList.Items[args.Index].ToString(), questionList.Font, area,
                    selected ? Color.White : Ink, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
                args.DrawFocusRectangle();
            };
            side.Controls.Add(questionList, 0, 1);
            var rules = ActionButton("Exam instructions", false);
            rules.Dock = DockStyle.Fill;
            rules.Margin = new Padding(0, 8, 0, 0);
            rules.Click += delegate { ShowInstructions(); };
            side.Controls.Add(rules, 0, 2);
            var submit = ActionButton("Submit exam", true);
            submit.Dock = DockStyle.Fill;
            submit.Margin = new Padding(0, 8, 0, 0);
            submit.Click += delegate { ConfirmSubmit(); };
            side.Controls.Add(submit, 0, 3);
            questionContent = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
            workspace.Controls.Add(side, 0, 0);
            workspace.Controls.Add(questionContent, 1, 0);
            ReplaceContent(workspace);

            var current = session.Exam.Questions.FindIndex(question => question.Id == session.Data.Current);
            questionList.SelectedIndex = current < 0 ? 0 : current;
            questionList.SelectedIndexChanged += delegate
            {
                if (syncingQuestion || questionList.SelectedIndex < 0) return;
                if (!WhileActive(FlushPending) ||
                    !WhileActive(delegate { Runtime.Select(session, session.Exam.Questions[questionList.SelectedIndex].Id); }, true))
                {
                    if (questionList.IsDisposed) return;
                    syncingQuestion = true;
                    try { questionList.SelectedIndex = session.Exam.Questions.FindIndex(question => question.Id == session.Data.Current); }
                    finally { syncingQuestion = false; }
                    return;
                }
                ShowQuestion(questionList.SelectedIndex);
            };
            questionList.KeyDown += delegate(object sender, KeyEventArgs args)
            {
                if (args.KeyCode != Keys.Enter) return;
                args.SuppressKeyPress = true;
                FocusQuestionTerminal();
            };
            questionList.MouseUp += delegate(object sender, MouseEventArgs args)
            {
                if (args.Button == MouseButtons.Left && questionList.IndexFromPoint(args.Location) >= 0) FocusQuestionTerminal();
            };
            ShowQuestion(questionList.SelectedIndex, true);
        }

        private void FocusQuestionTerminal()
        {
            var terminal = questionContent.Controls.Find("ExamTerminal", true).FirstOrDefault();
            if (terminal != null) terminal.Focus();
        }

        private void ShowInstructions()
        {
            if (!WhileActive(delegate { FlushPending(); })) return;
            var visible = questionList.SelectedIndex;
            var page = VerticalPanel();
            AddParagraph(page, "Exam instructions", Ink, titleFont);
            AddParagraph(page, session.Exam.Instructions, Ink, bodyFont);
            AddParagraph(page, "Duration: " + session.Exam.Minutes.ToString() + " minutes. Your attempt will be sealed automatically when time runs out.", Muted, bodyFont);
            var actions = ButtonRow();
            var back = ActionButton("Back to questions", true);
            back.Click += delegate { if (visible >= 0) ShowQuestion(visible, true); };
            actions.Controls.Add(back);
            AddRow(page, actions);
            ReplaceQuestion(ScrollPage(page, 25));
        }

        private void ReplaceQuestion(Control view)
        {
            questionContent.SuspendLayout();
            while (questionContent.Controls.Count > 0) questionContent.Controls[0].Dispose();
            questionContent.Controls.Add(view);
            questionContent.ResumeLayout();
        }

        private void ShowQuestion(int index, bool focusTerminal = false)
        {
            if (index < 0 || questionContent.IsDisposed) return;
            var question = session.Exam.Questions[index];
            var scene = session.Data.Scenes[question.Id];
            var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterWidth = 7, AccessibleName = "Terminal and question divider" };
            var shell = new StudentTerminal(scene, monoFont, delegate { return Runtime.CommandHistory(session, question.Id); });

            var page = VerticalPanel();
            AddParagraph(page, "Question " + (index + 1).ToString() + (question.Bonus ? " (bonus)" : String.Empty), Ink, headingFont);
            AddParagraph(page, question.Prompt, Ink, bodyFont);

            var answers = new Dictionary<string, StudentTextBox>();
            for (int i = 0; i < question.Parts.Count; i++)
            {
                var part = question.Parts[i];
                var number = "(" + (i + 1).ToString() + ")";
                var row = new TableLayoutPanel
                {
                    Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, RowCount = 1,
                    Margin = new Padding(0, 0, 0, 10)
                };
                row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54));
                row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46));
                row.Controls.Add(PartPrompt(number, part), 0, 0);

                var response = VerticalPanel();
                AddInputLabel(response, "Written answer");
                var answer = AnswerInput(number + " written answer", true, 82, 131072);
                answer.Margin = Padding.Empty;
                var answerKey = question.Id + "/" + part.Id;
                string written;
                if (session.Data.Text.TryGetValue(answerKey, out written)) answer.Text = written;
                answer.Enter += delegate { lastFocusedParts[question.Id] = part.Id; };
                answer.TextChanged += delegate
                {
                    if (transition || session.WriteFailed || session.Remaining <= TimeSpan.Zero || !String.IsNullOrEmpty(session.Data.Submitted))
                    {
                        string previous;
                        session.Data.Text.TryGetValue(answerKey, out previous);
                        previous = previous ?? String.Empty;
                        if (answer.Text != previous)
                        {
                            answer.Text = previous;
                            answer.SelectionStart = previous.Length;
                        }
                        return;
                    }
                    session.Data.Text[answerKey] = answer.Text;
                    session.NeedsSave = true;
                    pendingAnswers = true;
                    textTimer.Stop();
                    textTimer.Start();
                    footer.Text = "Saving written answer...";
                };
                answers.Add(part.Id, answer);
                AddRow(response, answer);
                row.Controls.Add(response, 1, 0);
                AddRow(page, row);
            }
            var details = ScrollPage(page, 12);
            details.AccessibleName = "Current question and written answers";

            var expand = ActionButton("Expand terminal (F11)", false);
            expand.MinimumSize = Size.Empty;
            expand.Margin = new Padding(0, 0, 0, 0);
            var terminalTitle = LabelLine("Simulated Rocky Linux terminal", Color.White);
            terminalTitle.Padding = new Padding(10, 0, 0, 0);
            var terminal = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, BackColor = Navy, Margin = Padding.Empty };
            terminal.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            terminal.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            terminal.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            terminal.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            terminal.Controls.Add(terminalTitle, 0, 0);
            terminal.Controls.Add(expand, 1, 0);
            var terminalScreen = new Panel { Dock = DockStyle.Fill, BackColor = shell.BackColor, Padding = new Padding(8, 5, 6, 3), Margin = Padding.Empty };
            terminalScreen.Controls.Add(shell);
            terminal.Controls.Add(terminalScreen, 0, 1);
            terminal.SetColumnSpan(terminalScreen, 2);
            split.Panel1.Controls.Add(terminal);
            split.Panel2.Controls.Add(details);
            Action toggle = delegate
            {
                shell.Focus();
                split.Panel2Collapsed = !split.Panel2Collapsed;
                expand.Text = split.Panel2Collapsed ? "Restore terminal (F11)" : "Expand terminal (F11)";
            };
            expand.Click += delegate { toggle(); };
            shell.ToggleExpansion = toggle;
            shell.FocusAnswer = delegate
            {
                if (answers.Count == 0) return;
                string lastPart;
                if (!lastFocusedParts.TryGetValue(question.Id, out lastPart)) lastPart = question.Parts[0].Id;
                if (split.Panel2Collapsed) toggle();
                var answer = answers[lastPart];
                details.ScrollControlIntoView(answer);
                answer.Focus();
            };
            foreach (var answer in answers.Values)
            {
                answer.SpecialKey = delegate(Keys key)
                {
                    if (key == Keys.F6) { shell.Focus(); return true; }
                    if (key == Keys.F11) { toggle(); return true; }
                    return false;
                };
            }
            var liveTimer = new Timer();
            Action syncLiveTimer = delegate
            {
                bool live = scene.Mode == "top" || scene.Mode == "nvidia-smi";
                if (live) liveTimer.Interval = Programs.LiveIntervalMilliseconds(scene);
                liveTimer.Enabled = live;
            };
            shell.Execute = delegate(string input)
            {
                if (!WhileActive(FlushPending)) return false;
                bool accepted = WhileActive(delegate { Runtime.Command(session, String.Empty, input); }, true);
                if (accepted && !shell.IsDisposed) syncLiveTimer();
                return accepted;
            };
            shell.SendKey = delegate(string input)
            {
                if (WhileActive(FlushPending) &&
                    WhileActive(delegate { Runtime.Keys(session, String.Empty, input); }, true) && !shell.IsDisposed)
                    syncLiveTimer();
            };
            liveTimer.Tick += delegate
            {
                if (session.WriteFailed || (scene.Mode != "top" && scene.Mode != "nvidia-smi")) return;
                if (WhileActive(delegate { Shell.Refresh(scene); }) && !shell.IsDisposed) shell.RenderLive();
            };
            terminal.Disposed += delegate { liveTimer.Dispose(); };

            ReplaceQuestion(split);
            var usable = split.ClientSize.Height - split.SplitterWidth;
            split.Panel1MinSize = Math.Min(150, usable / 3);
            split.Panel2MinSize = Math.Min(110, usable / 3);
            split.SplitterDistance = Math.Min(usable - split.Panel2MinSize, Math.Max(split.Panel1MinSize, usable / 2));
            shell.UpdateFromScene();
            syncLiveTimer();
            if (focusTerminal) shell.Focus();
        }

        private void FlushPending()
        {
            textTimer.Stop();
            if (!pendingAnswers) return;
            Runtime.PersistOperation(session);
            pendingAnswers = false;
            footer.Text = "Written answer saved";
        }

        private void RefreshCountdown()
        {
            var seconds = Math.Max(0L, (long)Math.Ceiling(session.Remaining.TotalSeconds));
            countdown.ForeColor = seconds < 300 ? Color.FromArgb(255, 194, 149) : Color.White;
            countdown.Text = "Time left: " + String.Format("{0:00}:{1:00}:{2:00}", seconds / 3600, seconds / 60 % 60, seconds % 60);
        }

        private bool WhileActive(Action operation, bool acceptApplied = false)
        {
            if (transition || session == null || !String.IsNullOrEmpty(session.Data.Submitted)) return false;
            if (session.Remaining <= TimeSpan.Zero)
            {
                OnExamTick();
                return false;
            }
            try
            {
                bool recovered = session.WriteFailed;
                operation();
                if (recovered && !session.WriteFailed)
                {
                    footer.Text = "Progress saved";
                    retrySave.Hide();
                }
                return true;
            }
            catch (SessionWriteException error)
            {
                ShowWriteFailure(error.StudentMessage);
                return acceptApplied && error.OperationApplied;
            }
            catch (Exception error)
            {
                footer.Text = "Save or operation failed." + error.Message;
                return false;
            }
        }

        private void OnExamTick()
        {
            if (transition || session == null) return;
            bool recovered = session.WriteFailed;
            try
            {
                RefreshCountdown();
                if (Secure.Tick(session)) ShowSubmitted(session.AnswerPath);
                else if (!session.NeedsSave && (recovered || pendingAnswers))
                {
                    pendingAnswers = false;
                    textTimer.Stop();
                    footer.Text = "Progress saved";
                    retrySave.Hide();
                }
            }
            catch (SessionWriteException error)
            {
                if (!recovered || session.Remaining <= TimeSpan.Zero)
                    ShowWriteFailure("Waiting to save. Keep the program open." + error.Message);
            }
            catch (Exception error) { footer.Text = "Failed to save attempt status." + error.Message; }
        }

        private void ShowWriteFailure(string message)
        {
            footer.Text = message;
            retrySave.Show();
        }

        private void TrackFocus(bool gained)
        {
            if (session == null || transition || localDialog || !String.IsNullOrEmpty(session.Data.Submitted)) return;
            WhileActive(delegate
            {
                FlushPending();
                Runtime.Focus(session, gained);
            });
        }

        private void ConfirmSubmit()
        {
            if (!WhileActive(delegate { FlushPending(); })) return;
            var choice = Confirm("Submitting will lock your answers. Submit this exam now?", "Submit exam");
            if (choice != DialogResult.Yes || transition || !String.IsNullOrEmpty(session.Data.Submitted)) return;
            transition = true;
            UseWaitCursor = true;
            try { ShowSubmitted(Secure.Submit(session, session.Remaining <= TimeSpan.Zero)); }
            catch (SessionWriteException error)
            {
                ShowWriteFailure(error.StudentMessage);
                Warn(error.StudentMessage);
            }
            catch (Exception error) { Warn("Submission failed." + error.Message); }
            finally
            {
                UseWaitCursor = false;
                transition = false;
            }
        }

        private void ShowSubmitted(string answerPath)
        {
            timer.Stop();
            textTimer.Stop();
            pendingAnswers = false;
            StudentTextBox.ClearExamClipboard();
            caption.Text = session.Exam.Title;
            countdown.ForeColor = Color.White;
            countdown.Text = "Submission sealed";
            footer.Text = "Submission saved locally";
            retrySave.Hide();
            var page = VerticalPanel();
            AddParagraph(page, "Submission sealed", Ink, titleFont);
            AddParagraph(page, "Sealed file", Ink, headingFont);
            var answerLocation = new TextBox { ReadOnly = true, Dock = DockStyle.Top, Text = answerPath, AccessibleName = "Submission file path", Margin = new Padding(0, 0, 0, 13) };
            AddRow(page, answerLocation);
            if (!String.IsNullOrWhiteSpace(session.Exam.Email))
            {
                AddParagraph(page, "Attach the submission file to an email addressed to:", Ink, bodyFont);
                var recipient = new TextBox { ReadOnly = true, Dock = DockStyle.Top, Text = session.Exam.Email, AccessibleName = "Submission email address", Margin = new Padding(0, 0, 0, 13) };
                AddRow(page, recipient);
            }
            else AddParagraph(page, "Deliver the submission file as instructed by the proctor.", Ink, bodyFont);
            var actions = ButtonRow();
            var export = ActionButton("Save a copy", true);
            export.Click += delegate { ExportAnswer(answerPath); };
            actions.Controls.Add(export);
            var close = ActionButton("Close", false);
            close.Click += delegate { Close(); };
            actions.Controls.Add(close);
            AddRow(page, actions);
            ReplaceContent(ScrollPage(page, 34));
        }

        private void ExportAnswer(string answerPath)
        {
            var extension = Path.GetExtension(answerPath);
            using (var dialog = new SaveFileDialog { FileName = Path.GetFileName(answerPath), Filter = "Sealed submission (*" + extension + ")|*" + extension, AddExtension = true, DefaultExt = extension.TrimStart('.') })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    if (!String.Equals(Path.GetExtension(dialog.FileName), extension, StringComparison.OrdinalIgnoreCase))
                        throw new IOException("The submission filename must end in " + extension + ".");
                    Secure.SaveAnswerCopy(session, dialog.FileName);
                    footer.Text = "Submission copy saved to " + dialog.FileName;
                }
                catch (Exception error) { Warn("Could not save submission copy." + error.Message); }
            }
        }

        private void OnExamClosing(object sender, FormClosingEventArgs args)
        {
            if (transition)
            {
                args.Cancel = true;
                return;
            }
            if (session == null) return;
            if (session.AnswerPath != null)
            {
                try { Secure.Close(session, true); }
                catch (Exception error)
                {
                    args.Cancel = true;
                    Warn("Could not close the attempt." + error.Message);
                }
                return;
            }
            var result = Confirm("The timer keeps running after you exit. Use the same identity and password to resume. Exit now?", "Save and exit");
            if (result != DialogResult.Yes)
            {
                args.Cancel = true;
                return;
            }
            try
            {
                if (String.IsNullOrEmpty(session.Data.Submitted) && session.Remaining > TimeSpan.Zero) FlushPending();
                Secure.Close(session, true);
            }
            catch (Exception error)
            {
                args.Cancel = true;
                if (error is SessionWriteException) ShowWriteFailure("Waiting to save. Keep the program open." + error.Message);
                Warn("Your work could not be saved. Keep the program open until saving succeeds." + error.Message);
            }
        }

        private void Warn(string message)
        {
            localDialog = true;
            try { MessageBox.Show(this, message, "Student", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            finally { localDialog = false; }
        }

        private DialogResult Confirm(string message, string title)
        {
            localDialog = true;
            try { return MessageBox.Show(this, message, title, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2); }
            finally { localDialog = false; }
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (!disposing) return;
            timer.Dispose();
            textTimer.Dispose();
            titleFont.Dispose();
            headingFont.Dispose();
            bodyFont.Dispose();
            monoFont.Dispose();
            StudentTextBox.ClearExamClipboard();
            if (studentAccess != null) studentAccess.Dispose();
        }
    }
}
