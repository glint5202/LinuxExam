using System;
using System.Collections.Generic;
using System.Linq;
using LinuxExam;

public static class VimAcceptance
{
    private static void Equal<T>(T expected, T actual, string label)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException(label + ": expected [" + expected + "], got [" + actual + "]");
    }

    private static Scene Open(string text)
    {
        var scene = new Scene();
        if (text != null) Shell.WriteFile(scene, "/notes.txt", text);
        Shell.Run(scene, "vim notes.txt");
        return scene;
    }

    private static string Caret(VimFrame frame)
    {
        return frame.Text.Substring(frame.CursorIndex, frame.CursorLength);
    }

    private static string Status(VimFrame frame)
    {
        return frame.Text.Substring(frame.StatusStart);
    }

    private static void Display()
    {
        Scene scene = Open("alpha\nbeta\n");
        VimFrame frame = Shell.VimViewport(scene, 6, 40);
        Equal("alpha\nbeta\n~\n~\n~\n", frame.Text.Substring(0, frame.StatusStart), "plain file body and filler rows");
        Equal("\"notes.txt\" 2L, 11B", Status(frame), "file entry message");
        Equal(0, frame.CursorIndex, "block caret starts in file");
        Equal("a", Caret(frame), "caret span");
        Equal(frame.Text, Shell.View(scene), "CLI and UI share frame content");
        Shell.Keys(scene, ":set nu<Enter>j");
        frame = Shell.VimViewport(scene, 6, 40);
        Equal("  1 alpha\n  2 beta\n~\n~\n~\n", frame.Text.Substring(0, frame.StatusStart), "native number gutter");
        Equal("b", Caret(frame), "caret skips line number");
        Shell.Keys(scene, ":set nonu<Enter>");
        Equal(true, Shell.View(scene).StartsWith("alpha\nbeta\n"), "disable numbers");
        Shell.Keys(scene, "A中文<lt>Esc>");
        frame = Shell.VimViewport(scene, 6, 40);
        Equal("-- INSERT --", Status(frame), "insert footer");
        Equal(" ", Caret(frame), "insertion caret at end");
        Equal(true, frame.Text.Contains("beta中文<Esc>"), "literal named-key sequence retained");
        Shell.Keys(scene, "<Esc>:wq<Left>");
        frame = Shell.VimViewport(scene, 6, 40);
        Equal(":wq", Status(frame), "command line displayed without fake caret");
        Equal("q", Caret(frame), "caret moves within Ex prompt");
        Shell.Keys(scene, "<Esc>");
        Equal(">", Caret(Shell.VimViewport(scene, 6, 40)), "Escape returns to file caret");
    }

    private static void MotionAndSearch()
    {
        Scene scene = Open("alpha_word  two! xx\nq\n  abcdefghij\nfirst hit\nlast hit\n");
        Shell.VimViewport(scene, 4, 20);
        Shell.Keys(scene, "5l2j");
        Equal("d", Caret(Shell.VimViewport(scene, 4, 20)), "vertical motion retains requested column");
        Shell.Keys(scene, "ggw");
        Equal("t", Caret(Shell.VimViewport(scene, 4, 20)), "word motion recognizes underscores");
        Shell.Keys(scene, "e");
        Equal("o", Caret(Shell.VimViewport(scene, 4, 20)), "end of word");
        Shell.Keys(scene, "w");
        Equal("!", Caret(Shell.VimViewport(scene, 4, 20)), "punctuation is a Vim word");
        Shell.Keys(scene, "G0?hit<Enter>");
        Equal("first hit", Shell.View(scene).Split('\n').First(line => line.Contains("hit")), "backward search scrolls to match");
        Equal(41, Int32.Parse(scene.Editor["cursor"]), "backward search cursor");
        Shell.Keys(scene, "N");
        Equal(50, Int32.Parse(scene.Editor["cursor"]), "N reverses backward search");
        Shell.Keys(scene, "n");
        Equal(41, Int32.Parse(scene.Editor["cursor"]), "n uses original backward direction");
        Shell.Keys(scene, "/^last\\s\\+hit<Enter>");
        Equal(45, Int32.Parse(scene.Editor["cursor"]), "Vim regex escape and line start");
        Shell.Keys(scene, "/absent<Enter>");
        Equal(true, Status(Shell.VimViewport(scene, 4, 40)).StartsWith("E486:"), "no-match error");
    }

    private static void Scroll()
    {
        Scene scene = Open(String.Join("\n", Enumerable.Range(1, 20).Select(i => "line " + i)) + "\n");
        Shell.VimViewport(scene, 5, 25);
        Shell.Keys(scene, "G");
        VimFrame frame = Shell.VimViewport(scene, 5, 25);
        Equal("line 17\nline 18\nline 19\nline 20\n", frame.Text.Substring(0, frame.StatusStart), "scroll down to EOF");
        Shell.Keys(scene, "<PageUp>");
        Equal(true, Shell.View(scene).StartsWith("line 15\n"), "page movement scrolls window");
        Shell.Keys(scene, "gg");
        Equal(true, Shell.View(scene).StartsWith("line 1\n"), "scroll back to first line");

        scene = Open("abcdefghijk中mno\nending\n");
        frame = Shell.VimViewport(scene, 5, 6);
        Equal("abcdef\nghijk>\n中mno\nending\n", frame.Text.Substring(0, frame.StatusStart), "wrap preserves wide character");
        Shell.Keys(scene, "11l");
        Equal("中", Caret(Shell.VimViewport(scene, 5, 6)), "wide character caret");
        Shell.Keys(scene, ":set nowrap<Enter>$");
        frame = Shell.VimViewport(scene, 5, 6);
        Equal("o", Caret(frame), "horizontal scroll follows cursor");
        Equal(true, frame.Text.StartsWith("k中mno\n"), "nowrap clips lines by terminal cells");
        Shell.Keys(scene, "0");
        Equal(true, Shell.View(scene).StartsWith("abcdef\n"), "scroll back to first column");

        scene = Open("\tX\n");
        frame = Shell.VimViewport(scene, 5, 10);
        Equal(true, frame.Text.StartsWith("        X\n"), "terminal tab expands to tab stops");
        Equal(7, frame.CursorIndex, "normal caret rests on final tab cell");
    }

    private static void ChangesAndResume()
    {
        Scene scene = Open("one\ntwo\nthree\n");
        Shell.VimViewport(scene, 5, 40);
        Shell.Keys(scene, "2Go");
        Shell.Keys(scene, "新");
        scene = Json.Clone(scene);
        Shell.Keys(scene, "行<Esc>");
        Equal("one\ntwo\n新行\nthree", scene.Editor["buffer"], "insert session resumed in place");
        Shell.Keys(scene, "Gdd");
        Equal("one\ntwo\n新行", scene.Editor["buffer"], "line deletion");
        scene = Json.Clone(scene);
        Shell.Keys(scene, "u");
        Equal("one\ntwo\n新行\nthree", scene.Editor["buffer"], "undo line deletion after resume");
        Shell.Keys(scene, "u");
        Equal("one\ntwo\nthree", scene.Editor["buffer"], "undo grouped open/insert in one step");
        Shell.Keys(scene, "<C-r>");
        Equal("one\ntwo\n新行\nthree", scene.Editor["buffer"], "redo last undone edit");
        Equal(true, Shell.Keys(scene, ":q<Enter>").Contains("E37"), "dirty quit refused");
        Shell.Keys(scene, ":w<Enter>");
        Equal("one\ntwo\n新行\nthree\n", Shell.ReadFile(scene, "/notes.txt"), "write preserves final newline");
        Shell.Keys(scene, "ggdd:q!<Enter>");
        Equal("", scene.Mode, "forced quit exits");
        Equal("one\ntwo\n新行\nthree\n", Shell.ReadFile(scene, "/notes.txt"), "forced quit discards further edits");

        scene = Open(null);
        Shell.Keys(scene, ":x<Enter>");
        Equal(false, scene.Files.ContainsKey("/notes.txt"), "clean :x does not create a file");
        scene = Open(null);
        Shell.Keys(scene, "ihello<Esc>:wq<Enter>");
        Equal("", scene.Mode, "wq exits");
        Equal("hello\n", Shell.ReadFile(scene, "/notes.txt"), "wq writes new file");

        scene = Open("one\r\ntwo\r\n");
        Shell.Keys(scene, "GAX<Esc>:x<Enter>");
        Equal("one\r\ntwoX\r\n", Shell.ReadFile(scene, "/notes.txt"), "DOS newlines round-trip");
        scene = Open("\n");
        Shell.Keys(scene, ":wq<Enter>");
        Equal("\n", Shell.ReadFile(scene, "/notes.txt"), "one empty line is retained");
        scene = Open("\n");
        Shell.Keys(scene, "dd:wq<Enter>");
        Equal("", Shell.ReadFile(scene, "/notes.txt"), "deleting only blank line empties file");

        scene = Open("alpha beta gamma\n");
        Shell.Keys(scene, "dwcwBETA<Esc>");
        Equal("BETA gamma", scene.Editor["buffer"], "word delete and change operators");
        Shell.Keys(scene, "2u:q<Enter>");
        Equal("", scene.Mode, "undo to saved state permits quit");
        scene = Open("a\nb\nc\nd\ne\nf\ng\n");
        Shell.Keys(scene, "2d3d");
        Equal("g", scene.Editor["buffer"], "operator and motion counts multiply");
        scene = Open("same\n");
        Shell.Keys(scene, "iX<Backspace><Esc>");
        Equal("same", scene.Editor["buffer"], "edit that restores original content");
        Equal(true, Shell.Keys(scene, ":q<Enter>").Contains("E37"), "manual content reversion still records a change");

        scene = Open("old\n");
        scene.Editor = new Dictionary<string, string>
        {
            { "mode", "insert" }, { "target", "/notes.txt" }, { "buffer", "nold" }, { "clean", "old" },
            { "cursor", "1" }, { "line", "" }, { "count", "" }, { "pending", "" },
            { "message", "" }, { "undo", "old" }, { "undoCursor", "0" }
        };
        scene = Json.Clone(scene);
        Shell.Keys(scene, "ew<Esc>u");
        Equal("old", scene.Editor["buffer"], "older saved insert mode and undo data retained");
        Shell.Keys(scene, "<C-r>:wq<Enter>");
        Equal("newold\n", Shell.ReadFile(scene, "/notes.txt"), "redo migrated insert and write");
    }

    public static int Main()
    {
        Display();
        MotionAndSearch();
        Scroll();
        ChangesAndResume();
        Console.WriteLine("Vim acceptance passed.");
        return 0;
    }
}

