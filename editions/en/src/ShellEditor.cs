using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace LinuxExam
{
    public static partial class Shell
    {
        private static void StartVim(Scene scene, string path)
        {
            RequireTraversal(scene, path);
            bool exists = scene.Files.ContainsKey(path);
            string text = exists ? ReadFile(scene, path) : "";
            if (text.Length > MaxText) throw new LimitError("File exceeds the editor text limit.");
            string normalized = text.Replace("\r\n", "\n");
            bool dos = text.Length != normalized.Length &&
                normalized.Count(c => c == '\n') == text.Length - normalized.Length;
            if (!dos) normalized = text;
            string buffer = normalized.EndsWith("\n") ? normalized.Substring(0, normalized.Length - 1) : normalized;
            scene.Editor = new Dictionary<string, string>
            {
                { "mode", "normal" }, { "target", path }, { "buffer", buffer }, { "clean", buffer },
                { "cursor", "0" }, { "line", "" }, { "count", "" }, { "pending", "" },
                { "message", VimFileLabel(scene, path) + (exists ? " " + VimFileSize(text) : " [New File]") },
                { "emptyLine", normalized == "\n" ? "1" : "" }, { "cleanEmptyLine", normalized == "\n" ? "1" : "" },
                { "fileFormat", dos ? "dos" : "unix" }
            };
            scene.Mode = "vim";
        }

        private static void StartLive(Scene scene, List<string> argv)
        {
            scene.Editor = new Dictionary<string, string>
            {
                { "liveCommand", Json.Dump(argv) }, { "liveRefresh", "0" }
            };
            scene.Mode = argv[0];
        }

        private static void FinishMode(Scene scene)
        {
            scene.Mode = "";
            scene.Editor.Clear();
        }

        public static string Refresh(Scene scene)
        {
            if (scene.Mode != "top" && scene.Mode != "nvidia-smi") return View(scene);
            int refresh = Int32.Parse(scene.Editor["liveRefresh"], CultureInfo.InvariantCulture);
            scene.Editor["liveRefresh"] = (refresh + 1).ToString(CultureInfo.InvariantCulture);
            return Programs.Frame(scene);
        }

        public static string View(Scene scene)
        {
            if (scene.Mode == "top" || scene.Mode == "nvidia-smi") return Programs.Frame(scene);
            if (scene.Mode != "vim") return "";
            int top, left;
            return BuildVimViewport(scene, VimInt(scene.Editor, "rows", 24), VimInt(scene.Editor, "columns", 80),
                out top, out left).Text;
        }

        public static string Keys(Scene scene, string keys)
        {
            return Keys(scene, keys, null);
        }

        internal static string Keys(Scene scene, string keys, List<VimActionResult> actions)
        {
            if (scene.Mode == "top" || scene.Mode == "nvidia-smi")
            {
                if (keys == "q" || keys == "Q" || keys == "<Ctrl+C>" || keys == "<C-c>" || keys == "\u0003")
                {
                    FinishMode(scene);
                    return "";
                }
                return Refresh(scene);
            }
            if (scene.Mode != "vim") return "";
            if (keys.Length > MaxText)
            {
                RecordVimAction(actions, "edit", 1, "Key sequence too long.");
                return "Key sequence too long.";
            }
            string message = "";
            string normalized = keys.Replace("\r\n", "\n").Replace('\r', '\n');
            int feedbackBeforeKey = 0;
            try
            {
                for (int i = 0; i < normalized.Length && scene.Mode == "vim"; i++)
                {
                    if (actions != null) feedbackBeforeKey = actions.Count;
                    if (scene.Editor["mode"] == "insert" && !IsVimControl(normalized, i))
                    {
                        int end = i + 1;
                        while (end < normalized.Length && !IsVimControl(normalized, end)) end++;
                        Edit(scene.Editor, Cursor(scene.Editor), 0, normalized.Substring(i, end - i));
                        i = end - 1;
                        continue;
                    }
                    string key = NamedVimKey(normalized, i) ?? StringInfo.GetNextTextElement(normalized, i);
                    i += key.Length - 1;
                    if (key == "\n") key = "<Enter>";
                    else if (key == "\u001b" || key == "\u0003" || key == "<Ctrl+C>" || key == "<C-c>") key = "<Esc>";
                    else if (key == "\b") key = "<Backspace>";
                    else if (key == "\t") key = "<Tab>";
                    else if (key == "\u0012") key = "<C-r>";
                    else if (key == "\u0006") key = "<C-f>";
                    else if (key == "\u0002") key = "<C-b>";
                    else if (key == "\u0004") key = "<C-d>";
                    else if (key == "\u0015") key = "<C-u>";
                    else if (key == "<lt>") key = "<";
                    HandleVimKey(scene, key, out message, actions);
                }
            }
            catch (Exception ex)
            {
                if (!(ex is ShellError || ex is LimitError)) throw;
                scene.Editor["message"] = ex.Message;
                if (actions != null && actions.Count == feedbackBeforeKey) RecordVimAction(actions, "edit", 1, ex.Message);
            }
            return scene.Mode == "vim" ? VimViewport(scene, VimInt(scene.Editor, "rows", 24),
                VimInt(scene.Editor, "columns", 80)).Text : message;
        }

        private static string NamedVimKey(string keys, int index)
        {
            if (keys[index] != '<') return null;
            int remaining = Math.Min(14, keys.Length - index - 1);
            int end = keys.IndexOf('>', index + 1, remaining);
            if (end < 0) return null;
            string candidate = keys.Substring(index, end - index + 1);
            return IsNamedVimKey(candidate) ? candidate : null;
        }

        private static bool IsVimControl(string keys, int index)
        {
            char c = keys[index];
            return Char.IsControl(c) || NamedVimKey(keys, index) != null;
        }

        private static bool IsNamedVimKey(string key)
        {
            switch (key)
            {
                case "<Esc>": case "<Enter>": case "<Backspace>": case "<Delete>":
                case "<Up>": case "<Down>": case "<Left>": case "<Right>":
                case "<Home>": case "<End>": case "<Ctrl+C>": case "<C-c>":
                case "<PageUp>": case "<PageDown>": case "<C-b>": case "<C-f>":
                case "<C-d>": case "<C-u>": case "<C-r>": case "<Tab>": case "<lt>": return true;
                default: return false;
            }
        }

        private static string VimGet(Dictionary<string, string> editor, string key, string fallback = "")
        {
            string value;
            return editor.TryGetValue(key, out value) ? value : fallback;
        }

        private static int VimInt(Dictionary<string, string> editor, string key, int fallback)
        {
            int value;
            return Int32.TryParse(VimGet(editor, key), NumberStyles.Integer, CultureInfo.InvariantCulture, out value)
                ? value : fallback;
        }

        private static void VimSetInt(Dictionary<string, string> editor, string key, int value)
        {
            editor[key] = value.ToString(CultureInfo.InvariantCulture);
        }

        private static int Cursor(Dictionary<string, string> editor)
        {
            return VimCharacterStart(editor["buffer"], VimInt(editor, "cursor", 0));
        }

        private static int VimCharacterStart(string text, int index)
        {
            index = Math.Max(0, Math.Min(index, text.Length));
            return index > 0 && index < text.Length && Char.IsSurrogatePair(text, index - 1) ? index - 1 : index;
        }

        private static int VimNext(string text, int index)
        {
            if (index == text.Length) return index;
            int next = index + (Char.IsSurrogatePair(text, index) ? 2 : 1);
            if (!Char.IsControl(text[index]))
                while (next < text.Length && VimMark(text, next))
                    next += Char.IsSurrogatePair(text, next) ? 2 : 1;
            return next;
        }

        private static int VimPrevious(string text, int index)
        {
            int original = index;
            while (index > 0)
            {
                index--;
                if (index > 0 && Char.IsLowSurrogate(text[index]) && Char.IsHighSurrogate(text[index - 1])) index--;
                if (Char.IsControl(text[index]) && index + 1 < original) return index + 1;
                if (!VimMark(text, index)) break;
            }
            return index;
        }

        private static bool VimMark(string text, int index)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(text, index);
            return category == UnicodeCategory.NonSpacingMark || category == UnicodeCategory.SpacingCombiningMark ||
                category == UnicodeCategory.EnclosingMark;
        }

        private static bool IsVimText(string key)
        {
            return !Char.IsControl(key[0]) && (key.Length == 1 || key[0] != '<');
        }

        private static void MoveCursor(Dictionary<string, string> editor, int cursor, bool vertical = false)
        {
            string buffer = editor["buffer"];
            cursor = VimCharacterStart(buffer, cursor);
            if (editor["mode"] == "normal" && cursor > LineStart(buffer, cursor) && cursor == LineEnd(buffer, cursor))
                cursor = VimPrevious(buffer, cursor);
            if (!vertical) editor.Remove("columnGoal");
            VimSetInt(editor, "cursor", cursor);
        }

        public sealed class VimChange
        {
            public string Buffer { get; set; }
            public int Cursor { get; set; }
            public string EmptyLine { get; set; }
            public string Change { get; set; }
        }

        private static List<VimChange> VimChanges(Dictionary<string, string> editor, string key)
        {
            string serialized;
            if (editor.TryGetValue(key, out serialized)) return Json.Parse<List<VimChange>>(serialized);
            if (key == "changes" && editor.TryGetValue("undo", out serialized) && serialized != editor["buffer"])
                return new List<VimChange> { new VimChange { Buffer = serialized, Cursor = VimInt(editor, "undoCursor", 0), EmptyLine = "" } };
            return new List<VimChange>();
        }

        private static void VimSaveChanges(Dictionary<string, string> editor, string key, List<VimChange> changes)
        {
            int size = 0;
            int i = changes.Count - 1;
            for (; i >= Math.Max(0, changes.Count - 32); i--)
            {
                size += changes[i].Buffer.Length;
                if (size > 2 * MaxText) break;
            }
            if (i >= 0) changes.RemoveRange(0, i + 1);
            editor[key] = Json.Dump(changes);
        }

        private static VimChange VimSnapshot(Dictionary<string, string> editor)
        {
            return new VimChange
            {
                Buffer = editor["buffer"], Cursor = Cursor(editor), EmptyLine = VimGet(editor, "emptyLine"),
                Change = VimGet(editor, "change")
            };
        }

        private static void MarkVimChanged(Dictionary<string, string> editor)
        {
            VimSetInt(editor, "changeSequence", VimInt(editor, "changeSequence", 0) + 1);
            editor["change"] = editor["changeSequence"];
        }

        private static void RememberEdit(Dictionary<string, string> editor)
        {
            var changes = VimChanges(editor, "changes");
            changes.Add(VimSnapshot(editor));
            VimSaveChanges(editor, "changes", changes);
            editor.Remove("undo");
            editor.Remove("undoCursor");
            editor.Remove("redo");
            MarkVimChanged(editor);
        }

        private static void VimUndo(Dictionary<string, string> editor, bool redo, int count, List<VimActionResult> actions)
        {
            string sourceKey = redo ? "redo" : "changes";
            string targetKey = redo ? "changes" : "redo";
            var source = VimChanges(editor, sourceKey);
            if (source.Count == 0)
            {
                editor["message"] = redo ? "Already at newest change" : "Already at oldest change";
                RecordVimAction(actions, redo ? "redo" : "undo", 1, editor["message"]);
                return;
            }
            var target = VimChanges(editor, targetKey);
            for (int i = 0; i < count && source.Count > 0; i++)
            {
                target.Add(VimSnapshot(editor));
                VimChange state = source[source.Count - 1];
                source.RemoveAt(source.Count - 1);
                editor["buffer"] = state.Buffer;
                editor["emptyLine"] = state.EmptyLine;
                editor["change"] = state.Change ?? "";
                MoveCursor(editor, state.Cursor);
            }
            VimSaveChanges(editor, sourceKey, source);
            VimSaveChanges(editor, targetKey, target);
        }

        private static void BeginVimInsert(Dictionary<string, string> editor, int cursor)
        {
            VimSetInt(editor, "insertStart", Cursor(editor));
            editor["mode"] = "insert";
            editor["insertChanged"] = "";
            MoveCursor(editor, cursor);
        }

        private static void Edit(Dictionary<string, string> editor, int start, int length, string value)
        {
            string buffer = editor["buffer"];
            if (value.Length > MaxText - (buffer.Length - length))
                throw new LimitError("File exceeds the simulator's per-file text limit.");
            if (length != 0 || value.Length != 0)
            {
                string updated = buffer.Remove(start, length).Insert(start, value);
                bool dos = VimGet(editor, "fileFormat") == "dos";
                int savedLength = VimSavedLength(updated, dos);
                // Older sessions may contain a buffer accepted before edits accounted for line endings.
                if (savedLength > MaxText && savedLength >= VimSavedLength(buffer, dos))
                    throw new LimitError("File exceeds the simulator's per-file text limit.");
                if (editor["mode"] != "insert") RememberEdit(editor);
                else if (VimGet(editor, "insertChanged") == "")
                {
                    // Older saves already recorded the pre-insert state in their undo fields.
                    if (editor.ContainsKey("insertChanged"))
                    {
                        int cursor = Cursor(editor);
                        VimSetInt(editor, "cursor", VimInt(editor, "insertStart", cursor));
                        RememberEdit(editor);
                        VimSetInt(editor, "cursor", cursor);
                    }
                    else MarkVimChanged(editor);
                    editor["insertChanged"] = "1";
                }
                editor["buffer"] = updated;
                editor["emptyLine"] = updated.Length == 0 ? "1" : "";
            }
            MoveCursor(editor, start + value.Length);
        }

        private static int VimSavedLength(string buffer, bool dos)
        {
            int length = buffer.Length + 1;
            if (dos)
            {
                length++;
                foreach (char character in buffer)
                    if (character == '\n') length++;
            }
            return length;
        }

        private static int LineStart(string buffer, int cursor)
        {
            return cursor > 0 ? buffer.LastIndexOf('\n', cursor - 1) + 1 : 0;
        }

        private static int LineEnd(string buffer, int cursor)
        {
            int eol = buffer.IndexOf('\n', cursor);
            return eol < 0 ? buffer.Length : eol;
        }

        private static int NumberedLine(string buffer, int number)
        {
            int cursor = 0;
            while (number > 1)
            {
                int eol = LineEnd(buffer, cursor);
                if (eol == buffer.Length) break;
                cursor = eol + 1;
                number--;
            }
            return cursor;
        }

        private static int OffsetLine(string buffer, int start, int offset)
        {
            for (int i = 0; i < Math.Abs(offset); i++)
            {
                if (offset > 0)
                {
                    int end = LineEnd(buffer, start);
                    if (end == buffer.Length) break;
                    start = end + 1;
                }
                else
                {
                    if (start == 0) break;
                    start = LineStart(buffer, start - 1);
                }
            }
            return start;
        }

        private static int FirstNonBlank(string buffer, int start)
        {
            while (start < buffer.Length && (buffer[start] == ' ' || buffer[start] == '\t')) start++;
            return start;
        }

        private static void MoveVertical(Dictionary<string, string> editor, int offset)
        {
            string buffer = editor["buffer"];
            int cursor = Cursor(editor);
            int start = LineStart(buffer, cursor);
            int destination = OffsetLine(buffer, start, offset);
            if (start == destination) return;
            int goal = VimInt(editor, "columnGoal", -1);
            if (goal < 0) goal = VimLineWidth(buffer.Substring(start, cursor - start), cursor - start);
            VimSetInt(editor, "columnGoal", goal);
            int end = LineEnd(buffer, destination);
            int columns = 0;
            while (destination < end)
            {
                int width = VimCharWidth(buffer, destination, columns);
                if (columns + width > goal) break;
                columns += width;
                destination = VimNext(buffer, destination);
            }
            MoveCursor(editor, destination, true);
        }

        private static int MoveHorizontal(string buffer, int cursor, int count, int bound)
        {
            while (count != 0 && cursor != bound)
            {
                cursor = count > 0 ? VimNext(buffer, cursor) : VimPrevious(buffer, cursor);
                count += count > 0 ? -1 : 1;
            }
            return cursor;
        }

        private static void DeleteLines(Dictionary<string, string> editor, int count)
        {
            string buffer = editor["buffer"];
            int start = LineStart(buffer, Cursor(editor));
            int end = LineEnd(buffer, OffsetLine(buffer, start, count - 1));
            bool last = end == buffer.Length;
            bool all = last && start == 0;
            if (!last) end++;
            else if (start > 0) start--;
            if (buffer.Length == 0 && VimGet(editor, "emptyLine") == "1") RememberEdit(editor);
            Edit(editor, start, end - start, "");
            if (editor["buffer"].Length == 0)
                editor["emptyLine"] = all ? "" : "1";
            int remaining = editor["buffer"].Length;
            int line = last ? LineStart(editor["buffer"], remaining) : Math.Min(start, remaining);
            MoveCursor(editor, FirstNonBlank(editor["buffer"], line));
        }

        private static void HandleVimPrompt(Scene scene, string key, out string message, List<VimActionResult> actions)
        {
            message = "";
            var editor = scene.Editor;
            string line = editor["line"];
            int cursor = VimInt(editor, "commandCursor", line.Length);
            if (key == "<Enter>")
            {
                string prompt = VimGet(editor, "prompt", ":");
                editor["mode"] = "normal";
                editor["line"] = editor["message"] = "";
                if (prompt == ":") ExecuteVimCommand(scene, line.Trim(), out message, actions);
                else VimSearch(editor, line, prompt, VimInt(editor, "searchCount", 1), false, actions, true);
                return;
            }
            switch (key)
            {
                case "<Left>": cursor = VimPrevious(line, cursor); break;
                case "<Right>": cursor = VimNext(line, cursor); break;
                case "<Home>": cursor = 0; break;
                case "<End>": cursor = line.Length; break;
                case "<Backspace>":
                    if (line.Length == 0) editor["mode"] = "normal";
                    else if (cursor > 0)
                    {
                        int previous = VimPrevious(line, cursor);
                        line = line.Remove(previous, cursor - previous);
                        cursor = previous;
                    }
                    break;
                case "<Delete>":
                    if (cursor < line.Length) line = line.Remove(cursor, VimNext(line, cursor) - cursor);
                    break;
                default:
                    if (!IsVimText(key)) return;
                    if (line.Length + key.Length > 4096) throw new LimitError("Vim command too long.");
                    line = line.Insert(cursor, key);
                    cursor += key.Length;
                    break;
            }
            editor["line"] = line;
            VimSetInt(editor, "commandCursor", cursor);
        }

        private static void HandleVimKey(Scene scene, string key, out string message, List<VimActionResult> actions)
        {
            message = "";
            var editor = scene.Editor;
            string mode = editor["mode"];
            string buffer = editor["buffer"];
            int cursor = Cursor(editor);
            int start = LineStart(buffer, cursor);
            int end = LineEnd(buffer, cursor);
            if (key == "<Esc>")
            {
                editor["mode"] = "normal";
                if (mode == "insert" && cursor > start) cursor = VimPrevious(buffer, cursor);
                MoveCursor(editor, cursor);
                editor["line"] = editor["count"] = editor["pending"] = editor["message"] = "";
                editor.Remove("pendingCount");
                return;
            }
            if (mode == "command")
            {
                HandleVimPrompt(scene, key, out message, actions);
                return;
            }
            if (mode == "insert")
            {
                switch (key)
                {
                    case "<Left>": MoveCursor(editor, MoveHorizontal(buffer, cursor, -1, start)); break;
                    case "<Right>": MoveCursor(editor, MoveHorizontal(buffer, cursor, 1, end)); break;
                    case "<Up>": MoveVertical(editor, -1); break;
                    case "<Down>": MoveVertical(editor, 1); break;
                    case "<Home>": MoveCursor(editor, start); break;
                    case "<End>": MoveCursor(editor, end); break;
                    case "<Backspace>":
                        if (cursor > 0)
                        {
                            int previous = VimPrevious(buffer, cursor);
                            Edit(editor, previous, cursor - previous, "");
                        }
                        break;
                    case "<Delete>":
                        if (cursor < buffer.Length) Edit(editor, cursor, VimNext(buffer, cursor) - cursor, "");
                        break;
                    case "<Enter>": Edit(editor, cursor, 0, "\n"); break;
                    case "<Tab>": Edit(editor, cursor, 0, "\t"); break;
                    default: if (IsVimText(key)) Edit(editor, cursor, 0, key); break;
                }
                return;
            }
            editor["message"] = "";
            string pending = editor["pending"];
            if (pending != "r" && key.Length == 1 && key[0] >= '0' && key[0] <= '9' &&
                (key != "0" || editor["count"] != ""))
            {
                if (editor["count"].Length < 5) editor["count"] += key;
                return;
            }
            int count = VimInt(editor, "count", 0);
            bool hasCount = count > 0;
            if (!hasCount) count = 1;
            editor["pending"] = "";
            editor["count"] = "";
            if (pending != "")
            {
                int prefix = VimInt(editor, "pendingCount", 1);
                editor.Remove("pendingCount");
                count = (int)Math.Min(MaxText, (long)prefix * count);
                switch (pending + key)
                {
                    case "gg": MoveCursor(editor, FirstNonBlank(buffer, NumberedLine(buffer, count))); return;
                    case "dd": DeleteLines(editor, count); return;
                    case "cc": ChangeVimLines(editor, start, count); return;
                    case "ZZ": ExecuteVimCommand(scene, "x", out message, actions); return;
                    case "ZQ": ExecuteVimCommand(scene, "q!", out message, actions); return;
                }
                if (pending == "d" || pending == "c") ChangeVimByMotion(editor, pending, key, count);
                if (pending == "r" && IsVimText(key))
                {
                    int last = MoveHorizontal(buffer, cursor, count, end);
                    int remaining = 0;
                    for (int i = cursor; i < last; i = VimNext(buffer, i)) remaining++;
                    if (remaining == count && (long)key.Length * count <= MaxText)
                    {
                        Edit(editor, cursor, last - cursor, String.Concat(Enumerable.Repeat(key, count)));
                        MoveCursor(editor, cursor + key.Length * (count - 1));
                    }
                }
                return;
            }
            switch (key)
            {
                case "g": case "d": case "c": case "Z": case "r":
                    editor["pending"] = key;
                    VimSetInt(editor, "pendingCount", count);
                    return;
                case ":": case "/": case "?":
                    editor["mode"] = "command";
                    editor["prompt"] = key;
                    editor["line"] = "";
                    VimSetInt(editor, "commandCursor", 0);
                    VimSetInt(editor, "searchCount", count);
                    break;
                case "n": case "N":
                    VimSearch(editor, "", VimGet(editor, "searchDirection", "/"), count, key == "N", actions);
                    break;
                case "i": BeginVimInsert(editor, cursor); break;
                case "I": BeginVimInsert(editor, FirstNonBlank(buffer, start)); break;
                case "a": BeginVimInsert(editor, cursor == end ? cursor : VimNext(buffer, cursor)); break;
                case "A": BeginVimInsert(editor, end); break;
                case "o":
                    BeginVimInsert(editor, end);
                    Edit(editor, end, 0, "\n");
                    break;
                case "O":
                    BeginVimInsert(editor, start);
                    Edit(editor, start, 0, "\n");
                    MoveCursor(editor, start);
                    break;
                case "s":
                    BeginVimInsert(editor, cursor);
                    Edit(editor, cursor, MoveHorizontal(buffer, cursor, count, end) - cursor, "");
                    break;
                case "S": ChangeVimLines(editor, start, count); break;
                case "D": case "C":
                    if (key == "C") BeginVimInsert(editor, cursor);
                    Edit(editor, cursor, LineEnd(buffer, OffsetLine(buffer, start, count - 1)) - cursor, "");
                    break;
                case "x": case "<Delete>":
                    Edit(editor, cursor, MoveHorizontal(buffer, cursor, count, end) - cursor, "");
                    MoveCursor(editor, cursor);
                    break;
                case "X":
                    int left = MoveHorizontal(buffer, cursor, -count, start);
                    Edit(editor, left, cursor - left, "");
                    break;
                case "u": case "<C-r>": VimUndo(editor, key == "<C-r>", count, actions); break;
                case "0": case "<Home>": MoveCursor(editor, start); break;
                case "^": MoveCursor(editor, FirstNonBlank(buffer, start)); break;
                case "$": case "<End>":
                    MoveCursor(editor, LineEnd(buffer, OffsetLine(buffer, start, count - 1)));
                    VimSetInt(editor, "columnGoal", Int32.MaxValue);
                    break;
                case "G": MoveCursor(editor, FirstNonBlank(buffer, NumberedLine(buffer, hasCount ? count : Int32.MaxValue))); break;
                case "h": case "<Left>": case "<Backspace>":
                    MoveCursor(editor, MoveHorizontal(buffer, cursor, -count, start)); break;
                case "l": case "<Right>": case " ":
                    MoveCursor(editor, MoveHorizontal(buffer, cursor, count, end)); break;
                case "j": case "<Down>": MoveVertical(editor, count); break;
                case "k": case "<Up>": MoveVertical(editor, -count); break;
                case "<Enter>": case "+": case "-":
                    MoveCursor(editor, FirstNonBlank(buffer, OffsetLine(buffer, start, key == "-" ? -count : count)));
                    break;
                case "w": case "W": case "b": case "B": case "e": case "E":
                    MoveCursor(editor, VimWord(buffer, cursor, key[0], count));
                    break;
                case "<PageUp>": case "<PageDown>": case "<C-b>": case "<C-f>":
                    ScrollVim(editor, key == "<PageUp>" || key == "<C-b>", false, count);
                    break;
                case "<C-u>": case "<C-d>": ScrollVim(editor, key == "<C-u>", true, count); break;
            }
        }

        private static void ChangeVimLines(Dictionary<string, string> editor, int start, int count)
        {
            string buffer = editor["buffer"];
            int end = LineEnd(buffer, OffsetLine(buffer, start, count - 1));
            BeginVimInsert(editor, start);
            Edit(editor, start, end - start, "");
        }

        private static void ChangeVimByMotion(Dictionary<string, string> editor, string action, string motion, int count)
        {
            string buffer = editor["buffer"];
            int cursor = Cursor(editor);
            int start = LineStart(buffer, cursor);
            int end = LineEnd(buffer, cursor);
            int target;
            switch (motion)
            {
                case "$": case "<End>": target = LineEnd(buffer, OffsetLine(buffer, start, count - 1)); break;
                case "0": target = start; break;
                case "^": target = FirstNonBlank(buffer, start); break;
                case "h": case "<Left>": target = MoveHorizontal(buffer, cursor, -count, start); break;
                case "l": case "<Right>": target = MoveHorizontal(buffer, cursor, count, end); break;
                case "b": case "B": target = VimWord(buffer, cursor, motion[0], count); break;
                case "w": case "W":
                    if (action == "c" && cursor < end && !Char.IsWhiteSpace(buffer[cursor]))
                    {
                        int next = VimNext(buffer, cursor);
                        bool wide = motion == "W";
                        target = count == 1 && (next == end || VimWordClass(buffer, next, wide) != VimWordClass(buffer, cursor, wide))
                            ? next : VimNext(buffer, VimWord(buffer, cursor, wide ? 'E' : 'e', count));
                    }
                    else
                    {
                        target = VimWord(buffer, cursor, motion[0], count);
                        if (count == 1 && target > end) target = end;
                    }
                    break;
                case "e": case "E": target = VimNext(buffer, VimWord(buffer, cursor, motion[0], count)); break;
                default: return;
            }
            int from = Math.Min(cursor, target);
            if (action == "c") BeginVimInsert(editor, from);
            Edit(editor, from, Math.Abs(cursor - target), "");
        }

        private static int VimWordClass(string buffer, int i, bool wide)
        {
            char c = buffer[i];
            if (Char.IsWhiteSpace(c)) return 0;
            return wide || Char.IsLetterOrDigit(buffer, i) || c == '_' ? 1 : 2;
        }

        private static int VimWord(string buffer, int cursor, char motion, int count)
        {
            bool wide = Char.IsUpper(motion);
            motion = Char.ToLowerInvariant(motion);
            for (int i = 0; i < count; i++)
            {
                int previous = cursor;
                if (motion == 'b')
                {
                    if (cursor == 0) break;
                    cursor = VimPrevious(buffer, cursor);
                    while (cursor > 0 && VimWordClass(buffer, cursor, wide) == 0)
                    {
                        if (buffer[cursor] == '\n' && cursor == LineStart(buffer, cursor)) break;
                        cursor = VimPrevious(buffer, cursor);
                    }
                    int type = VimWordClass(buffer, cursor, wide);
                    for (int next = VimPrevious(buffer, cursor);
                        cursor > 0 && type != 0 && VimWordClass(buffer, next, wide) == type;
                        next = VimPrevious(buffer, cursor)) cursor = next;
                }
                else
                {
                    if (cursor == buffer.Length) break;
                    int type = VimWordClass(buffer, cursor, wide);
                    cursor = VimNext(buffer, cursor);
                    if (motion == 'w' && type != 0)
                        while (cursor < buffer.Length && VimWordClass(buffer, cursor, wide) == type)
                            cursor = VimNext(buffer, cursor);
                    while (cursor < buffer.Length && VimWordClass(buffer, cursor, wide) == 0)
                    {
                        if (motion == 'w' && buffer[cursor] == '\n' && cursor == LineStart(buffer, cursor)) break;
                        cursor = VimNext(buffer, cursor);
                    }
                    if (motion == 'e' && cursor < buffer.Length)
                    {
                        type = VimWordClass(buffer, cursor, wide);
                        for (int next = VimNext(buffer, cursor);
                            next < buffer.Length && VimWordClass(buffer, next, wide) == type;
                            next = VimNext(buffer, cursor)) cursor = next;
                    }
                }
                if (cursor == previous) break;
            }
            return cursor;
        }

        private static void ScrollVim(Dictionary<string, string> editor, bool up, bool half, int count)
        {
            int rows = VimInt(editor, "rows", 24) - 1;
            int delta = Math.Max(1, half ? rows / 2 : rows - 2) * count * (up ? -1 : 1);
            int top = VimInt(editor, "top", 0);
            MoveVertical(editor, delta);
            VimSetInt(editor, "top", Math.Max(0, top + delta));
        }

        private static void VimSearch(Dictionary<string, string> editor, string pattern, string prompt, int count, bool opposite,
                                      List<VimActionResult> actions, bool newSearch = false)
        {
            if (pattern.Length > 0 && pattern.EndsWith(prompt, StringComparison.Ordinal) &&
                (pattern.Length == 1 || pattern[pattern.Length - 2] != '\\')) pattern = pattern.Substring(0, pattern.Length - 1);
            if (pattern.Length == 0) pattern = VimGet(editor, "searchPattern");
            if (pattern.Length == 0)
            {
                editor["message"] = "E35: No previous regular expression";
                RecordVimAction(actions, "search", 1, editor["message"]);
                return;
            }
            var matches = new List<int>();
            string buffer = editor["buffer"];
            try
            {
                var regex = new Regex(VimSearchPattern(pattern), RegexOptions.Multiline | RegexOptions.CultureInvariant,
                    TimeSpan.FromMilliseconds(100));
                foreach (Match match in regex.Matches(buffer))
                {
                    // Regex positions use UTF-16 code units, while the cursor visits complete characters.
                    int start = VimCharacterStart(buffer, match.Index);
                    if (matches.Count == 0 || matches[matches.Count - 1] != start) matches.Add(start);
                }
            }
            catch (ArgumentException)
            {
                editor["message"] = "E54: Invalid search pattern";
                RecordVimAction(actions, "search", 1, editor["message"]);
                return;
            }
            catch (RegexMatchTimeoutException)
            {
                editor["message"] = "Search timed out";
                RecordVimAction(actions, "search", 1, editor["message"]);
                return;
            }
            editor["searchPattern"] = pattern;
            if (newSearch) editor["searchDirection"] = prompt;
            if (matches.Count == 0)
            {
                editor["message"] = "E486: Pattern not found: " + pattern;
                RecordVimAction(actions, "search", 1, editor["message"]);
                return;
            }
            bool forward = (prompt == "/") != opposite;
            int index = matches.BinarySearch(Cursor(editor));
            index = index < 0 ? ~index : index + (forward ? 1 : 0);
            int destination = forward ? index + count - 1 : index - count;
            if (destination < 0 || destination >= matches.Count)
            {
                editor["message"] = destination < 0 ? "search hit TOP, continuing at BOTTOM" : "search hit BOTTOM, continuing at TOP";
                RecordVimAction(actions, "search", 0, editor["message"]);
            }
            destination = (destination % matches.Count + matches.Count) % matches.Count;
            MoveCursor(editor, matches[destination]);
        }

        private static string VimSearchPattern(string pattern)
        {
            if (pattern.StartsWith(@"\V", StringComparison.Ordinal)) return Regex.Escape(pattern.Substring(2));
            if (pattern.StartsWith(@"\v", StringComparison.Ordinal)) return pattern.Substring(2);
            var result = new StringBuilder();
            bool bracket = false;
            for (int i = 0; i < pattern.Length; i++)
            {
                char c = pattern[i];
                if (c == '\\' && i + 1 < pattern.Length)
                {
                    c = pattern[++i];
                    if (!bracket && "+?|(){}".IndexOf(c) >= 0) result.Append(c);
                    else if (!bracket && c == '=') result.Append('?');
                    else if (!bracket && c == '<') result.Append(@"(?<!\w)(?=\w)");
                    else if (!bracket && c == '>') result.Append(@"(?<=\w)(?!\w)");
                    else result.Append('\\').Append(c);
                    continue;
                }
                if (!bracket && "+?|(){}".IndexOf(c) >= 0) result.Append('\\');
                result.Append(c);
                if (c == '[') bracket = true;
                if (c == ']') bracket = false;
            }
            return result.ToString();
        }

        private static string VimFileLabel(Scene scene, string path)
        {
            string prefix = scene.Cwd == "/" ? "/" : scene.Cwd + "/";
            return "\"" + (path.StartsWith(prefix, StringComparison.Ordinal) ? path.Substring(prefix.Length) : path) + "\"";
        }

        private static string VimFileSize(string text)
        {
            int lines = text.Count(c => c == '\n') + (text.Length > 0 && !text.EndsWith("\n") ? 1 : 0);
            return lines.ToString(CultureInfo.InvariantCulture) + "L, " +
                Encoding.UTF8.GetByteCount(text).ToString(CultureInfo.InvariantCulture) + "B";
        }

        private static void SetVimOptions(Dictionary<string, string> editor, string options, List<VimActionResult> actions)
        {
            foreach (string option in options.Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
            {
                switch (option)
                {
                    case "nu": case "number": editor["number"] = "1"; break;
                    case "nonu": case "nonumber": editor["number"] = ""; break;
                    case "nu!": case "number!": editor["number"] = VimGet(editor, "number") == "1" ? "" : "1"; break;
                    case "nu?": case "number?":
                        editor["message"] = VimGet(editor, "number") == "1" ? "  number" : "nonumber";
                        RecordVimAction(actions, "option", 0, editor["message"]);
                        break;
                    case "wrap": editor["nowrap"] = ""; break;
                    case "nowrap": editor["nowrap"] = "1"; break;
                    default:
                        editor["message"] = "E518: Unknown option: " + option;
                        RecordVimAction(actions, "option", 1, editor["message"]);
                        return;
                }
            }
        }

        private static void RecordVimAction(List<VimActionResult> actions, string action, int status, string message)
        {
            if (actions == null) return;
            const int maxFeedback = 240;
            if (message.Length > maxFeedback)
                message = message.Substring(0, Char.IsHighSurrogate(message[maxFeedback - 1]) ? maxFeedback - 1 : maxFeedback) + "…";
            actions.Add(new VimActionResult { Action = action, Status = status, Message = message });
        }

        private static void ExecuteVimCommand(Scene scene, string command, out string message, List<VimActionResult> actions)
        {
            message = "";
            var editor = scene.Editor;
            string buffer = editor["buffer"];
            string emptyLine = VimGet(editor, "emptyLine");
            bool dirty = buffer != editor["clean"] || emptyLine != VimGet(editor, "cleanEmptyLine") ||
                VimGet(editor, "change") != VimGet(editor, "cleanChange");
            int number;
            if (Int32.TryParse(command, NumberStyles.None, CultureInfo.InvariantCulture, out number))
            {
                MoveCursor(editor, FirstNonBlank(buffer, NumberedLine(buffer, number)));
                return;
            }
            if (command == "$") { MoveCursor(editor, FirstNonBlank(buffer, NumberedLine(buffer, Int32.MaxValue))); return; }
            if (command == "q" || command == "q!" || command == "quit" || command == "quit!")
            {
                if (!command.EndsWith("!") && dirty)
                {
                    editor["message"] = "E37: No write since last change (add ! to override)";
                    RecordVimAction(actions, "exit", 1, editor["message"]);
                }
                else
                {
                    FinishMode(scene);
                    RecordVimAction(actions, "exit", 0, "Exited Vim.");
                }
                return;
            }
            if (command.StartsWith("set ", StringComparison.Ordinal) || command.StartsWith("se ", StringComparison.Ordinal))
            {
                SetVimOptions(editor, command.Substring(command.IndexOf(' ') + 1), actions);
                return;
            }
            if (command == "u" || command == "undo" || command == "redo")
            {
                VimUndo(editor, command == "redo", 1, actions);
                return;
            }
            Match write = Regex.Match(command, @"^(wq!?|x!?|xit!?|w!?|write!?)(?:\s+(.+))?$");
            if (write.Success)
            {
                string action = write.Groups[1].Value;
                bool writeIfDirty = action.StartsWith("x", StringComparison.Ordinal);
                bool exit = writeIfDirty || action.StartsWith("wq", StringComparison.Ordinal);
                bool discarded;
                try
                {
                    string path = write.Groups[2].Success ? ResolvePath(scene, write.Groups[2].Value) : editor["target"];
                    if (writeIfDirty && !dirty)
                    {
                        FinishMode(scene);
                        RecordVimAction(actions, "exit", 0, "Exited Vim.");
                        return;
                    }
                    bool alternate = path != editor["target"];
                    if (alternate && scene.Files.ContainsKey(path) && !action.EndsWith("!"))
                    {
                        editor["message"] = "E13: File exists (add ! to override)";
                        RecordVimAction(actions, "write", 1, editor["message"]);
                        return;
                    }
                    string text = buffer.Length == 0 && emptyLine != "1" ? "" : buffer + "\n";
                    if (VimGet(editor, "fileFormat") == "dos") text = text.Replace("\n", "\r\n");
                    WriteFile(scene, path, text);
                    // The virtual null device accepts writes without creating a file.
                    discarded = !scene.Files.ContainsKey(path);
                    if (!alternate)
                    {
                        editor["clean"] = buffer;
                        editor["cleanEmptyLine"] = emptyLine;
                        editor["cleanChange"] = VimGet(editor, "change");
                    }
                    editor["message"] = message = VimFileLabel(scene, path) + " " + VimFileSize(text) +
                        (discarded ? " written (contents discarded)" : " written");
                }
                catch (Exception error)
                {
                    if (error is ShellError || error is LimitError) RecordVimAction(actions, "write", 1, error.Message);
                    throw;
                }
                if (exit) FinishMode(scene);
                string outcome = exit ? "write-exit" : "write";
                if (discarded) outcome = exit ? "exit" : "write-discarded";
                RecordVimAction(actions, outcome, 0, message);
                return;
            }
            Match delete = Regex.Match(command, @"^(\d+)?d(?:elete)?$");
            if (delete.Success)
            {
                if (Int32.TryParse(delete.Groups[1].Value, out number)) MoveCursor(editor, NumberedLine(buffer, number));
                DeleteLines(editor, 1);
                return;
            }
            Match substitute = Regex.Match(command, @"^(%|\d+)?s/(.*?)/(.*?)/(g)?$");
            if (substitute.Success && substitute.Groups[2].Value.Length > 0)
            {
                int cursor = Cursor(editor);
                string addresses = substitute.Groups[1].Value;
                if (Int32.TryParse(addresses, out number)) cursor = NumberedLine(buffer, number);
                int start = addresses == "%" ? 0 : LineStart(buffer, cursor);
                int end = addresses == "%" ? buffer.Length : LineEnd(buffer, cursor);
                string old = substitute.Groups[2].Value;
                string replacement = substitute.Groups[3].Value;
                string selected = buffer.Substring(start, end - start);
                string[] lines = selected.Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    int found = lines[i].IndexOf(old, StringComparison.Ordinal);
                    if (found < 0) continue;
                    lines[i] = substitute.Groups[4].Success ? lines[i].Replace(old, replacement)
                        : lines[i].Remove(found, old.Length).Insert(found, replacement);
                }
                string changed = String.Join("\n", lines);
                if (changed == selected && !selected.Contains(old))
                {
                    editor["message"] = "E486: Pattern not found: " + old;
                    RecordVimAction(actions, "substitute", 1, editor["message"]);
                }
                else
                {
                    Edit(editor, start, end - start, changed);
                    MoveCursor(editor, start);
                }
                return;
            }
            if (command.Length > 0)
            {
                editor["message"] = "E492: Not an editor command: " + command;
                RecordVimAction(actions, "command", 1, editor["message"]);
            }
        }
    }
}

