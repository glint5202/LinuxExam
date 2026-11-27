using System;
using System.Collections.Generic;
using System.Linq;
using LinuxExam;

public sealed class CommandMatrix
{
    private readonly HashSet<string> covered = new HashSet<string>(StringComparer.Ordinal);
    private int commandCount;

    private CommandMatrix() { }

    private static void Equal<T>(T expected, T actual, string label)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException(label + ": expected [" + expected + "], got [" + actual + "]");
    }

    private string Evaluate(Scene scene, string code, int status)
    {
        string output = Shell.Run(scene, code);
        Equal(status, scene.ExitCode, "status of " + code + " with output [" + output + "]");
        commandCount++;
        return output;
    }

    private void Expect(Scene scene, string code, string output = "", int status = 0)
    {
        Equal(output, Evaluate(scene, code, status), code);
        string name = code.Split(' ')[0];
        if (status == 0 || name == "false") covered.Add(name);
    }

    private void Problem(Scene scene, string code, string diagnostic, int status = 1)
    {
        string output = Evaluate(scene, code, status);
        Equal(true, output.Contains(diagnostic), code + " diagnostic [" + output + "]");
    }

    private static Scene Lab()
    {
        var scene = new Scene { Cwd = "/lab" };
        scene.Files["/lab"] = new Node { Dir = true };
        scene.Env["HOME"] = "/lab";
        return scene;
    }

    private static string Content(Scene scene, string relative)
    {
        return scene.Files["/lab/" + relative].Text;
    }

    private void Files()
    {
        Scene scene = Lab();
        Expect(scene, "pwd", "/lab");
        Expect(scene, "mkdir -p work/reads work/empty");
        Equal(true, scene.Files["/lab/work/reads"].Dir, "mkdir creates nested directory");
        Problem(scene, "mkdir work", "已存在");
        Expect(scene, "cd work/reads");
        Equal("/lab/work/reads", scene.Cwd, "cd changes directory");
        Expect(scene, "cd -", "/lab");
        Equal("/lab/work/reads", scene.Env["OLDPWD"], "cd - updates OLDPWD");
        Problem(scene, "cd missing", "没有那个文件或目录");
        Equal("/lab", scene.Cwd, "failed cd preserves cwd");

        Expect(scene, "touch work/reads/.hidden work/reads/sample.txt");
        Expect(scene, "touch -c work/reads/absent");
        Equal("", Content(scene, "work/reads/sample.txt"), "touch creates an empty file");
        Equal(false, scene.Files.ContainsKey("/lab/work/reads/absent"), "touch -c leaves absent file absent");
        Expect(scene, "printf '%s\\n' dataset > work/reads/sample.txt");
        Expect(scene, "touch work/reads/sample.txt");
        Equal("dataset\n", Content(scene, "work/reads/sample.txt"), "touch preserves content");
        Expect(scene, "ls -1 work/reads", "sample.txt");
        Expect(scene, "ls -A1 work/reads", ".hidden\nsample.txt");
        Problem(scene, "ls absent", "没有那个文件或目录");
        Expect(scene, "chmod +x work/reads/sample.txt");
        Expect(scene, "test -x work/reads/sample.txt");
        Expect(scene, "rmdir work/empty");
        Equal(false, scene.Files.ContainsKey("/lab/work/empty"), "rmdir removes empty directory");
        Problem(scene, "rmdir work/reads", "无法删除非空目录");
        Equal(true, scene.Files.ContainsKey("/lab/work/reads/sample.txt"), "rmdir failure preserves children");

        Expect(scene, "cp -r work/reads copies");
        Equal("dataset\n", Content(scene, "copies/sample.txt"), "cp copies nested content");
        Expect(scene, "printf '%s\\n' replacement > work/reads/sample.txt");
        Expect(scene, "cp -n work/reads/sample.txt copies/sample.txt");
        Equal("dataset\n", Content(scene, "copies/sample.txt"), "cp -n preserves target content");
        Problem(scene, "cp -r work work/descendant", "源与目标重叠");
        Equal(false, scene.Files.ContainsKey("/lab/work/descendant"), "overlapping copy creates no destination");
        Expect(scene, "mv copies/sample.txt renamed.txt");
        Equal("dataset\n", Content(scene, "renamed.txt"), "mv preserves content");
        Equal(false, scene.Files.ContainsKey("/lab/copies/sample.txt"), "mv removes source");
        Expect(scene, "mv -n work/reads/sample.txt renamed.txt");
        Equal("replacement\n", Content(scene, "work/reads/sample.txt"), "mv -n preserves source");
        Equal("dataset\n", Content(scene, "renamed.txt"), "mv -n preserves target");

        Expect(scene, "du -ah --max-depth=1 work", "12\twork/reads\n12\twork");
        Expect(scene, "du -sh renamed.txt", "8\trenamed.txt");
        Problem(scene, "du -d -1 work", "需要非负整数");
        Expect(scene, "tar -czf pack.tgz -C work reads");
        Expect(scene, "tar -tzf pack.tgz", "reads/\nreads/.hidden\nreads/sample.txt");
        Equal("replacement\n", scene.Files["/lab/pack.tgz"].Members["reads/sample.txt"].Text,
            "tar preserves archived file content");
        Expect(scene, "mkdir restore");
        Problem(scene, "tar -xzf pack.tgz -C restore absent", "归档中缺少请求的成员");
        Equal(false, scene.Files.ContainsKey("/lab/restore/reads"), "tar rejects missing members before extraction");
        Expect(scene, "tar -xzf pack.tgz -C restore reads/sample.txt");
        Equal("replacement\n", Content(scene, "restore/reads/sample.txt"), "tar extracts selected file");
        Equal(false, scene.Files.ContainsKey("/lab/restore/reads/.hidden"), "tar omits unselected file");
        Problem(scene, "rm restore", "是目录");
        Expect(scene, "rm -rf restore absent");
        Equal(false, scene.Files.Keys.Any(path => path == "/lab/restore" || path.StartsWith("/lab/restore/", StringComparison.Ordinal)),
            "rm -rf removes the directory tree");
        Problem(scene, "rm -rf /", "不能删除");
        Equal(true, scene.Files["/"].Dir, "rm retains root directory");

        Expect(scene, "basename /lab/work/reads/sample.txt .txt", "sample");
        Expect(scene, "dirname /lab/work/reads/ sample.txt", "/lab/work\n.");
        Problem(scene, "basename", "用法");
        Problem(scene, "dirname", "用法");
    }

    private void Text()
    {
        Scene scene = Lab();
        Expect(scene, "echo -e 'one\\ttwo'", "one\ttwo");
        Expect(scene, "echo -n 'no newline' > record");
        Equal("no newline", Content(scene, "record"), "echo -n omits newline");
        Expect(scene, "printf '%s:%d:%b:%%\\n' 'A B' -2 'C\\tD'", "A B:-2:C\tD:%");
        Problem(scene, "printf '%d' invalid", "需要整数");
        Expect(scene, "printf '%s\\n' alpha β alpha > rows");
        Expect(scene, "cat -n rows", "     1\talpha\n     2\tβ\n     3\talpha");
        Problem(scene, "cat absent", "没有那个文件或目录");
        Expect(scene, "head -n 2 rows", "alpha\nβ");
        Expect(scene, "tail -n1 rows", "alpha");
        Problem(scene, "head -n invalid rows", "行数无效");
        Problem(scene, "tail -n invalid rows", "行数无效");
        Expect(scene, "wc -lwc rows", "3 3 15 rows");
        Expect(scene, "grep -inF ALPHA rows", "1:alpha\n3:alpha");
        Expect(scene, "grep -qF absent rows", "", 1);
        Problem(scene, "grep '[' rows", "无效的正则表达式");
        Expect(scene, "sort -u rows", "alpha\nβ");
        Expect(scene, "printf '%s\\n' 10 -2 2 | sort -nr", "10\n2\n-2");
        Expect(scene, "uniq -c rows", "      1 alpha\n      1 β\n      1 alpha");
        Expect(scene, "sort rows | uniq -c", "      2 alpha\n      1 β");
        Problem(scene, "sort -Q rows", "不支持的选项");
        Problem(scene, "uniq absent", "没有那个文件或目录");
    }

    private void Script()
    {
        Scene scene = Lab();
        Expect(scene, "false", "", 1);
        Expect(scene, "true");
        Expect(scene, ": ignored");
        Expect(scene, "test 4 -gt 3");
        Expect(scene, "test -f missing", "", 1);
        Expect(scene, "[ 'with spaces' = 'with spaces' ]");
        Problem(scene, "[ -z ''", "缺少 ]");
        Expect(scene, "for label in 'A B' C; do printf '[%s]\\n' \"$label\"; done", "[A B]\n[C]");
        Expect(scene, "if false; then echo wrong; else echo selected; fi", "selected");
        Problem(scene, "if true; then echo incomplete", "缺少 fi", 2);

        Expect(scene, "export LABEL='A B'");
        Equal("A B", scene.Env["LABEL"], "export sets environment value");
        Expect(scene, "export", "export HOME=/lab\nexport LABEL='A B'\nexport label=C");
        Expect(scene, "env", "HOME=/lab\nLABEL=A B\nlabel=C");
        Expect(scene, "printenv LABEL", "A B");
        Expect(scene, "LABEL=local printenv LABEL", "local");
        Equal("A B", scene.Env["LABEL"], "assignment for one command is restored");
        Expect(scene, "unset LABEL");
        Equal(false, scene.Env.ContainsKey("LABEL"), "unset removes variable");
        Problem(scene, "export 2BAD=value", "无效的变量名");
        Problem(scene, "unset name=value", "无效的变量名");

        Expect(scene, "bash -c 'export CHILD=only; mkdir sub; cd sub; printf \"%s:%s\\n\" \"$0\" \"$1\"' runner 'with spaces'",
            "runner:with spaces");
        Equal("/lab", scene.Cwd, "bash isolates current directory");
        Equal(false, scene.Env.ContainsKey("CHILD"), "bash isolates environment");
        Equal(true, scene.Files["/lab/sub"].Dir, "bash persists virtual file operations");
        Expect(scene, "cat > setup.sh <<'SCRIPT'\nexport SETUP=ready\nprintf '%s:%s\\n' \"$SETUP\" \"$1\"\nSCRIPT");
        Expect(scene, "sh setup.sh child", "ready:child");
        Equal(false, scene.Env.ContainsKey("SETUP"), "sh isolates environment");
        Expect(scene, "source setup.sh current", "ready:current");
        Equal("ready", scene.Env["SETUP"], "source changes caller environment");
        Expect(scene, "unset SETUP");
        Expect(scene, ". setup.sh alias", "ready:alias");
        Equal("ready", scene.Env["SETUP"], "dot changes caller environment");
        Problem(scene, "./setup.sh direct", "权限不足", 126);
        Expect(scene, "chmod +x setup.sh");
        Expect(scene, "./setup.sh direct", "ready:direct");
        Problem(scene, "bash -c", "用法");
        Problem(scene, "command-matrix-unknown", "未找到命令", 127);
    }

    private void Editor()
    {
        Scene scene = Lab();
        scene.Files["/lab/config"] = new Node { Text = "threads=4\n" };
        foreach (string name in new[] { "vi", "vim" })
        {
            string output = Evaluate(scene, name + " config", 0);
            string before = Content(scene, "config");
            Equal(true, output.Contains(before.TrimEnd('\n')), name + " shows buffer contents");
            Equal("vim", scene.Mode, name + " enters editor");
            Shell.Keys(scene, "A enabled<Esc>:wq<Enter>");
            Equal("", scene.Mode, name + " exits after save");
            Equal(before.TrimEnd('\n') + " enabled\n", Content(scene, "config"), name + " saves modifications");
            covered.Add(name);
            Problem(scene, name + " config | cat", "需要在终端中单独运行", 0);
            Equal("", scene.Mode, name + " does not enter editor inside pipeline");
        }
        Expect(scene, "clear");
        Equal("clear", scene.Trace.Last(), "clear is recorded for the terminal");
        Equal("threads=4 enabled enabled\n", Content(scene, "config"), "clear preserves the edited file");
    }

    private void Regressions()
    {
        Scene scene = Lab();
        scene.Files["/lab/a.txt"] = new Node { Text = "A" };
        scene.Files["/lab/z.txt"] = new Node { Text = "longer" };
        Expect(scene, "ls -S", "z.txt\na.txt");
        Expect(scene, "mkdir -p src/nested dest/src");
        Expect(scene, "touch src/nested/child dest/src/nested");
        Problem(scene, "cp -rn src dest", "无法覆盖现有目标");
        Equal(false, scene.Files.ContainsKey("/lab/dest/src/nested/child"), "cp -rn does not create children under a file");
        Equal(false, scene.Files["/lab/dest/src/nested"].Dir, "cp -rn preserves the existing file");

        Expect(scene, "printf '%s\\n' 10 02 2 10 | sort -nu", "02\n10");
        Expect(scene, "printf '%s\\n' 9007199254740993 9007199254740992 2.010 2.01 -0.01 -0.0101 | sort -nu",
            "-0.0101\n-0.01\n2.010\n9007199254740992\n9007199254740993");
        Expect(scene, "printf '%s\\n' 1K 1.0K 2K | sort -hu", "1K\n2K");
        Expect(scene, "printenv MISSING HOME OTHER_MISSING", "/lab", 1);
        Expect(scene, "printenv MISSING", "", 1);

        Expect(scene, "cat > args.sh <<'SCRIPT'\nprintf '%s:%s:%s\\n' \"$0\" \"$1\" \"$#\"\nSCRIPT");
        Expect(scene, "bash -c 'source args.sh; . args.sh overridden; source args.sh' outer original",
            "outer:original:1\nouter:overridden:1\nouter:original:1");
        Expect(scene, "printf '%s\\n' 'echo \"$?\"' > status.sh");
        Expect(scene, "false; . status.sh", "1");
    }

    public static void Run()
    {
        var matrix = new CommandMatrix();
        matrix.Files();
        matrix.Text();
        matrix.Script();
        matrix.Editor();
        matrix.Regressions();

        var scene = new Scene();
        scene.Machine.ToolkitCudaVersion = "12.4";
        string[] resources = { "top", "ps", "lscpu", "nproc", "free", "uptime", "df", "lsblk",
            "nvidia-smi", "nvcc", "kill", "hostname" };
        var expected = Programs.CommandNames(scene).Except(resources).Concat(new[] { ":", "[", ".", "for", "if" });
        string[] missing = expected.Except(matrix.covered).OrderBy(name => name, StringComparer.Ordinal).ToArray();
        Equal("", String.Join(", ", missing), "registered shell names missing from the command matrix");
        Console.WriteLine("Shell command matrix passed ({0} names, {1} command lines).", expected.Count(), matrix.commandCount);
    }
}
