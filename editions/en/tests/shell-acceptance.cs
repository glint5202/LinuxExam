using System;
using System.Collections.Generic;
using System.Linq;
using LinuxExam;

public static class ShellAcceptance
{
    private static void Equal<T>(T expected, T actual, string label)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException(label + ": expected [" + expected + "], got [" + actual + "]");
    }

    private static void Command(Scene scene, string command, string output = "", int exit = 0)
    {
        Equal(output, Shell.Run(scene, command), command);
        Equal(exit, scene.ExitCode, "status after " + command);
    }

    private static void Completion(Scene scene, string line, string expected, params string[] candidates)
    {
        ShellCompletion completion = Shell.Complete(scene, line, line.Length);
        Equal(expected, completion.Line, "completion for " + line);
        Equal(expected.Length, completion.Caret, "completion caret for " + line);
        Equal(String.Join("|", candidates), String.Join("|", completion.Candidates), "completion candidates for " + line);
    }

    private static void CheckCompletion()
    {
        var scene = new Scene();
        scene.Env["HOME"] = "/home/student";
        Command(scene, "mkdir -p ~/workspace/reads ~/workspace/reads_backup; cd ~/workspace");
        Command(scene, "touch reads/run_A.txt reads/run_B.txt reads/.hidden");
        Command(scene, "echo notes > 'notes draft.txt'; echo apostrophe > \"name's.txt\"; echo star > 'a*b.txt'");
        Command(scene, "echo 'echo script' > run.sh; chmod +x run.sh");
        Command(scene, "false", "", 1);
        scene.Templates.Add(new ProgramTemplate { Name = "sampletool", Aliases = new List<string> { "stool" } });
        string before = Json.Dump(scene);

        Completion(scene, "pw", "pwd ");
        Completion(scene, "nv", "nv", "nvcc", "nvidia-smi");
        Completion(scene, "samp", "sampletool ");
        Completion(scene, "echo word | sto", "echo word | stool ");
        Completion(scene, "echo 'a|b;c' && LABEL=run gre", "echo 'a|b;c' && LABEL=run grep ");
        Completion(scene, "ls < notes\\ d", "ls < notes\\ draft.txt ");
        Completion(scene, "cat 2>notes\\ d", "cat 2>notes\\ draft.txt ");
        Completion(scene, "cat 2>&1; sor", "cat 2>&1; sort ");
        Completion(scene, "cd re", "cd reads");
        Completion(scene, "cd reads", "cd reads", "reads/", "reads_backup/");
        Completion(scene, "cd reads_b", "cd reads_backup/");
        Completion(scene, "cd notes", "cd notes");
        Completion(scene, "cd ~", "cd ~/");
        Completion(scene, "ls ../work", "ls ../workspace/");
        Completion(scene, "ls /home/stu", "ls /home/student/");
        Completion(scene, "ls reads/r", "ls reads/run_");
        Completion(scene, "ls reads/run_", "ls reads/run_", "reads/run_A.txt", "reads/run_B.txt");
        Completion(scene, "ls reads/", "ls reads/run_");
        Completion(scene, "ls reads/.", "ls reads/.hidden ");
        Completion(scene, "cat notes", "cat notes\\ draft.txt ");
        Completion(scene, "cat \"notes", "cat \"notes draft.txt\" ");
        Completion(scene, "cat \"notes\"", "cat \"notes draft.txt\" ");
        Completion(scene, "cat 'name", "cat 'name'\\''s.txt' ");
        Completion(scene, "cat a\\*", "cat a\\*b.txt ");
        Completion(scene, "./ru", "./run.sh ");
        Completion(scene, "./notes", "./notes");
        Completion(scene, "echo word # gr", "echo word # gr");
        Completion(scene, "cat $(touch surprise)", "cat $(touch surprise)");

        var mid = Shell.Complete(scene, "cat notesBAD | head", "cat notes".Length);
        Equal("cat notes\\ draft.txt | head", mid.Line, "complete a token before another command");
        Equal("cat notes\\ draft.txt".Length, mid.Caret, "caret stops before existing separator");
        mid = Shell.Complete(scene, "cd reads_bBAD/sub", "cd reads_b".Length);
        Equal("cd reads_backup/sub", mid.Line, "retain existing path segments after a directory completion");
        Equal("cd reads_backup/".Length, mid.Caret, "caret after the completed path segment");
        mid = Shell.Complete(scene, "cd \"reads_bBAD\" && pwd", "cd \"reads_b".Length);
        Equal("cd \"reads_backup/\" && pwd", mid.Line, "preserve a closing directory quote during mid-line completion");
        Equal("cd \"reads_backup/".Length, mid.Caret, "caret remains within a quoted directory for continued entry");
        Equal(before, Json.Dump(scene), "completion leaves the complete scene unchanged");
        Command(scene, Shell.Complete(scene, "cat notes", "cat notes".Length).Line, "notes");
        Command(scene, Shell.Complete(scene, "cat 'name", "cat 'name".Length).Line, "apostrophe");
        Command(scene, Shell.Complete(scene, "cat a\\*", "cat a\\*".Length).Line, "star");
        Command(scene, Shell.Complete(scene, "./ru", "./ru".Length).Line, "script");

        scene.Mode = "vim";
        Completion(scene, "pw", "pw");
        scene.Mode = "";
        scene.Machine.ToolkitCudaVersion = "";
        Completion(scene, "nv", "nvidia-smi ");
    }

    private static void CheckLsColorOptions()
    {
        var scene = new Scene();
        Command(scene, "mkdir -p reads/qc; touch reads/sample.fq reads/.hidden ./--color");
        foreach (string option in new[] { "--color", "--color=auto", "--color=always", "--color=never" })
            Command(scene, "ls -A1 " + option + " reads", ".hidden\nqc\nsample.fq");
        Command(scene, "ls -- --color", "--color");
        Command(scene, "ls --color=invalid reads", "Unsupported option: --color=invalid", 1);
        Command(scene, "cat --color", "Unsupported option: --color", 1);
    }

    private static void CheckLsModificationOrder()
    {
        var scene = new Scene();
        scene.Files["/z.old"] = new Node { Text = "seed\n" };
        scene.Files["/a.old"] = new Node();
        scene.Files["/y.dir"] = new Node { Dir = true };
        scene.Files["/b.dir"] = new Node { Dir = true };
        var legacy = new System.Web.Script.Serialization.JavaScriptSerializer();
        var oldNode = scene.Files["/z.old"];
        Equal(legacy.Serialize(new { oldNode.Dir, oldNode.Text, oldNode.Size, oldNode.Executable, oldNode.Members }),
            Json.Dump(oldNode), "legacy node preserves paper digest fields");
        Command(scene, "ls -t", "a.old\nb.dir\ny.dir\nz.old");
        Command(scene, "ls -tr", "z.old\ny.dir\nb.dir\na.old");
        Command(scene, "touch z.old; touch a.old; touch -c y.dir missing");
        Command(scene, "ls -td z.old y.dir a.old", "y.dir\na.old\nz.old");
        Command(scene, "cat z.old", "seed");
        Command(scene, "printf '+append' >> z.old");
        Command(scene, "ls -t", "z.old\ny.dir\na.old\nb.dir");
        Command(scene, "printf replacement > a.old");
        Command(scene, "true >> z.old; chmod 600 z.old");
        Command(scene, "ls -t", "a.old\nz.old\ny.dir\nb.dir");
        Command(scene, "touch b.dir/child; mkdir y.dir/sub");
        Command(scene, "ls -t", "y.dir\nb.dir\na.old\nz.old");
        Command(scene, "rm b.dir/child");
        Command(scene, "ls -t", "b.dir\ny.dir\na.old\nz.old");
        Command(scene, "rmdir y.dir/sub");
        Command(scene, "ls -t", "y.dir\nb.dir\na.old\nz.old");

        scene = Json.Parse<Scene>(Json.Dump(scene));
        Command(scene, "ls -t", "y.dir\nb.dir\na.old\nz.old");
        Shell.Run(scene, "vim z.old");
        Shell.Keys(scene, "Goadded<Esc>:wq<Enter>");
        Equal("", scene.Mode, "vim write leaves the editor");
        Command(scene, "ls -t", "z.old\ny.dir\nb.dir\na.old");
        Command(scene, "cp -p z.old saved; mv saved renamed");
        Command(scene, "ls -td z.old renamed", "renamed\nz.old");
        Command(scene, "ls -tdr z.old renamed", "z.old\nrenamed");
        Command(scene, "cp z.old copied");
        Command(scene, "ls -td z.old copied", "copied\nz.old");
        Command(scene, "touch latest");
        Command(scene, "ls -tS | head -n 2", "copied\nrenamed");
        Command(scene, "ls -St | head -n 2", "latest\ncopied");

        var atLimit = new Scene();
        atLimit.Files["/a"] = new Node { ModifiedOrder = long.MaxValue - 1 };
        atLimit.Files["/b"] = new Node { ModifiedOrder = long.MaxValue - 1 };
        atLimit.Files["/file.tar"] = new Node { ModifiedOrder = long.MaxValue, Members = new Dictionary<string, Node>
        {
            { "extracted", new Node { ModifiedOrder = long.MaxValue - 1 } }
        }};
        atLimit.Files["/legacy"] = new Node();
        atLimit = Json.Clone(atLimit);
        Command(atLimit, "ls -t", "file.tar\na\nb\nlegacy");
        Command(atLimit, "tar -xf file.tar; touch z.new; touch y.new");
        Command(atLimit, "ls -t", "y.new\nz.new\nfile.tar\na\nb\nextracted\nlegacy");
        Command(atLimit, "ls -tr", "legacy\nextracted\nb\na\nfile.tar\nz.new\ny.new");
    }

    private static void CheckArchiveOutputLimit()
    {
        var scene = new Scene();
        Command(scene, "mkdir -p source target/source");
        string suffix = "-" + new string('x', 190);
        for (int i = 0; i < 820; i++)
            scene.Files.Add("/source/" + i.ToString("D4", System.Globalization.CultureInfo.InvariantCulture) + suffix,
                new Node { Text = "archived" });
        string original = "/target/source/0000" + suffix;
        scene.Files[original] = new Node { Text = "original", Mode = "0660" };
        Command(scene, "tar -cf snapshot.tar source");
        string before = Json.Dump(scene.Files);
        Command(scene, "tar -xvf snapshot.tar -C target", "Command output limit reached.", 1);
        Equal(true, before == Json.Dump(scene.Files), "verbose archive extraction failure preserves all original entries");
        Command(scene, "tar -xf snapshot.tar -C target");
        Equal("archived", scene.Files[original].Text, "extraction without verbose output remains available");
    }

    public static int Main(string[] args)
    {
        CommandMatrix.Run();
        PermissionsAcceptance.Run();
        CheckCompletion();
        CheckLsColorOptions();
        CheckLsModificationOrder();
        CheckArchiveOutputLimit();
        var scene = new Scene();
        scene.Env["HOME"] = "/home/student";
        Command(scene, "mkdir -p ~/lab/reads ~/lab/extracted && cd ~/lab && pwd", "/home/student/lab");
        Command(scene, "printf '%s\\n' alpha beta gamma > 'notes draft.txt'; head -n 2 'notes draft.txt' | tail -n1", "beta");
        Command(scene, "cat < 'notes draft.txt' | grep '^g' >> result; cat result", "gamma");
        Command(scene, "cat missing 2>/dev/null", "", 1);
        Command(scene, "cat missing 2>errors; grep -Fq missing errors; echo $?", "0");
        Command(scene, "cat missing 2>&1 | grep -Fq missing; echo $?", "0");
        Command(scene, "printf '%s\\n' $'a\\tready' $'b\\tbroken' | grep $'\\tready$'", "a\tready");
        Command(scene, "printf '%s\\n' $'a\\tready' $'b\\tbroken' | grep -E '[[:space:]]ready$'", "a\tready");
        Command(scene, "cat <<'DATA' > reads/a.fastq\n@a\nACCT\n+\n####\nDATA\nprintf '%s\\n' @b TTGC + '####' > reads/b.fastq");
        Command(scene, "touch reads/.hidden; cp 'notes draft.txt' 'notes copy.txt'; mv 'notes copy.txt' notes.txt; cat notes.txt", "alpha\nbeta\ngamma");
        Command(scene, "echo reads/*.fastq; echo ./reads/*.fastq; echo /home/student/lab/reads/*.fastq; echo 'reads/*.fastq'",
            "reads/a.fastq reads/b.fastq\n./reads/a.fastq ./reads/b.fastq\n/home/student/lab/reads/a.fastq /home/student/lab/reads/b.fastq\nreads/*.fastq");
        Command(scene, "tar -czf snapshot.tar.gz reads notes.txt");
        Equal("@a\nACCT\n+\n####\n", scene.Files["/home/student/lab/snapshot.tar.gz"].Members["reads/a.fastq"].Text, "archive member content");
        Command(scene, "tar -tzf snapshot.tar.gz", "notes.txt\nreads/\nreads/.hidden\nreads/a.fastq\nreads/b.fastq");
        Command(scene, "cat notes.txt > extracted/other.txt; tar -xzf snapshot.tar.gz -C extracted reads; cd extracted; tail -n2 reads/b.fastq", "+\n####");
        Command(scene, "cd ..; rm -rf extracted/reads; [ -e extracted/reads ]", "", 1);
        Command(scene, "echo $?; false && echo wrong || echo recovered; true || echo wrong && echo correct",
            "1\nrecovered\ncorrect");

        Command(scene, "cat > run.sh <<'SCRIPT'\n#!/usr/bin/env bash\nmkdir -p qc\nfor f in reads/*.fastq; do\n  name=$(basename \"$f\" .fastq)\n  if [ -s \"$f\" ]; then\n    printf '%s\\n' \"$name\" >> qc/names.txt\n  fi\ndone\nSCRIPT\nchmod +x run.sh\n./run.sh\ncat qc/names.txt", "a\nb");
        Equal(true, scene.Trace.Any(row => row == "test -s reads/a.fastq" || row == "[ -s reads/a.fastq ]"), "expanded trace");
        Command(scene, "[ -z \"$name\" ] && FOO=abc printenv FOO && echo \"left:${FOO}:right\"", "abc\nleft::right");
        Command(scene, "path=reads/sub/a.fastq; echo \"${path##*/}:${path#*/}:${path%.fastq}\"", "a.fastq:sub/a.fastq:reads/sub/a");
        Command(scene, "bash -c 'echo \"$#\"; for f; do printf \"[%s]\\n\" \"$f\"; done' example '' 'with spaces'",
            "2\n[]\n[with spaces]");

        Command(scene, "printf '%s\\n' alpha threads=4 gamma > config.ini");
        string vim = Shell.Run(scene, "vim config.ini");
        Equal(true, vim.Contains("threads=4"), "Vim file entry");
        Shell.Keys(scene, "2Gcc");
        Equal("insert", scene.Editor["mode"], "Vim insert mode");
        scene = Json.Clone(scene);
        Shell.Keys(scene, "threads=16<Esc>:wq<Enter>");
        Equal("", scene.Mode, "Vim exited");
        Command(scene, "cat config.ini", "alpha\nthreads=16\ngamma");
        Shell.Run(scene, "vim config.ini");
        Equal(true, Shell.Keys(scene, "2sAB<Esc>:q<Enter>").Contains("E37"), "Vim dirty quit refused");
        Shell.Keys(scene, ":q!<Enter>");
        Command(scene, "cat config.ini", "alpha\nthreads=16\ngamma");
        Shell.Run(scene, "vim config.ini");
        Shell.Keys(scene, "Gdd:wq<Enter>");
        Command(scene, "cat config.ini", "alpha\nthreads=16");

        scene.Machine.Processes.Add(new ProcessResource { Pid = 1912, Command = "analysis", MemoryMiB = 128 });
        string top = Shell.Run(scene, "top");
        Equal("top", scene.Mode, "top mode");
        Equal(true, top.Contains("1912"), "top lists process");
        string fresh = Shell.Refresh(scene);
        Equal(true, fresh != top, "top refresh changed frame");
        Shell.Keys(scene, "q");
        Equal("", scene.Mode, "top exited");
        Command(scene, "kill 1912; ps aux | grep -F 1912", "", 1);
        Equal(false, scene.Machine.Processes.Any(process => process.Pid == 1912), "killed simulated PID");

        if (args.Length == 2)
        {
            scene.Templates.Add(Json.Load<ProgramTemplate>(args[0]));
            Command(scene, "mkdir -p qc/a; fastqc -t 2 -o qc/a reads/a.fastq | head -n1", "Analysis complete for reads/a.fastq");
            Equal(true, scene.Files.ContainsKey("/home/student/lab/qc/a/a_fastqc.html"), "FastQC result file");
            scene.Templates.Add(Json.Load<ProgramTemplate>(args[1]));
            scene.Machine.Gpus.Add(new GpuResource { Index = 0, Name = "Training GPU 0", MemoryMiB = 4096 });
            scene.Machine.Gpus.Add(new GpuResource { Index = 1, Name = "Training GPU 1", MemoryMiB = 4096 });
            Command(scene, "CUDA_VISIBLE_DEVICES=1 predict --input reads/a.fastq", "Queued virtual job on GPU 0. Wrote prediction.txt.");
            Equal(1, scene.Machine.Processes.Single(process => process.Command == "predict").GpuIndex, "physical GPU selection");
            Equal(false, scene.Env.ContainsKey("CUDA_VISIBLE_DEVICES"), "CUDA override scoped to program");
            string live = Shell.Run(scene, "nvidia-smi -l 1");
            Equal("nvidia-smi", scene.Mode, "nvidia-smi live mode");
            Equal(true, live.Contains("Training GPU 1"), "nvidia-smi lists configured GPU");
            Shell.Keys(scene, "<Ctrl+C>");
            Equal("", scene.Mode, "nvidia-smi exited");
        }
        Console.WriteLine("Shell acceptance passed.");
        return 0;
    }
}
