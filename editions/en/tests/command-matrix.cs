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
        Problem(scene, "mkdir work", "already exists");
        Expect(scene, "cd work/reads");
        Equal("/lab/work/reads", scene.Cwd, "cd changes directory");
        Expect(scene, "cd -", "/lab");
        Equal("/lab/work/reads", scene.Env["OLDPWD"], "cd - updates OLDPWD");
        Problem(scene, "cd missing", "no such file or directory");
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
        Problem(scene, "ls absent", "no such file or directory");
        Expect(scene, "chmod +x work/reads/sample.txt");
        Expect(scene, "test -x work/reads/sample.txt");
        Expect(scene, "rmdir work/empty");
        Equal(false, scene.Files.ContainsKey("/lab/work/empty"), "rmdir removes empty directory");
        Problem(scene, "rmdir work/reads", "cannot remove the root or a nonempty directory");
        Equal(true, scene.Files.ContainsKey("/lab/work/reads/sample.txt"), "rmdir failure preserves children");

        Expect(scene, "cp -r work/reads copies");
        Equal("dataset\n", Content(scene, "copies/sample.txt"), "cp copies nested content");
        Expect(scene, "printf '%s\\n' replacement > work/reads/sample.txt");
        Expect(scene, "cp -n work/reads/sample.txt copies/sample.txt");
        Equal("dataset\n", Content(scene, "copies/sample.txt"), "cp -n preserves target content");
        Problem(scene, "cp -r work work/descendant", "Source and destination overlap");
        Equal(false, scene.Files.ContainsKey("/lab/work/descendant"), "overlapping copy creates no destination");
        Expect(scene, "mv copies/sample.txt renamed.txt");
        Equal("dataset\n", Content(scene, "renamed.txt"), "mv preserves content");
        Equal(false, scene.Files.ContainsKey("/lab/copies/sample.txt"), "mv removes source");
        Expect(scene, "mv -n work/reads/sample.txt renamed.txt");
        Equal("replacement\n", Content(scene, "work/reads/sample.txt"), "mv -n preserves source");
        Equal("dataset\n", Content(scene, "renamed.txt"), "mv -n preserves target");

        Expect(scene, "du -ah --max-depth=1 work", "12\twork/reads\n12\twork");
        Expect(scene, "du -sh renamed.txt", "8\trenamed.txt");
        Problem(scene, "du -d -1 work", "requires a nonnegative integer");
        Expect(scene, "tar -czf pack.tgz -C work reads");
        Expect(scene, "tar -tzf pack.tgz", "reads/\nreads/.hidden\nreads/sample.txt");
        Equal("replacement\n", scene.Files["/lab/pack.tgz"].Members["reads/sample.txt"].Text,
            "tar preserves archived file content");
        Expect(scene, "mkdir restore");
        Problem(scene, "tar -xzf pack.tgz -C restore absent", "requested member missing");
        Equal(false, scene.Files.ContainsKey("/lab/restore/reads"), "tar rejects missing members before extraction");
        Expect(scene, "tar -xzf pack.tgz -C restore reads/sample.txt");
        Equal("replacement\n", Content(scene, "restore/reads/sample.txt"), "tar extracts selected file");
        Equal(false, scene.Files.ContainsKey("/lab/restore/reads/.hidden"), "tar omits unselected file");
        Problem(scene, "rm restore", "is a directory");
        Expect(scene, "rm -rf restore absent");
        Equal(false, scene.Files.Keys.Any(path => path == "/lab/restore" || path.StartsWith("/lab/restore/", StringComparison.Ordinal)),
            "rm -rf removes the directory tree");
        Problem(scene, "rm -rf /", "cannot remove");
        Equal(true, scene.Files["/"].Dir, "rm retains root directory");

        Expect(scene, "basename /lab/work/reads/sample.txt .txt", "sample");
        Expect(scene, "dirname /lab/work/reads/ sample.txt", "/lab/work\n.");
        Problem(scene, "basename", "Usage");
        Problem(scene, "dirname", "Usage");
    }

    private void Text()
    {
        Scene scene = Lab();
        Expect(scene, "echo -e 'one\\ttwo'", "one\ttwo");
        Expect(scene, "echo -n 'no newline' > record");
        Equal("no newline", Content(scene, "record"), "echo -n omits newline");
        Expect(scene, "printf '%s:%d:%b:%%\\n' 'A B' -2 'C\\tD'", "A B:-2:C\tD:%");
        Problem(scene, "printf '%d' invalid", "expected an integer");
        Expect(scene, "printf '%s\\n' alpha β alpha > rows");
        Expect(scene, "cat -n rows", "     1\talpha\n     2\tβ\n     3\talpha");
        Problem(scene, "cat absent", "no such file or directory");
        Expect(scene, "head -n 2 rows", "alpha\nβ");
        Expect(scene, "tail -n1 rows", "alpha");
        Problem(scene, "head -n invalid rows", "invalid line count");
        Problem(scene, "tail -n invalid rows", "invalid line count");
        Expect(scene, "wc -lwc rows", "3 3 15 rows");
        Expect(scene, "grep -inF ALPHA rows", "1:alpha\n3:alpha");
        Expect(scene, "grep -qF absent rows", "", 1);
        Problem(scene, "grep '[' rows", "invalid regular expression");
        Expect(scene, "sort -u rows", "alpha\nβ");
        Expect(scene, "printf '%s\\n' 10 -2 2 | sort -nr", "10\n2\n-2");
        Expect(scene, "uniq -c rows", "      1 alpha\n      1 β\n      1 alpha");
        Expect(scene, "sort rows | uniq -c", "      2 alpha\n      1 β");
        Problem(scene, "sort -Q rows", "Unsupported option");
        Problem(scene, "uniq absent", "no such file or directory");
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
        Problem(scene, "[ -z ''", "missing ]");
        Expect(scene, "for label in 'A B' C; do printf '[%s]\\n' \"$label\"; done", "[A B]\n[C]");
        Expect(scene, "if false; then echo wrong; else echo selected; fi", "selected");
        Problem(scene, "if true; then echo incomplete", "Missing fi", 2);

        Expect(scene, "export LABEL='A B'");
        Equal("A B", scene.Env["LABEL"], "export sets environment value");
        Expect(scene, "export", "export HOME=/lab\nexport LABEL='A B'\nexport label=C");
        Expect(scene, "env", "HOME=/lab\nLABEL=A B\nlabel=C");
        Expect(scene, "printenv LABEL", "A B");
        Expect(scene, "LABEL=local printenv LABEL", "local");
        Equal("A B", scene.Env["LABEL"], "assignment for one command is restored");
        Expect(scene, "unset LABEL");
        Equal(false, scene.Env.ContainsKey("LABEL"), "unset removes variable");
        Problem(scene, "export 2BAD=value", "invalid variable name");
        Problem(scene, "unset name=value", "invalid variable name");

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
        Problem(scene, "./setup.sh direct", "permission denied", 126);
        Expect(scene, "chmod +x setup.sh");
        Expect(scene, "./setup.sh direct", "ready:direct");
        Problem(scene, "bash -c", "Usage");
        Problem(scene, "command-matrix-unknown", "command not found", 127);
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
            Problem(scene, name + " config | cat", "on its own in the terminal", 0);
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
        Problem(scene, "cp -rn src dest", "cannot overwrite destination");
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

        Expect(scene, "mkdir left right");
        Expect(scene, "pwd; cd left | cat; pwd", "/lab\n/lab");
        Expect(scene, "printf '%s\\n' 'export FLAG=inner' 'printf kept > staged' > stage.sh");
        Expect(scene, "export FLAG=outer; source stage.sh | cat; printenv FLAG; cat staged", "outer\nkept");
        Expect(scene, "false; true | printf '%s\\n' \"$?\"", "1");
        Expect(scene, "false | true; echo $?; true | false; echo $?", "0\n1");

        Expect(scene, "printf original > rows");
        Expect(scene, "cat < rows > rows; wc -c rows", "0 rows");
        Expect(scene, "printf discarded > first; printf kept > first > second; wc -c first second", "0 first\n4 second");
        Expect(scene, "cat absent 2>&1 > ignored | grep -qF absent; echo $?; wc -c ignored", "0\n0 ignored");
        Expect(scene, "cat absent > joined 2>&1; grep -qF absent joined");

        Expect(scene, "touch left/a right/b");
        Expect(scene, "tar -cf mixed.tar -C left a -C ../right b; tar -tf mixed.tar", "a\nb");
        Expect(scene, "mkdir locked; touch locked/entry; chmod 600 locked");
        Problem(scene, "df locked/entry", "Permission denied");
        Equal(true, Evaluate(scene, "df locked", 0).Contains("/dev/vda1"), "df can stat the directory itself");

        Expect(scene, "printf '%s\\n' alternate > stdin-file");
        Expect(scene, "printf '%s\\n' one two | bash -c 'head -n 1 > one; cat < stdin-file > override; cat > two; cat > empty'");
        Equal("one\n", Content(scene, "one"), "nested script receives and consumes the first line of piped input");
        Equal("alternate\n", Content(scene, "override"), "explicit redirect supplies its own input");
        Equal("two\n", Content(scene, "two"), "explicit redirect leaves inherited input available for the next command");
        Equal("", Content(scene, "empty"), "reading to EOF consumes the remaining piped input");
        Expect(scene, "printf '%s\\n' 'cat > sourced' > capture.sh; source capture.sh < stdin-file");
        Equal("alternate\n", Content(scene, "sourced"), "sourced script receives redirected input");

        Expect(scene, "LABEL=run; printf '%s\\n' \"$LABEL报告\" $LABEL标签 '${LABEL}报告'",
            "run报告\nrun标签\n${LABEL}报告");
        Expect(scene, "LABEL=run; cat <<EOF > here.txt\n~/报告\n项目=\\\"$LABEL\\\"\n副本=$LABEL目录\n原样=\\$LABEL\n续\\\n行\nEOF");
        Equal("~/报告\n项目=\\\"run\\\"\n副本=run目录\n原样=$LABEL\n续行\n", Content(scene, "here.txt"),
            "expanded here-document preserves quotes and handles its own escape rules");

        scene.Files["/lab/virtual.bin"] = new Node { Size = 52428800 };
        Expect(scene, "wc -c virtual.bin", "52428800 virtual.bin");
        Expect(scene, "printf '%s' 中文 >> virtual.bin; wc -lwc virtual.bin", "0 1 52428806 virtual.bin");
        Expect(scene, "printf '%s' 中文 > preserved.txt; tar -cf preserved.tar preserved.txt");
        Expect(scene, "wc -c preserved.tar /dev/null", "6 preserved.tar\n0 /dev/null");
        Problem(scene, "cat preserved.tar", "archive file");
        string archive = Json.Dump(scene.Files["/lab/preserved.tar"]);
        Expect(scene, "true >> preserved.tar");
        Problem(scene, "printf '%s' extra >> preserved.tar", "cannot append text to an archive");
        Equal(archive, Json.Dump(scene.Files["/lab/preserved.tar"]), "failed text append preserves all virtual archive data");

        Expect(scene, "mkdir -p moving/sub; echo accessible > moving/sub/data; cd moving/sub");
        Expect(scene, "bash -c 'cd /; mv /lab/moving /lab/moved | cat'; cat data; pwd", "accessible\n/lab/moved/sub");
        Equal("/lab/moved/sub", scene.Cwd, "outer directory follows a rename inside nested script and pipe scopes");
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
