using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace LinuxExam
{
    public sealed class VimFrame
    {
        public string Text { get; internal set; }
        public int CursorIndex { get; internal set; }
        public int CursorLength { get; internal set; }
        public int StatusStart { get; internal set; }
    }

    public static partial class Shell
    {
        public static VimFrame VimViewport(Scene scene, int rows, int columns)
        {
            if (scene.Mode != "vim") return new VimFrame { Text = "", CursorIndex = -1, StatusStart = -1 };
            var editor = scene.Editor;
            rows = Math.Max(2, Math.Min(rows, 200));
            columns = Math.Max(2, Math.Min(columns, 400));
            int top, left;
            VimFrame frame = BuildVimViewport(scene, rows, columns, out top, out left);
            VimSetInt(editor, "rows", rows);
            VimSetInt(editor, "columns", columns);
            VimSetInt(editor, "top", top);
            VimSetInt(editor, "left", left);
            return frame;
        }

        private sealed class VimDisplay
        {
            internal readonly string Text;
            internal readonly int Cursor;
            internal readonly int CursorLength;

            internal VimDisplay(string text, int cursor = -1, int cursorLength = 0)
            {
                Text = text;
                Cursor = cursor;
                CursorLength = cursorLength;
            }
        }

        private static VimFrame BuildVimViewport(Scene scene, int rows, int columns, out int top, out int left)
        {
            var editor = scene.Editor;
            string buffer = editor["buffer"];
            string mode = editor["mode"];
            bool wrap = VimGet(editor, "nowrap") != "1";
            string[] lines = buffer.Split('\n');
            int numberWidth = Math.Max(4, lines.Length.ToString(CultureInfo.InvariantCulture).Length + 1);
            if (VimGet(editor, "number") != "1" || columns - numberWidth < 2) numberWidth = 0;
            int width = columns - numberWidth;
            int position = Cursor(editor);
            int cursorLine = 0;
            for (int i = 0; i < position; i++)
                if (buffer[i] == '\n') cursorLine++;
            int offset = position - LineStart(buffer, position);
            var visible = new List<VimDisplay>();
            int height = rows - 1;
            left = wrap ? 0 : VimLeft(lines[cursorLine], offset, width, VimInt(editor, "left", 0));
            int cursorRow = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                int cursor = i == cursorLine ? offset : -1;
                string number = numberWidth == 0 ? "" : (i + 1).ToString(CultureInfo.InvariantCulture)
                    .PadLeft(numberWidth - 1) + " ";
                if (i == cursorLine) cursorRow = visible.Count;
                if (wrap)
                {
                    int offsetRow = AppendVimWrapped(visible, lines[i], cursor, width, number);
                    if (i == cursorLine) cursorRow += offsetRow;
                }
                else
                {
                    VimDisplay row = VimDisplayPart(lines[i], cursor, left, width);
                    visible.Add(new VimDisplay(number + row.Text,
                        row.Cursor < 0 ? -1 : numberWidth + row.Cursor, row.CursorLength));
                }
                if (i >= cursorLine && visible.Count >= cursorRow + height + 1) break;
            }

            top = Math.Max(0, Math.Min(VimInt(editor, "top", 0), Math.Max(visible.Count - height, 0)));
            if (cursorRow < top) top = cursorRow;
            else if (cursorRow >= top + height) top = cursorRow - height + 1;
            var frame = new VimFrame { CursorIndex = -1 };
            var text = new StringBuilder();
            for (int i = top; i < top + height; i++)
            {
                if (i >= visible.Count) text.Append('~');
                else
                {
                    VimDisplay row = visible[i];
                    if (row.Cursor >= 0 && mode != "command")
                    {
                        frame.CursorIndex = text.Length + row.Cursor;
                        frame.CursorLength = row.CursorLength;
                    }
                    text.Append(row.Text);
                }
                text.Append('\n');
            }
            frame.StatusStart = text.Length;
            string status = mode == "insert" && editor["message"] == "" ? "-- INSERT --" : editor["message"];
            int statusCursor = -1;
            int statusLeft = 0;
            if (mode == "command")
            {
                status = VimGet(editor, "prompt", ":") + editor["line"];
                statusCursor = 1 + VimInt(editor, "commandCursor", editor["line"].Length);
                statusLeft = VimLeft(status, statusCursor, columns, 0);
            }
            VimDisplay bottom = VimDisplayPart(status, statusCursor, statusLeft, columns);
            if (bottom.Cursor >= 0)
            {
                frame.CursorIndex = text.Length + bottom.Cursor;
                frame.CursorLength = bottom.CursorLength;
            }
            frame.Text = text.Append(bottom.Text).ToString();
            return frame;
        }

        private static int AppendVimWrapped(List<VimDisplay> rows, string line, int cursor, int width, string number)
        {
            int first = rows.Count;
            int cursorRow = first;
            int cursorIndex = -1;
            int cursorLength = 0;
            int logicalColumn = 0;
            int screenColumn = 0;
            var row = new StringBuilder(number);
            for (int i = 0; i < line.Length || i == cursor;)
            {
                bool pastEnd = i == line.Length;
                bool tab = !pastEnd && line[i] == '\t';
                int size = pastEnd ? 1 : VimCharWidth(line, i, logicalColumn);
                int next = pastEnd ? i + 1 : VimNext(line, i);
                if (!tab && screenColumn > 0 && screenColumn + size > width)
                {
                    if (screenColumn < width) row.Append('>');
                    rows.Add(new VimDisplay(row.ToString(), cursorIndex, cursorLength));
                    row.Clear().Append(' ', number.Length);
                    screenColumn = 0;
                    cursorIndex = -1;
                    cursorLength = 0;
                }
                int remaining = size;
                while (remaining > 0)
                {
                    if (screenColumn == width)
                    {
                        rows.Add(new VimDisplay(row.ToString(), cursorIndex, cursorLength));
                        row.Clear().Append(' ', number.Length);
                        screenColumn = 0;
                        cursorIndex = -1;
                        cursorLength = 0;
                    }
                    int take = Math.Min(width - screenColumn, remaining);
                    if (i == cursor && (!tab || take == remaining))
                    {
                        cursorRow = rows.Count;
                        cursorIndex = row.Length + (tab ? take - 1 : 0);
                        cursorLength = tab || pastEnd || size > width ? 1 :
                            Char.IsControl(line[i]) ? 2 : next - i;
                    }
                    if (tab || pastEnd || size > width) row.Append(' ', take);
                    else AppendVimChar(row, line, i, next);
                    screenColumn += take;
                    remaining -= take;
                    if (size > width && !tab) break;
                }
                i = next;
                logicalColumn += size;
            }
            rows.Add(new VimDisplay(row.ToString(), cursorIndex, cursorLength));
            return cursorRow - first;
        }

        private static VimDisplay VimDisplayPart(string text, int cursor, int left, int width)
        {
            var shown = new StringBuilder();
            int cell = 0;
            int caret = -1;
            int caretLength = 0;
            int right = left + width;
            for (int i = 0; i < text.Length && cell < right;)
            {
                int next = VimNext(text, i);
                int size = VimCharWidth(text, i, cell);
                if (cell + size > left)
                {
                    bool tab = text[i] == '\t';
                    int cellsShown = Math.Min(right, cell + size) - Math.Max(cell, left);
                    int index = shown.Length;
                    if (tab || cellsShown < size) shown.Append(' ', cellsShown);
                    else AppendVimChar(shown, text, i, next);
                    if (i == cursor)
                    {
                        caret = index + (tab ? cellsShown - 1 : 0);
                        caretLength = tab ? 1 : shown.Length - index;
                    }
                }
                cell += size;
                i = next;
            }
            if (cursor == text.Length && cell >= left && cell < right)
            {
                caret = shown.Length;
                caretLength = 1;
                shown.Append(' ');
            }
            return new VimDisplay(shown.ToString(), caret, caretLength);
        }

        private static void AppendVimChar(StringBuilder shown, string text, int i, int end)
        {
            char c = text[i];
            if (c < ' ' || c == '\x7f') shown.Append('^').Append(c == '\x7f' ? '?' : (char)(c + '@'));
            else if (Char.IsControl(c)) shown.Append('?').Append('?');
            else shown.Append(text, i, end - i);
        }

        private static int VimLeft(string text, int cursor, int width, int left)
        {
            int column = VimLineWidth(text, cursor);
            int length = cursor == text.Length ? 1 : VimCharWidth(text, cursor, column);
            if (cursor < text.Length && text[cursor] == '\t')
            {
                column += length - 1;
                length = 1;
            }
            if (column < left) return column;
            return Math.Max(left, column + Math.Min(width, length) - width);
        }

        private static int VimLineWidth(string text, int end)
        {
            int column = 0;
            for (int i = 0; i < end; i = VimNext(text, i))
                column += VimCharWidth(text, i, column);
            return column;
        }

        private static int VimCharWidth(string text, int index, int column)
        {
            char c = text[index];
            if (c == '\t') return 8 - column % 8;
            if (Char.IsControl(c)) return 2;
            int value = Char.IsHighSurrogate(c) && index + 1 < text.Length && Char.IsLowSurrogate(text[index + 1])
                ? Char.ConvertToUtf32(c, text[index + 1]) : c;
            return (value >= 0x1100 && value <= 0x115f) ||
                (value >= 0x2e80 && value <= 0xa4cf) ||
                (value >= 0xac00 && value <= 0xd7a3) ||
                (value >= 0xf900 && value <= 0xfaff) ||
                (value >= 0xfe10 && value <= 0xfe6f) ||
                (value >= 0xff01 && value <= 0xff60) ||
                (value >= 0xffe0 && value <= 0xffe6) ||
                (value >= 0x1f300 && value <= 0x1faff) ||
                (value >= 0x20000 && value <= 0x3fffd) ? 2 : 1;
        }
    }
}

