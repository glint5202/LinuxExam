using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LinuxExam;

public static class ProgramsAcceptance
{
    private static int commands;

    private static void Check(bool passed, string detail)
    {
        if (!passed) throw new InvalidOperationException(detail);
    }

    private static string Run(Scene scene, string command, int exitCode = 0)
    {
        commands++;
        string text = Shell.Run(scene, command);
        Check(scene.ExitCode == exitCode, command + " status was " + scene.ExitCode + ": " + text);
        return text;
    }

    private static void Exact(Scene scene, string command, string expected, int exitCode = 0)
    {
        string actual = Run(scene, command, exitCode);
        Check(actual == expected, command + " expected [" + expected + "] but returned [" + actual + "]");
    }

    private static void Contains(Scene scene, string command, string expected, int exitCode = 0)
    {
        string actual = Run(scene, command, exitCode);
        Check(actual.Contains(expected), command + " expected text [" + expected + "] in [" + actual + "]");
    }

    private static string Row(string text, string prefix)
    {
        string line = text.Split('\n').Single(entry => entry.StartsWith(prefix, StringComparison.Ordinal));
        return string.Join(" ", line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
    }

    private static object SortJsonProperties(object value)
    {
        var fields = value as IDictionary<string, object>;
        if (fields != null)
        {
            var sorted = new SortedDictionary<string, object>(StringComparer.Ordinal);
            foreach (var field in fields) sorted.Add(field.Key, SortJsonProperties(field.Value));
            return sorted;
        }
        var items = value as object[];
        return items == null ? value : items.Select(SortJsonProperties).ToArray();
    }

    private static void FileContent(Scene scene, string path, string expected)
    {
        Node node;
        Check(scene.Files.TryGetValue(Shell.Path(scene, path), out node) && !node.Dir, "Missing virtual file: " + path);
        Check(node.Text == expected, path + " expected content [" + expected + "] but contained [" + node.Text + "]");
    }

    private static Scene OpenQuestion(Exam exam, string id)
    {
        Scene scene = exam.CreateEffectiveScene(exam.Questions.Single(question => question.Id == id));
        scene.Templates.AddRange(Json.Clone(exam.Templates));
        return scene;
    }

    private static void TestCpuMemoryAndDisks(Scene scene)
    {
        Exact(scene, "hostname", "training-node");
        Contains(scene, "lscpu", "Model name:            AMD EPYC 7313P 16-Core Processor");
        Contains(scene, "lscpu", "On-line CPU(s) list:   0-31");
        Exact(scene, "nproc", "32");
        Exact(scene, "nproc --all", "32");
        Check(Row(Run(scene, "free"), "Mem:") == "Mem: 67108864 9961472 57147392 0 0 57147392", "default memory in KiB");
        Check(Row(Run(scene, "free -k"), "Swap:") == "Swap: 8388608 65536 8323072", "swap in KiB");
        Check(Row(Run(scene, "free -b"), "Mem:") == "Mem: 68719476736 10200547328 58518929408 0 0 58518929408", "memory in bytes");
        Check(Row(Run(scene, "free -m"), "Mem:") == "Mem: 65536 9728 55808 0 0 55808", "memory in MiB");
        Check(Row(Run(scene, "free -g"), "Mem:") == "Mem: 64 9 54 0 0 54", "memory in GiB");
        string humanMemory = Run(scene, "free -h");
        Check(Row(humanMemory, "Mem:") == "Mem: 64G 9.5G 54.5G 0B 0B 54.5G", "human-readable memory");
        Exact(scene, "free --human", humanMemory);
        Exact(scene, "uptime", "10:00:00 up 1 day, 5:30,  1 user,  load average: 3.42, 2.15, 1.48");
        Exact(scene, "uptime -p", "up 1 day, 5 hours, 30 minutes");
        Exact(scene, "uptime --pretty", "up 1 day, 5 hours, 30 minutes");

        string disks = Run(scene, "df");
        Check(Row(disks, "/dev/vda1") == "/dev/vda1 83886080 27262976 56623104 33% /", "df root volume");
        Check(Row(disks, "/dev/vdb") == "/dev/vdb 8589934592 2415919104 6174015488 29% /data", "df 64-bit data volume size");
        Check(Row(Run(scene, "df -h /data"), "/dev/vdb") == "/dev/vdb 8T 2.3T 5.8T 29% /data", "df human units without filesystem type");
        Check(Row(Run(scene, "df -T /dev/vdb"), "/dev/vdb") == "/dev/vdb xfs 8589934592 2415919104 6174015488 29% /data",
            "df filesystem type with default units");
        string humanDisks = Run(scene, "df -hT /data");
        Check(Row(humanDisks, "/dev/vdb") == "/dev/vdb xfs 8T 2.3T 5.8T 29% /data", "df human readable data volume");
        Exact(scene, "df -Th /data/tiles/batch.bin", humanDisks);
        Exact(scene, "df --human-readable --print-type /dev/vdb", humanDisks);
        Contains(scene, "df /absent /data", "df: /absent: No such file or directory\nFilesystem", 1);
        Contains(scene, "df /absent", "df: /absent: No such file or directory", 1);
        Check(Row(Run(scene, "lsblk"), "vda1") == "vda1 80G part /", "lsblk partition and mount");
        string blockFilesystems = Run(scene, "lsblk -f");
        Check(Row(blockFilesystems, "vdb") == "vdb xfs 5.8T 29% /data", "lsblk filesystem and available space");
        Exact(scene, "lsblk --fs", blockFilesystems);

        Exact(scene, "du -sh /data/tiles", "50M\t/data/tiles");
        Exact(scene, "du -sk /data/tiles", "51200\t/data/tiles");
        Exact(scene, "du -sm /data/tiles", "50\t/data/tiles");
        Exact(scene, "du -a -d 0 /data/tiles", "51200\t/data/tiles");
        Exact(scene, "du -a -d1 /data/tiles", "51200\t/data/tiles/batch.bin\n51200\t/data/tiles");
        Exact(scene, "du --max-depth=1 /data", "51200\t/data/tiles\n51200\t/data");
        Exact(scene, "du --max-depth=0 /data", "51200\t/data");
        Contains(scene, "du /absent", "/absent", 1);
        Contains(scene, "du -d -1 /data", "du -d", 1);
        Contains(scene, "du --unsupported", "--unsupported", 1);

        foreach (string name in new[] { "hostname", "lscpu", "nproc", "free", "uptime", "df", "lsblk" })
            Exact(scene, name + " --unsupported", name + ": unsupported option or argument", 2);

        Scene large = Json.Clone(scene);
        large.Machine.MemoryMiB = int.MaxValue;
        Check(Row(Run(large, "free -b"), "Mem:").StartsWith("Mem: 2251799812636672 ", StringComparison.Ordinal),
            "free -b should retain all digits of the configured byte count");
    }

    private static void TestProcessMonitor(Scene scene)
    {
        Contains(scene, "ps", "PID TTY");
        Contains(scene, "ps -e", "render_job");
        string full = Run(scene, "ps -ef");
        Check(full.Contains("UID") && full.Contains("render_job --gpu 0 --input /data/tiles"), "full process command");
        Exact(scene, "ps -e -f", full);
        Exact(scene, "ps -f", full);
        Contains(scene, "ps aux", "USER         PID %CPU %MEM");
        Contains(scene, "ps -ef | grep render_job", "4821");
        Exact(scene, "ps --unsupported", "ps: unsupported option or argument", 2);
        Exact(scene, "top -bn2 | grep -F 'Cpu(s)' | wc -l", "2");
        Exact(scene, "top -b -n 2 -d 0.2 | grep -F 'Cpu(s)' | wc -l", "2");
        Contains(scene, "top -b", "Tasks:   4 total,   2 running,   2 sleeping");
        Contains(scene, "top -n1 -d2", "tile_stats");
        Check(scene.Mode == "", "one-shot top stays at shell prompt");
        Exact(scene, "top > top.txt", "");
        Contains(scene, "cat top.txt", "render_job");
        Check(scene.Mode == "", "redirected top stays at shell prompt");
        foreach (string option in new[] { "--unsupported", "-n", "-n0", "-n61", "-d0", "-d2147483.648", "-d999999999999999999999999999999" })
            Exact(scene, "top " + option, "top: unsupported option or argument", 2);
        Check(scene.Mode == "", "invalid top interval does not open a monitor");
        string firstTop = Run(scene, "top");
        Check(scene.Mode == "top" && firstTop.Contains("3.5 sy") && firstTop.Contains("wa"), "configured top live summary");
        Check(Programs.LiveIntervalMilliseconds(scene) == 1500, "top default live interval");
        scene = Json.Clone(scene);
        Check(Shell.View(scene).TrimEnd('\n') == firstTop, "top first live frame after persisted clone");
        Check(Shell.Refresh(scene).Contains("10:00:01"), "advanced top live frame");
        scene.Editor.Remove("liveCommand");
        Check(Programs.LiveIntervalMilliseconds(scene) == 1500, "top legacy progress uses the default interval");
        Shell.Keys(scene, "q");
        Check(scene.Mode == "", "top returned to prompt");
        var intervals = new Dictionary<string, int> {
            { "-d 0.25", 250 }, { "-d0.0001", 1 }, { "-d2147483.647", int.MaxValue }
        };
        foreach (var interval in intervals)
        {
            Contains(scene, "top " + interval.Key, "top - ");
            Check(scene.Mode == "top" && Programs.LiveIntervalMilliseconds(Json.Clone(scene)) == interval.Value,
                "top live interval after persisted clone: " + interval.Key);
            Shell.Keys(scene, "q");
        }
    }

    private static void TestDynamicDisks()
    {
        var initial = new Scene();
        initial.Machine.Disks = new List<DiskResource> {
            new DiskResource { Device = "/dev/root", Mount = "/", SizeMiB = 8, UsedMiB = 2 },
            new DiskResource { Device = "/dev/data", Mount = "/data", SizeMiB = 4, UsedMiB = 1 },
            new DiskResource { Device = "/dev/nested", Mount = "/data/deep", SizeMiB = 2, UsedMiB = 0, FsType = "xfs" }
        };
        foreach (string directory in new[] { "/data", "/data/deep", "/data-room" })
            initial.Files[directory] = new Node { Dir = true };
        initial.Files["/seed"] = new Node { Size = 262144 };
        initial.Files["/data/input"] = new Node { Size = 1048576 };
        initial.Files["/data/deep/seed"] = new Node { Size = 262144 };
        initial.Files["/data/deep/large"] = new Node { Size = long.MaxValue };
        initial.Files["/data/deep/large2"] = new Node { Size = long.MaxValue };
        string initialJson = Json.Dump(initial);

        var scene = Json.Clone(initial);
        Exact(scene, "cp /seed /data/copied; cp /seed /data-room/copied", "");
        Check(Row(Run(scene, "df /data-room/copied"), "/dev/root") == "/dev/root 8192 2304 5888 29% /",
            "matching mounts respect path component boundaries");
        Check(Row(Run(scene, "df /data/copied"), "/dev/data") == "/dev/data 4096 1280 2816 32% /data",
            "copy adds only the destination's virtual bytes to configured usage");
        Exact(scene, "mv /data/input /data/deep/input", "");
        Check(Row(Run(scene, "df /data /data/deep/input"), "/dev/data") == "/dev/data 4096 256 3840 7% /data",
            "cross-disk move releases the source's virtual bytes");
        Check(Row(Run(scene, "df /dev/nested"), "/dev/nested") == "/dev/nested 2048 1024 1024 50% /data/deep",
            "nested mount takes precedence and large original files cancel exactly");
        Check(Row(Run(scene, "lsblk --fs"), "nested") == "nested xfs 1M 50% /data/deep",
            "lsblk filesystem usage agrees with df after a move");

        var reopened = Json.Parse<Scene>(Json.Dump(scene));
        Programs.SetDiskBaseline(reopened, initial);
        Exact(reopened, "df", Run(scene, "df"));
        Exact(reopened, "lsblk -f", Run(scene, "lsblk -f"));
        Exact(reopened, "printf '\u4e2d' >> /data/deep/input", "");
        Check(reopened.Files["/data/deep/input"].Size == 1048579, "append adds UTF-8 bytes to a virtual file's declared size");
        Check(Row(Run(reopened, "df /data/deep"), "/dev/nested") == "/dev/nested 2048 1025 1023 51% /data/deep",
            "df rounds used up and available down to whole KiB");
        Exact(reopened, "rm /data/deep/input /data/deep/seed", "");
        Check(Row(Run(reopened, "df /data/deep"), "/dev/nested") == "/dev/nested 2048 0 2048 0% /data/deep",
            "negative usage is bounded at zero");
        Exact(reopened, "cp /data/deep/large /data/deep/copy", "");
        Check(Row(Run(reopened, "df /data/deep"), "/dev/nested") == "/dev/nested 2048 2048 0 100% /data/deep",
            "over-capacity usage is bounded at the mount's capacity");
        Exact(reopened, "rm /data/deep/copy; printf 'x' > /data/deep/large", "");
        Check(Row(Run(reopened, "lsblk -f"), "nested") == "nested xfs 2M 0% /data/deep",
            "overwriting a virtual file accounts for deletion of its original bytes");
        Check(Json.Dump(initial) == initialJson && reopened.Machine.Disks[1].UsedMiB == 1,
            "disk calculations leave initial files and configured usage intact");

        var templateScene = Json.Clone(initial);
        var template = new ProgramTemplate { Name = "generate-results" };
        var rule = new ProgramRule();
        rule.Effects.Add(new ProgramEffect { Kind = "mkdir", Path = "/data/results" });
        rule.Effects.Add(new ProgramEffect { Kind = "write-file", Path = "/data/results/report", Content = new string('x', 2048) });
        rule.Effects.Add(new ProgramEffect { Kind = "write-file", Path = "/missing/test" });
        template.Rules.Add(rule);
        templateScene.Templates.Add(template);
        Contains(templateScene, "generate-results", "output directory unavailable", 1);
        Check(!templateScene.Files.ContainsKey("/data/results") && !templateScene.Files["/data"].ModifiedOrder.HasValue,
            "failed template effects leave directory metadata and files intact");
        rule.Effects.RemoveAt(2);
        Exact(templateScene, "generate-results", "");
        Check(templateScene.Files["/data"].ModifiedOrder.HasValue && templateScene.Files["/data/results/report"].ModifiedOrder.HasValue &&
            Row(Run(templateScene, "df /data"), "/dev/data") == "/dev/data 4096 1026 3070 26% /data",
            "template writes update logical modification order and usage");
    }

    private static void TestNvidiaAndKill(Scene scene)
    {
        Contains(scene, "nvidia-smi", "Driver Version: 550.54.15    CUDA Version: 12.4");
        Contains(scene, "nvidia-smi", "render_job");
        string list = Run(scene, "nvidia-smi -L");
        Check(list.Split('\n').Length == 2 && list.Contains("GPU 0: NVIDIA RTX A4000 (UUID: GPU-00000000-0000-4000-8000-000000000001)") &&
            list.Contains("GPU 1: NVIDIA RTX A4000 (UUID: GPU-00000000-0000-4000-8000-000000000002)"), "physical GPU list and UUIDs");
        string gpuOne = list.Split('\n')[1];
        Exact(scene, "nvidia-smi -L -i=1", gpuOne);
        Exact(scene, "nvidia-smi -L --id 00000000:43:00.0", gpuOne);
        Exact(scene, "nvidia-smi -L --id=GPU-00000000-0000-4000-8000-000000000002", gpuOne);

        string fields = "index,name,uuid,pci.bus_id,driver_version,memory.total,memory.used,memory.free,utilization.gpu,temperature.gpu";
        Exact(scene, "nvidia-smi -i 0 --query-gpu=" + fields + " --format csv,noheader",
            "0, NVIDIA RTX A4000, GPU-00000000-0000-4000-8000-000000000001, 00000000:21:00.0, 550.54.15, 16384 MiB, 8256 MiB, 8128 MiB, 78 %, 64");
        Exact(scene, "nvidia-smi --id 1 --query-gpu 'index, memory.used,utilization.gpu,temperature.gpu' --format=csv",
            "index, memory.used [MiB], utilization.gpu [%], temperature.gpu\n1, 48 MiB, 0 %, 37");
        Exact(scene, "nvidia-smi -i=0 --query-compute-apps=gpu_uuid,pid,process_name,used_gpu_memory,used_memory --format=csv,noheader,nounits",
            "GPU-00000000-0000-4000-8000-000000000001, 4821, render_job, 8192, 8192");
        Exact(scene, "nvidia-smi -i 1 --query-compute-apps pid,process_name --format=csv,noheader", "");
        Scene csv = Json.Clone(scene);
        csv.Machine.Gpus[0].Name = "GPU, \"demo\"";
        Exact(csv, "nvidia-smi -i 0 --query-gpu=name --format=csv,noheader", "\"GPU, \"\"demo\"\"\"");

        foreach (string option in new[] {
            "--unsupported", "-i", "-i --format=csv", "--query-gpu=index", "--query-gpu=index --query-compute-apps=pid --format=csv",
            "--format=csv", "--format=noheader", "--query-gpu=index --format=yaml", "-L --loop 1", "-l 0", "--loop-ms=-1",
            "-l=2147484", "-lms 2147483648"
        })
            Exact(scene, "nvidia-smi " + option, "nvidia-smi: unsupported option or argument", 2);
        Check(scene.Mode == "", "invalid NVIDIA interval does not open a monitor");
        Exact(scene, "nvidia-smi --query-gpu=unknown --format=csv", "Invalid query field: unknown", 1);
        Exact(scene, "nvidia-smi --id=99", "No devices match the requested GPU identifier", 1);
        Exact(new Scene(), "nvidia-smi -L", "No devices were found", 1);

        string liveCommand = "nvidia-smi -i 0 --query-gpu=utilization.gpu --format=csv,noheader,nounits -l 1";
        Check(Run(scene, liveCommand) == "78" && scene.Mode == "nvidia-smi", "NVIDIA live CSV overlay");
        Check(Programs.LiveIntervalMilliseconds(Json.Clone(scene)) == 1000, "NVIDIA interval in seconds after persisted clone");
        Check(Shell.Refresh(scene).Trim() == "77", "GPU utilization refresh");
        Scene legacyLive = Json.Clone(scene);
        legacyLive.Editor.Remove("liveCommand");
        Check(Programs.LiveIntervalMilliseconds(legacyLive) == 1500, "NVIDIA legacy progress uses the default interval");
        Shell.Keys(scene, "<Ctrl+C>");
        Check(scene.Mode == "", "GPU overlay returned to prompt");
        var intervals = new Dictionary<string, int> {
            { "-l", 1500 }, { "--loop=1", 1000 }, { "-lms 50", 50 }, { "--loop-ms=50", 50 },
            { "--loop=2147483", 2147483000 }, { "--loop-ms=2147483647", int.MaxValue }
        };
        foreach (var interval in intervals)
        {
            Contains(scene, "nvidia-smi -i 0 " + interval.Key, "render_job");
            Check(scene.Mode == "nvidia-smi" && Programs.LiveIntervalMilliseconds(scene) == interval.Value,
                "NVIDIA live interval: " + interval.Key);
            Exact(scene, "q", "");
        }
        Contains(scene, "nvidia-smi --loop | head -n1", "NVIDIA-SMI");
        Check(scene.Mode == "", "piped NVIDIA query stays at shell prompt");

        string nvcc = Run(scene, "nvcc --version");
        Check(nvcc.Contains("release 12.3, V12.3.0"), "toolkit CUDA version");
        Exact(scene, "nvcc -V", nvcc);
        Exact(scene, "nvcc --unsupported", "nvcc: unsupported option or argument", 2);
        Scene noToolkit = Json.Clone(scene);
        noToolkit.Machine.ToolkitCudaVersion = "";
        Check(!Programs.CommandNames(noToolkit).Contains("nvcc"), "no nvcc completion when toolkit is missing");
        Exact(noToolkit, "nvcc --version", "nvcc: command not found", 127);
        Exact(noToolkit, "nvcc", "nvcc: command not found", 127);

        Exact(scene, "kill -l", "HUP INT KILL TERM");
        Exact(scene, "kill -0 4821", "");
        Exact(scene, "kill 1", "kill: (1) - Operation not permitted", 1);
        Exact(scene, "kill 9999", "kill: (9999) - No such process", 1);
        Exact(scene, "kill text", "kill: text: invalid PID", 1);
        Contains(scene, "kill -STOP 4821", "kill: usage:", 1);
        Contains(scene, "kill --signal", "requires a value", 1);
        Check(scene.Machine.Processes.Count == 4 && scene.Machine.MemoryUsedMiB == 9728, "probe and rejected kill requests preserve state");
        const string usedGpuMemory = "nvidia-smi -i 0 --query-gpu=memory.used --format=csv,noheader,nounits";
        Exact(scene, usedGpuMemory, "8256");
        Exact(scene, "kill -9 4821", "");
        Exact(scene, usedGpuMemory, "64");
        Exact(scene, "ps aux | grep render_job", "", 1);
        Check(scene.Machine.MemoryUsedMiB == 7936, "killed GPU process releases system memory");
        foreach (string signal in new[] { "", "-s SIGTERM ", "--signal INT ", "-HUP ", "-1 ", "-2 ", "-15 ", "-KILL " })
        {
            Scene victim = Json.Clone(scene);
            Exact(victim, "kill " + signal + "2713", "");
            Check(victim.Machine.Processes.Count == 2 && victim.Machine.MemoryUsedMiB == 6912, "kill signal " + signal + " removes CPU process");
        }
        Exact(scene, "kill 1 2713", "kill: (1) - Operation not permitted", 1);
        Check(scene.Machine.Processes.Count == 2 && scene.Machine.MemoryUsedMiB == 6912, "multi-PID kill processes remaining targets after one error");
    }

    private static void TestTileReport(Scene scene)
    {
        const string help = "Usage: tile-report INPUT [-o REPORT] [--style brief|full] [--check]";
        const string brief = "tile\tstatus\nA17\tready\nA18\tready\n";
        const string full = "tile\tstatus\tnode\nA17\tready\tlab-node\nA18\tready\tlab-node\n";
        int initialFiles = scene.Files.Count;
        Exact(scene, "tile-report --help", help);
        Exact(scene, "tilereport -h", help);
        Exact(scene, "tile-report --version", "tile-report practice 1.0");
        Exact(scene, "tilereport --version", "tile-report practice 1.0");
        Check(scene.Files.Count == initialFiles, "help and version have no effects");
        Exact(scene, "tile-report input.list --check", "Input available: input.list");
        Check(!scene.Files.ContainsKey(Shell.Path(scene, "tiles.tsv")), "check branch has no result file");
        Exact(scene, "tilereport input.list", "Wrote brief report to tiles.tsv");
        FileContent(scene, "tiles.tsv", brief);
        Exact(scene, "tile-report input.list --style=full --output='tile report.tsv' | head -n1", "Wrote full report to tile report.tsv");
        FileContent(scene, "tile report.tsv", full);
        Exact(scene, "cat 'tile report.tsv'", full.TrimEnd('\n'));
        Exact(scene, "tile-report -o ignored.tsv -o last.tsv --style brief -- input.list", "Wrote brief report to last.tsv");
        Check(!scene.Files.ContainsKey(Shell.Path(scene, "ignored.tsv")), "last occurrence wins when an option repeats");
        FileContent(scene, "last.tsv", brief);
        Exact(scene, "touch -- -tiles.list", "");
        Exact(scene, "tile-report --check -- -tiles.list", "Input available: -tiles.list");
        Exact(scene, "tile-report absent.list 2> err.txt", "", 1);
        FileContent(scene, "err.txt", "tile-report: could not read absent.list\n");
        Exact(scene, "echo $?; cat err.txt", "1\ntile-report: could not read absent.list");
        Exact(scene, "tilereport absent.list --check", "tile-report: could not read absent.list", 1);
        Exact(scene, "tile-report .", "tile-report: could not read .", 1);
        var invalid = new Dictionary<string, string> {
            { "tile-report", "missing argument 'input'" },
            { "tile-report input.list extra", "unexpected argument 'extra'" },
            { "tile-report input.list --style long", "invalid value for 'style' (choose from brief, full)" },
            { "tile-report input.list --style", "option '--style' requires a value" },
            { "tile-report input.list --style --check", "option '--style' requires a value" },
            { "tile-report input.list --check=true", "option '--check' takes no value" },
            { "tile-report input.list --unknown", "unrecognized option '--unknown'" },
            { "tile-report input.list --help", "unrecognized option '--help'" }
        };
        foreach (var example in invalid)
            Exact(scene, example.Key, "tile-report: " + example.Value + "\nTry tile-report --help.", 2);
        Contains(scene, "tile-report input.list -o missing/report.tsv", "output directory unavailable", 1);
        Contains(scene, "tile-report input.list -o .", "path is a directory", 1);
        Contains(scene, "tile-report input.list --output=", "empty output path", 1);
        Check(!scene.Files.ContainsKey(Shell.Path(scene, "missing/report.tsv")), "failed tile-report did not create a file");
        FileContent(scene, "tiles.tsv", brief);

        Exact(scene, "echo previous > permitted.tsv; chmod 0660 permitted.tsv", "");
        string permitted = Shell.Path(scene, "permitted.tsv");
        Check(scene.Files[permitted].Mode == "0660", "output fixture has explicit read/write permissions");
        Exact(scene, "tile-report input.list -o permitted.tsv", "Wrote brief report to permitted.tsv");
        FileContent(scene, "permitted.tsv", brief);
        Check(scene.Files[permitted].Mode == "0660", "template overwrite preserves the existing file permissions");

        Exact(scene, "chmod 0440 permitted.tsv", "");
        Exact(scene, "tile-report input.list --style=full -o permitted.tsv", "tile-report: permission denied: " + permitted, 1);
        FileContent(scene, "permitted.tsv", brief);
        Check(scene.Files[permitted].Mode == "0440", "rejected overwrite preserves the read-only mode");

        Exact(scene, "mkdir locked; cp input.list locked/input.list; chmod 0660 locked", "");
        Contains(scene, "tile-report locked/../input.list --check", "could not read", 1);
        Contains(scene, "tile-report input.list -o locked/../unexpected.tsv", "output path unavailable", 1);
        Check(!scene.Files.ContainsKey(Shell.Path(scene, "unexpected.tsv")), "blocked output leaves the staged files untouched");
        FileContent(scene, "locked/input.list", "A17\nA18\n");
        Check(scene.Files[Shell.Path(scene, "locked")].Mode == "0660", "input fixture has a non-searchable parent directory");
        Exact(scene, "tile-report locked/input.list --check", "tile-report: could not read locked/input.list", 1);
    }

    private static ProgramTemplate InstallTemplate(Scene scene, string examples, string name)
    {
        ProgramTemplate template = Json.Load<ProgramTemplate>(Path.Combine(examples, "templates", name + ".json"));
        scene.Templates.Add(template);
        return template;
    }

    private static void TestFastQc(Scene scene)
    {
        var template = scene.Templates.Single();
        Exact(scene, "fastqc -h", template.Help);
        Exact(scene, "fastqc --help", template.Help);
        Exact(scene, "fastqc --version", "FastQC training simulation 1.0");
        Exact(scene, "fastqc", "fastqc: missing argument 'input'", 2);
        Exact(scene, "fastqc S1.fastq.gz --threads=3", "fastqc: invalid value for 'threads' (choose from 1, 2, 4, 8)", 2);
        Exact(scene, "fastqc absent.fastq.gz", "fastqc: cannot open absent.fastq.gz", 1);
        Exact(scene, "fastqc -o qc S1.fastq.gz", "fastqc: output directory qc is unavailable", 1);
        Check(!scene.Files.Keys.Any(path => path.EndsWith("_fastqc.html", StringComparison.Ordinal)), "failed FastQC did not create a report");

        Exact(scene, "cat > batch_qc.sh <<'SCRIPT'\n#!/usr/bin/env bash\nmkdir -p qc\nfor sample in S1.fastq.gz S2.fastq.gz S3.fastq.gz; do\n  fastqc -o qc \"$sample\"\ndone\nSCRIPT\nbash batch_qc.sh",
            "Analysis complete for S1.fastq.gz\nReport: qc/S1_fastqc.html\nAnalysis complete for S2.fastq.gz\nReport: qc/S2_fastqc.html\nAnalysis complete for S3.fastq.gz\nReport: qc/S3_fastqc.html");
        Exact(scene, "ls qc", "S1_fastqc.html\nS2_fastqc.html\nS3_fastqc.html");
        foreach (string sample in new[] { "S1", "S2", "S3" })
        {
            string report = scene.Files[Shell.Path(scene, "qc/" + sample + "_fastqc.html")].Text;
            Check(report.StartsWith("<!doctype html>\n", StringComparison.Ordinal) &&
                report.Contains("<p>Input: " + sample + ".fastq.gz</p>") &&
                report.Contains("Simulated results") && report.Contains("Basic Statistics: PASS"),
                "valid simulated FastQC report identifies " + sample);
        }
        Exact(scene, "fastqc S1.fastq.gz", "Analysis complete for S1.fastq.gz\nReport: ./S1_fastqc.html");
        Exact(scene, "mkdir 'reads here' 'qc result'; cp S1.fastq.gz 'reads here/read & sample.fq.gz'", "");
        string absoluteInput = scene.Cwd + "/reads here/read & sample.fq.gz";
        string absoluteOut = scene.Cwd + "/qc result";
        Exact(scene, "fastqc --outdir='" + absoluteOut + "' -t 4 '" + absoluteInput + "'",
            "Analysis complete for " + absoluteInput + "\nReport: " + absoluteOut + "/read & sample_fastqc.html");
        string spacedReport = scene.Files[absoluteOut + "/read & sample_fastqc.html"].Text;
        Check(spacedReport.Contains("reads here/read &amp; sample.fq.gz") &&
            spacedReport.Contains("Workers requested: 4"), "FastQC report handles absolute paths with spaces and escapes HTML");

        Exact(scene, "chmod 000 S2.fastq.gz", "");
        Exact(scene, "fastqc -o qc S2.fastq.gz", "fastqc: cannot open S2.fastq.gz", 1);
        Exact(scene, "chmod 0555 qc; cp S1.fastq.gz S4.fastq.gz", "");
        Contains(scene, "fastqc -o qc S4.fastq.gz", "permission denied", 1);
        Check(!scene.Files.ContainsKey(Shell.Path(scene, "qc/S4_fastqc.html")), "FastQC cannot write to a read-only output directory");
    }

    private static void TestFastP(Scene scene, string examples)
    {
        var template = InstallTemplate(scene, examples, "fastp");
        Exact(scene, "fastp -h", template.Help);
        Exact(scene, "fastp --help", template.Help);
        Exact(scene, "fastp --version", "fastp training simulation 1.0");
        Exact(scene, "fastp -o cleaned.txt", "fastp: missing argument 'input'", 2);
        Exact(scene, "fastp -i input.list", "fastp: missing argument 'output'", 2);
        Exact(scene, "fastp -i absent.list -o cleaned.txt", "fastp: input absent.list is unavailable", 1);
        Contains(scene, "fastp -i input.list -o cleaned.txt --html missing/report.html", "output directory unavailable", 1);
        Check(!scene.Files.ContainsKey(Shell.Path(scene, "cleaned.txt")), "effects rolled back");
        Exact(scene, "echo previous > cleaned.txt", "");
        Contains(scene, "fastp -i input.list -o cleaned.txt --html missing/report.html", "output directory unavailable", 1);
        FileContent(scene, "cleaned.txt", "previous\n");
        const string read = "@training-read\nACGT\n+\nIIII\n";
        const string report = "<!doctype html><title>fastp training report</title><p>1 simulated read kept</p>\n";
        Exact(scene, "fastp -i input.list -o cleaned.txt --html report.html", "Virtual output: cleaned.txt\nVirtual report: report.html");
        FileContent(scene, "cleaned.txt", read);
        FileContent(scene, "report.html", report);
        Exact(scene, "fastp --in1=input.list --out1 'another read.fastq'", "Virtual output: another read.fastq\nVirtual report: fastp.html");
        FileContent(scene, "another read.fastq", read);
        FileContent(scene, "fastp.html", report);
    }

    private static void TestPredict(Scene scene, string fixtures, string examples)
    {
        var template = InstallTemplate(scene, fixtures, "predict");
        Exact(scene, "predict -h", template.Help);
        Exact(scene, "predict --help", template.Help);
        Exact(scene, "predict --version", "predict training simulation 1.0");
        Exact(scene, "predict", "predict: missing argument 'input'", 2);
        Exact(scene, "predict --input absent.list", "predict: input absent.list is unavailable", 1);
        Exact(scene, "predict --input input.list", "predict: GPU 0 is unavailable", 1);
        Check(!scene.Files.ContainsKey(Shell.Path(scene, "prediction.txt")), "GPU-less scene makes no prediction file");

        scene.Machine = Json.Load<Machine>(Path.Combine(examples, "machines", "lab-node.json"));
        Exact(scene, "CUDA_VISIBLE_DEVICES=1 predict -i input.list --gpu=0", "Queued virtual job on GPU 0. Wrote prediction.txt.");
        const string prediction = "training sample: input.list\nsynthetic score: 0.82\n";
        FileContent(scene, "prediction.txt", prediction);
        var process = scene.Machine.Processes.Single(candidate => candidate.Command == "predict");
        Check(process.Pid == 4822 && process.GpuIndex == 1 && process.GpuMemoryMiB == 768 &&
            process.Arguments == "--input input.list --gpu 0" && scene.Machine.MemoryUsedMiB == 10240,
            "new PID maps logical 0 to physical 1 and accounts for system memory");
        Exact(scene, "nvidia-smi -i 1 --query-compute-apps=pid,used_memory --format=csv,noheader,nounits", "4822, 768");
        Check(!scene.Env.ContainsKey("CUDA_VISIBLE_DEVICES"), "prefix assignment is local to process");
        Contains(scene, "CUDA_VISIBLE_DEVICES=1 nvidia-smi -L", "GPU 0:");
        Exact(scene, "export CUDA_VISIBLE_DEVICES=-1; predict -i input.list -o blocked.txt", "predict: GPU 0 is unavailable", 1);
        Check(scene.Env["CUDA_VISIBLE_DEVICES"] == "-1", "exported mask is persistent");
        Exact(scene, "CUDA_VISIBLE_DEVICES='' predict -i input.list -o blocked.txt", "predict: GPU 0 is unavailable", 1);
        Check(!scene.Files.ContainsKey(Shell.Path(scene, "blocked.txt")), "no output file after failure");
        Exact(scene, "CUDA_VISIBLE_DEVICES=1,0 predict --input input.list --gpu 1 --output='pred 2.txt'", "Queued virtual job on GPU 1. Wrote pred 2.txt.");
        FileContent(scene, "pred 2.txt", prediction);
        Check(scene.Machine.Processes.Last().GpuIndex == 0, "logical 1 mapped to physical 0");
        Exact(scene, "CUDA_VISIBLE_DEVICES=GPU-00000000-0000-4000-8000-000000000002 predict -i input.list -o uuid.txt",
            "Queued virtual job on GPU 0. Wrote uuid.txt.");
        Check(scene.Machine.Processes.Last().GpuIndex == 1, "UUID mask selects physical GPU 1");
        FileContent(scene, "uuid.txt", prediction);
        Check(scene.Env["CUDA_VISIBLE_DEVICES"] == "-1", "temporary masks restore existing exported value");
        Exact(scene, "unset CUDA_VISIBLE_DEVICES", "");
        Exact(scene, "predict -i input.list --gpu=bad", "predict: GPU bad is unavailable", 1);

        Scene noMemory = Json.Clone(scene);
        noMemory.Machine.MemoryMiB = noMemory.Machine.MemoryUsedMiB;
        Exact(noMemory, "predict -i input.list -o no-memory.txt", "predict: insufficient simulated memory", 1);
        Check(noMemory.Machine.Processes.Count == scene.Machine.Processes.Count &&
            !noMemory.Files.ContainsKey(Shell.Path(noMemory, "no-memory.txt")), "memory error rolls back all effects");
        Scene noVram = Json.Clone(scene);
        noVram.Machine.Gpus[0].MemoryMiB = 64 + 8192 + 768;
        Exact(noVram, "predict -i input.list -o prediction.txt", "predict: insufficient simulated GPU memory", 1);
        Check(noVram.Machine.Processes.Count == scene.Machine.Processes.Count &&
            noVram.Machine.MemoryUsedMiB == scene.Machine.MemoryUsedMiB, "GPU error rolls back memory and process effects");
        FileContent(noVram, "prediction.txt", prediction);
    }

    private static void Invalid(Exam exam, string expected)
    {
        try { Programs.Validate(exam); }
        catch (InvalidDataException ex) { Check(ex.Message.Contains(expected), ex.Message); return; }
        throw new InvalidOperationException("accepted invalid exam: " + expected);
    }

    private static void TestGlobalScene(Exam baseline, string examples)
    {
        var draft = Json.Clone(baseline);
        draft.GlobalMachine = Json.Load<Machine>(Path.Combine(examples, "machines", "lab-node.json"));
        draft.GlobalMachine.Hostname = "common-node";
        draft.MachineOverrides.Clear();
        draft.MachineOverrides.Add("Q2");
        draft.GlobalFiles["/shared"] = new Node { Dir = true };
        draft.GlobalFiles["/shared/localized"] = new Node { Text = "common file" };
        draft.GlobalFiles["/tree"] = new Node { Dir = true };
        draft.GlobalFiles["/tree/branch"] = new Node { Dir = true };
        draft.GlobalFiles["/tree/branch/leaf"] = new Node { Text = "shared leaf", Mode = "0640" };
        draft.GlobalEnv["COURSE"] = "common";
        draft.GlobalEnv["Course"] = "case-sensitive";

        var q1 = draft.Questions.Single(q => q.Id == "q1");
        q1.Initial.Files["/shared/localized"] = new Node { Text = "local file" };
        q1.Initial.Files["/tree"] = new Node { Text = "local tree name" };
        q1.Initial.Env["COURSE"] = "local";
        q1.Initial.Machine = null;
        draft.Questions.Add(new Question { Id = "new" });
        Programs.Validate(draft);

        var restored = Json.Clone(draft);
        var published = restored.MaterializeScenes();
        Check(!published.HasGlobalSettings && !Json.Dump(published).Contains("GlobalMachine") &&
            published.Questions.Single(q => q.Id == "q2").Initial.Machine.Hostname == "training-node" &&
            published.Questions.Single(q => q.Id == "new").Initial.Machine.Hostname == "common-node",
            "the published scene keeps overrides and new questions inherit by default");
        Scene first = published.Questions.Single(q => q.Id == "q1").Initial;
        Scene later = published.Questions.Single(q => q.Id == "new").Initial;
        Exact(first, "hostname", "common-node");
        Exact(first, "nproc", "32");
        Exact(first, "echo \"$COURSE/$Course\"", "local/case-sensitive");
        Exact(later, "echo \"$COURSE/$Course\"", "common/case-sensitive");
        FileContent(first, "/shared/localized", "local file");
        FileContent(first, "/tree", "local tree name");
        Check(!first.Files.Keys.Any(path => path.StartsWith("/tree/", StringComparison.Ordinal)), "file override shadows all common directory descendants");
        FileContent(later, "/tree/branch/leaf", "shared leaf");
        Check(later.Files["/tree/branch/leaf"].Mode == "0640", "common file mode carried into the released scene");

        Exact(first, "kill 4821", "");
        Exact(first, "export COURSE=changed; rm /shared/localized", "");
        Check(later.Machine.Processes.Any(p => p.Pid == 4821) && later.Env["COURSE"] == "common" &&
            restored.GlobalMachine.Processes.Any(p => p.Pid == 4821) && restored.GlobalEnv["COURSE"] == "common",
            "changes to one question leave other questions and the shared source alone");
        FileContent(later, "/shared/localized", "common file");
        Check(restored.GlobalFiles["/shared/localized"].Text == "common file" && restored.Questions[0].Initial.Machine == null,
            "roundtripped source still contains its original local inputs and shared defaults");

        var trial = draft.CreateEffectiveScene(q1);
        Exact(trial, "hostname", "common-node");
        FileContent(trial, "/shared/localized", "local file");
        draft.GlobalMachine.MemoryMiB = 1;
        Invalid(draft, "Exam.GlobalMachine");
    }

    public static int Main(string[] args)
    {
        string examples = args[0];
        string fixtures = args[1];
        Exam exam = Json.Load<Exam>(Path.Combine(examples, "demo.json"));
        Programs.Validate(exam);
        TestGlobalScene(exam, examples);
        TestCpuMemoryAndDisks(OpenQuestion(exam, "q2"));
        TestDynamicDisks();
        TestProcessMonitor(OpenQuestion(exam, "q2"));
        TestNvidiaAndKill(OpenQuestion(exam, "q2"));
        TestFastQc(OpenQuestion(exam, "q3"));
        var legacyScene = OpenQuestion(exam, "q3");
        legacyScene.Templates.Clear();
        legacyScene.Files[Shell.Path(legacyScene, "input.list")] = new Node { Text = "A17\nA18\n" };
        Scene legacyTile = Json.Clone(legacyScene);
        ProgramTemplate legacyTemplate = InstallTemplate(legacyTile, fixtures, "tile-report");
        var legacySerializer = new System.Web.Script.Serialization.JavaScriptSerializer();
        string legacyTemplateJson = legacySerializer.Serialize(new
        {
            legacyTemplate.SchemaVersion, legacyTemplate.Name, legacyTemplate.Aliases, legacyTemplate.Arguments,
            legacyTemplate.Rules, legacyTemplate.Help, legacyTemplate.Version, legacyTemplate.UsageError,
            legacyTemplate.NoMatchError, legacyTemplate.NoMatchExitCode
        });
        Check(Json.Dump(legacyTemplate) == legacyTemplateJson, "legacy template serialization preserves the paper digest");
        TestTileReport(legacyTile);
        legacyTile.Templates[0].Rules[0].Error += "{{input|html}}\n";
        Programs.Validate(new Exam { Templates = legacyTile.Templates });
        Exact(legacyTile, "tile-report absent.list", "tile-report: could not read absent.list\n{{input|html}}", 1);
        TestFastP(Json.Clone(legacyScene), fixtures);
        TestPredict(Json.Clone(legacyScene), fixtures, examples);

        var templates = new List<ProgramTemplate>();
        foreach (var path in Directory.GetFiles(Path.Combine(examples, "templates"), "*.json"))
        {
            var standalone = new Exam();
            standalone.Templates.Add(Json.Load<ProgramTemplate>(path));
            Programs.Validate(standalone);
            templates.Add(standalone.Templates[0]);
        }
        Check(templates.Count == 1 && templates[0].Name == "fastqc" && templates[0].Aliases.Count == 0,
            "FastQC is the only distributed software template");
        // Reflection may enumerate nested properties in a different order as member access gets cached.
        Check(Json.Dump(SortJsonProperties(legacySerializer.DeserializeObject(Json.Dump(exam.Templates.Single())))) ==
            Json.Dump(SortJsonProperties(legacySerializer.DeserializeObject(Json.Dump(templates[0])))),
            "the demo embeds the distributed FastQC template");
        Scene standaloneScene = OpenQuestion(exam, "q3");
        standaloneScene.Templates.Clear();
        InstallTemplate(standaloneScene, examples, "fastqc");
        TestFastQc(standaloneScene);
        var duplicate = Json.Clone(exam);
        duplicate.Templates[0].Aliases.Add("ls");
        Invalid(duplicate, "reserved or duplicate");
        var badPlaceholder = Json.Clone(exam);
        badPlaceholder.Templates[0].Rules[0].Error = "{{undefined|basename:.fastq.gz}}";
        Invalid(badPlaceholder, "unknown placeholder");
        var overbooked = Json.Clone(exam);
        overbooked.Questions[1].Initial.Machine.Gpus[0].MemoryMiB = 512;
        Invalid(overbooked, "exceed GPU memory");
        Console.WriteLine("Programs acceptance passed. Shell.Run invocations: " + commands);
        return 0;
    }
}
