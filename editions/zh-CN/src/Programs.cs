using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace LinuxExam
{
    public sealed class Machine
    {
        public string Hostname { get; set; }
        public string CpuModel { get; set; }
        public int Sockets { get; set; }
        public int CoresPerSocket { get; set; }
        public int ThreadsPerCore { get; set; }
        public double? CpuUserPercent { get; set; }
        public double CpuSystemPercent { get; set; }
        public double CpuWaitPercent { get; set; }
        public int MemoryMiB { get; set; }
        public int MemoryUsedMiB { get; set; }
        public int SwapMiB { get; set; }
        public int SwapUsedMiB { get; set; }
        public int UptimeMinutes { get; set; }
        public string DriverVersion { get; set; }
        public string DriverCudaVersion { get; set; }
        public string ToolkitCudaVersion { get; set; }
        public List<double> LoadAverage { get; set; }
        public List<DiskResource> Disks { get; set; }
        public List<GpuResource> Gpus { get; set; }
        public List<ProcessResource> Processes { get; set; }

        public Machine()
        {
            Hostname = "lab-node";
            CpuModel = "Simulated x86_64 CPU";
            Sockets = 1;
            CoresPerSocket = 8;
            ThreadsPerCore = 2;
            MemoryMiB = 32768;
            MemoryUsedMiB = 6144;
            SwapMiB = 4096;
            UptimeMinutes = 135;
            DriverVersion = "550.54.15";
            DriverCudaVersion = "12.4";
            ToolkitCudaVersion = "12.3";
            LoadAverage = new List<double> { 1.18, 0.93, 0.72 };
            Disks = new List<DiskResource> {
                new DiskResource { Device = "/dev/vda1", Mount = "/", SizeMiB = 102400, UsedMiB = 20480 }
            };
            Gpus = new List<GpuResource>();
            Processes = new List<ProcessResource>();
        }
    }

    public sealed class DiskResource
    {
        public string Device { get; set; }
        public string Mount { get; set; }
        public string FsType { get; set; }
        public int SizeMiB { get; set; }
        public int UsedMiB { get; set; }
        public DiskResource() { FsType = "ext4"; }
    }

    public sealed class GpuResource
    {
        public int Index { get; set; }
        public string Name { get; set; }
        public string BusId { get; set; }
        public int MemoryMiB { get; set; }
        public int ReservedMiB { get; set; }
        public int TemperatureC { get; set; }
        public int IdleUtilPercent { get; set; }
        public GpuResource() { BusId = "00000000:01:00.0"; TemperatureC = 39; }
    }

    public sealed class ProcessResource
    {
        public int Pid { get; set; }
        public string User { get; set; }
        public string Command { get; set; }
        public string Arguments { get; set; }
        public string State { get; set; }
        public int MemoryMiB { get; set; }
        public double CpuPercent { get; set; }
        public int? GpuIndex { get; set; }
        public int GpuMemoryMiB { get; set; }
        public int GpuUtilPercent { get; set; }
        public bool Killable { get; set; }
        public ProcessResource() { User = "student"; State = "S"; Killable = true; }
    }

    public sealed class ProgramTemplate
    {
        public int SchemaVersion { get; set; }
        public string Name { get; set; }
        public List<string> Aliases { get; set; }
        public List<ProgramArgument> Arguments { get; set; }
        public List<ProgramRule> Rules { get; set; }
        public string Help { get; set; }
        public string Version { get; set; }
        public string UsageError { get; set; }
        public string NoMatchError { get; set; }
        public int NoMatchExitCode { get; set; }
        public bool EnablePlaceholderFilters { get; set; }

        public ProgramTemplate()
        {
            SchemaVersion = 1;
            Aliases = new List<string>();
            Arguments = new List<ProgramArgument>();
            Rules = new List<ProgramRule>();
            NoMatchExitCode = 1;
        }
    }

    public sealed class ProgramArgument
    {
        public string Id { get; set; }
        public string Kind { get; set; }
        public List<string> Flags { get; set; }
        public string Default { get; set; }
        public bool Required { get; set; }
        public List<string> Choices { get; set; }
        public ProgramArgument() { Kind = "positional"; Flags = new List<string>(); Choices = new List<string>(); }
    }

    public sealed class ProgramRule
    {
        public List<ProgramCondition> When { get; set; }
        public string Output { get; set; }
        public string Error { get; set; }
        public int ExitCode { get; set; }
        public List<ProgramEffect> Effects { get; set; }
        public ProgramRule() { When = new List<ProgramCondition>(); Effects = new List<ProgramEffect>(); }
    }

    public sealed class ProgramCondition
    {
        public string Kind { get; set; }
        public string Value { get; set; }
        public string Expected { get; set; }
        public bool Negate { get; set; }
    }

    public sealed class ProgramEffect
    {
        public string Kind { get; set; }
        public string Path { get; set; }
        public string Content { get; set; }
        public ProcessResource Process { get; set; }
        public string VisibleGpuIndex { get; set; }
    }

    internal static class Programs
    {
        internal const int DefaultLiveIntervalMilliseconds = 1500;
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        private static readonly Regex NamePattern = new Regex(@"^[A-Za-z0-9][A-Za-z0-9_.+-]*$", RegexOptions.CultureInvariant);
        private static readonly Regex IdPattern = new Regex(@"^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.CultureInvariant);
        private static readonly Regex Placeholder = new Regex(@"\{\{([A-Za-z_][A-Za-z0-9_]*)\}\}", RegexOptions.CultureInvariant);
        private static readonly Regex FilteredPlaceholder = new Regex(@"\{\{([A-Za-z_][A-Za-z0-9_]*)(?:\|(basename|html)(?::([.A-Za-z0-9]+(?:,[.A-Za-z0-9]+)*))?)?\}\}", RegexOptions.CultureInvariant);
        private static readonly HashSet<string> Builtins = new HashSet<string>(StringComparer.Ordinal) {
            "top", "ps", "lscpu", "nproc", "free", "uptime", "df", "lsblk", "nvidia-smi", "nvcc", "kill", "hostname"
        };
        private static readonly HashSet<string> ShellBuiltins = new HashSet<string>(StringComparer.Ordinal) {
            "true", "false", "pwd", "cd", "ls", "mkdir", "rmdir", "touch", "chmod", "cp", "mv", "rm", "du", "tar", "echo", "printf",
            "cat", "head", "tail", "wc", "grep", "sort", "uniq", "test", "export", "env", "printenv", "unset", "clear", "vim", "vi", "bash", "sh", "source", "basename", "dirname"
        };

        internal static IEnumerable<string> CommandNames(Scene scene)
        {
            return ShellBuiltins.Concat(Builtins.Where(name => name != "nvcc" ||
                !String.IsNullOrEmpty(scene.Machine.ToolkitCudaVersion)))
                .Concat(scene.Templates.SelectMany(template => new[] { template.Name }.Concat(template.Aliases)));
        }

        private static string Format(string format, params object[] values)
        {
            return string.Format(Invariant, format, values);
        }

        private static string HumanMiB(double mib)
        {
            if (mib >= 1024.0 * 1024.0) return Format("{0:0.#}T", mib / (1024.0 * 1024.0));
            if (mib >= 1024.0) return Format("{0:0.#}G", mib / 1024.0);
            if (mib >= 1.0) return Format("{0:0.#}M", mib);
            if (mib >= 1.0 / 1024.0) return Format("{0:0.#}K", mib * 1024.0);
            if (mib > 0.0) return Format("{0:0}B", mib * 1048576.0);
            return "0B";
        }

        private static string Lines(IEnumerable<string> lines)
        {
            return string.Join("\n", lines) + "\n";
        }

        private static int CpuCount(Machine machine)
        {
            return machine.Sockets * machine.CoresPerSocket * machine.ThreadsPerCore;
        }

        private static string CpuInfo(Machine machine)
        {
            return Format("Architecture:          x86_64\nCPU(s):                {0}\nOn-line CPU(s) list:   0-{1}\nModel name:            {2}\nThread(s) per core:    {3}\nCore(s) per socket:    {4}\nSocket(s):             {5}\n",
                CpuCount(machine), CpuCount(machine) - 1, machine.CpuModel, machine.ThreadsPerCore, machine.CoresPerSocket, machine.Sockets);
        }

        private static string MemoryInfo(Machine machine, List<string> arguments)
        {
            bool human = arguments.Contains("-h") || arguments.Contains("--human");
            Func<int, long> convert = mib => mib * 1024L;
            if (arguments.Contains("-b")) convert = mib => mib * 1048576L;
            else if (arguments.Contains("-m")) convert = mib => mib;
            else if (arguments.Contains("-g")) convert = mib => mib / 1024L;
            Func<int, string> value = mib => human ? HumanMiB(mib) : convert(mib).ToString(Invariant);
            int free = machine.MemoryMiB - machine.MemoryUsedMiB;
            return Format("              total        used        free      shared  buff/cache   available\nMem:   {0,12} {1,11} {2,11} {3,11} {3,11} {2,11}\nSwap:  {4,12} {5,11} {6,11}\n",
                value(machine.MemoryMiB), value(machine.MemoryUsedMiB), value(free), value(0), value(machine.SwapMiB), value(machine.SwapUsedMiB), value(machine.SwapMiB - machine.SwapUsedMiB));
        }

        private static string Uptime(Machine machine, int refresh, bool pretty)
        {
            TimeSpan duration = TimeSpan.FromMinutes(machine.UptimeMinutes + refresh / 60);
            string load = string.Join(", ", machine.LoadAverage.Select(value => Format("{0:F2}", value)));
            if (pretty)
                return Format("up {0}{1} hour{2}, {3} minute{4}", duration.Days > 0 ? Format("{0} day{1}, ", duration.Days, duration.Days == 1 ? "" : "s") : "",
                    duration.Hours, duration.Hours == 1 ? "" : "s", duration.Minutes, duration.Minutes == 1 ? "" : "s");
            string days = duration.Days > 0 ? Format("{0} day{1}, ", duration.Days, duration.Days == 1 ? "" : "s") : "";
            return Format("{0:hh\\:mm\\:ss} up {1}{2}:{3:00},  1 user,  load average: {4}",
                TimeSpan.FromHours(10) + TimeSpan.FromSeconds(refresh), days, duration.Hours, duration.Minutes, load);
        }

        private static string ProcessList(Machine machine, List<string> arguments)
        {
            var processes = machine.Processes.OrderBy(process => process.Pid);
            if (arguments.Contains("aux"))
                return Lines(new[] { "USER         PID %CPU %MEM    VSZ   RSS TTY      STAT START   TIME COMMAND" }.Concat(
                    processes.Select(process => Format("{0,-12}{1,5} {2,4:F1} {3,4:F1} {4,6} {4,5} ?        {5,-4} 10:00   0:00 {6}",
                        process.User, process.Pid, process.CpuPercent, 100.0 * process.MemoryMiB / machine.MemoryMiB,
                        1024L * process.MemoryMiB, process.State, FullCommand(process)))));
            if (arguments.Contains("-ef") || arguments.Contains("-f"))
                return Lines(new[] { "UID          PID    PPID  C STIME TTY          TIME CMD" }.Concat(
                    processes.Select(process => Format("{0,-12}{1,5} {2,7} {3,2} 10:00 ?        00:00:00 {4}",
                        process.User, process.Pid, process.Pid == 1 ? 0 : 1, (int)process.CpuPercent, FullCommand(process)))));
            return Lines(new[] { "    PID TTY          TIME CMD" }.Concat(processes.Select(process => Format("{0,7} ?        00:00:00 {1}", process.Pid, process.Command))));
        }

        private static string FullCommand(ProcessResource process)
        {
            return string.IsNullOrEmpty(process.Arguments) ? process.Command : process.Command + " " + process.Arguments;
        }

        private static double CpuAt(ProcessResource process, int refresh)
        {
            if (process.CpuPercent == 0 || refresh == 0) return process.CpuPercent;
            return Math.Max(0, process.CpuPercent + (refresh % 5 - 2) * 0.7);
        }

        private static string Top(Machine machine, int refresh)
        {
            var processes = machine.Processes.OrderByDescending(process => CpuAt(process, refresh)).ThenBy(process => process.Pid).ToList();
            int running = processes.Count(process => process.State == "R");
            double system = machine.CpuSystemPercent;
            double wait = machine.CpuWaitPercent;
            double user = Math.Min(100 - system - wait, machine.CpuUserPercent ?? processes.Sum(process => CpuAt(process, refresh)) / CpuCount(machine));
            double idle = Math.Max(0, 100 - user - system - wait);
            var lines = new List<string> {
                "top - " + Uptime(machine, refresh, false),
                Format("Tasks: {0,3} total, {1,3} running, {2,3} sleeping", processes.Count, running, processes.Count - running),
                Format("%Cpu(s): {0,4:F1} us, {1,4:F1} sy,  0.0 ni, {2,4:F1} id, {3,4:F1} wa", user, system, idle, wait),
                Format("MiB Mem : {0,8:F1} total, {1,8:F1} free, {2,8:F1} used", (double)machine.MemoryMiB,
                    (double)(machine.MemoryMiB - machine.MemoryUsedMiB), (double)machine.MemoryUsedMiB),
                "",
                "    PID USER       PR  NI    RES S  %CPU  %MEM COMMAND"
            };
            lines.AddRange(processes.Select(process => Format("{0,7} {1,-10} 20   0 {2,5}m {3} {4,5:F1} {5,5:F1} {6}",
                process.Pid, process.User, process.MemoryMiB, process.State, CpuAt(process, refresh),
                100.0 * process.MemoryMiB / machine.MemoryMiB, process.Command)));
            return Lines(lines);
        }

        private static bool HasAny(List<string> arguments, params string[] choices)
        {
            return arguments.Any(choices.Contains);
        }

        private static bool AreAnyOther(List<string> arguments, params string[] choices)
        {
            return arguments.Any(argument => !choices.Contains(argument));
        }

        private sealed class TopOptions
        {
            public bool Batch;
            public int? Count;
            public int IntervalMilliseconds = DefaultLiveIntervalMilliseconds;
        }

        private static bool TopArgs(List<string> argv, TopOptions options)
        {
            for (int i = 1; i < argv.Count; i++)
            {
                string option = argv[i];
                if (option == "-b" || option.StartsWith("-bn", StringComparison.Ordinal)) options.Batch = true;
                if (option == "-b") continue;
                if (option.StartsWith("-bn", StringComparison.Ordinal)) option = "-" + option.Substring(2);
                if (option.StartsWith("-n", StringComparison.Ordinal))
                {
                    string value = option.Length > 2 ? option.Substring(2) : ++i < argv.Count ? argv[i] : "";
                    int count;
                    if (!int.TryParse(value, NumberStyles.None, Invariant, out count) || count < 1 || count > 60) return false;
                    options.Count = count;
                }
                else if (option.StartsWith("-d", StringComparison.Ordinal))
                {
                    string value = option.Length > 2 ? option.Substring(2) : ++i < argv.Count ? argv[i] : "";
                    decimal delay;
                    if (!decimal.TryParse(value, NumberStyles.AllowDecimalPoint, Invariant, out delay) ||
                        delay <= 0 || delay > int.MaxValue / 1000m) return false;
                    options.IntervalMilliseconds = (int)Math.Ceiling(delay * 1000m);
                }
                else return false;
            }
            return true;
        }

        private sealed class NvidiaOptions
        {
            public int? LoopIntervalMilliseconds;
            public bool List;
            public bool NoHeader;
            public bool NoUnits;
            public bool Csv;
            public string Selector;
            public string QueryMode;
            public string[] Fields;
        }

        private static bool NvidiaArgs(List<string> argv, NvidiaOptions options)
        {
            for (int i = 1; i < argv.Count; i++)
            {
                string argument = argv[i];
                if (argument == "-L") { options.List = true; continue; }
                int equal = argument.IndexOf('=');
                string flag = equal >= 0 ? argument.Substring(0, equal) : argument;
                string value = equal >= 0 ? argument.Substring(equal + 1) : null;
                if (flag == "-l" || flag == "--loop" || flag == "-lms" || flag == "--loop-ms")
                {
                    if (value == null && i + 1 < argv.Count && !argv[i + 1].StartsWith("-", StringComparison.Ordinal)) value = argv[++i];
                    int interval = DefaultLiveIntervalMilliseconds;
                    if (value != null)
                    {
                        int multiplier = flag == "-lms" || flag == "--loop-ms" ? 1 : 1000;
                        int frequency;
                        if (!int.TryParse(value, NumberStyles.None, Invariant, out frequency) ||
                            frequency < 1 || frequency > int.MaxValue / multiplier) return false;
                        interval = frequency * multiplier;
                    }
                    options.LoopIntervalMilliseconds = interval;
                    continue;
                }
                if (value == null && i + 1 < argv.Count && !argv[i + 1].StartsWith("-", StringComparison.Ordinal)) value = argv[++i];
                if (string.IsNullOrEmpty(value)) return false;
                switch (flag)
                {
                    case "-i": case "--id": options.Selector = value; break;
                    case "--query-gpu": case "--query-compute-apps":
                        if (options.QueryMode != null) return false;
                        options.QueryMode = flag;
                        options.Fields = value.Split(',').Select(field => field.Trim()).ToArray();
                        break;
                    case "--format":
                        var formats = value.Split(',');
                        if (!formats.Contains("csv") || formats.Any(format => format != "csv" && format != "noheader" && format != "nounits")) return false;
                        options.Csv = true;
                        options.NoHeader = formats.Contains("noheader");
                        options.NoUnits = formats.Contains("nounits");
                        break;
                    default: return false;
                }
            }
            return (options.Fields != null) == options.Csv && !(options.List && (options.Csv || options.LoopIntervalMilliseconds.HasValue));
        }

        private static string GpuUuid(GpuResource gpu)
        {
            return Format("GPU-00000000-0000-4000-8000-{0:000000000000}", gpu.Index + 1L);
        }

        private static GpuResource VisibleGpu(Scene scene, string logicalIndex)
        {
            int index;
            if (!int.TryParse(logicalIndex, NumberStyles.None, Invariant, out index)) return null;
            var physical = scene.Machine.Gpus.OrderBy(gpu => gpu.Index).ToList();
            string mask;
            if (!scene.Env.TryGetValue("CUDA_VISIBLE_DEVICES", out mask)) return physical.ElementAtOrDefault(index);
            var visible = new List<GpuResource>();
            foreach (string selector in (mask ?? "").Split(','))
            {
                GpuResource device;
                int deviceIndex;
                if (int.TryParse(selector, NumberStyles.None, Invariant, out deviceIndex))
                    device = physical.FirstOrDefault(gpu => gpu.Index == deviceIndex);
                else if (selector.StartsWith("GPU-", StringComparison.Ordinal) && selector.Length > 4)
                {
                    var matching = physical.Where(gpu => GpuUuid(gpu).StartsWith(selector, StringComparison.Ordinal)).ToList();
                    device = matching.Count == 1 ? matching[0] : null;
                }
                else device = null;
                if (device == null || visible.Contains(device)) break;
                visible.Add(device);
            }
            return visible.ElementAtOrDefault(index);
        }

        private static int GpuUsed(GpuResource gpu, IEnumerable<ProcessResource> processes)
        {
            return gpu.ReservedMiB + processes.Sum(process => process.GpuMemoryMiB);
        }

        private static int GpuUtil(GpuResource gpu, List<ProcessResource> processes, int refresh)
        {
            int util = gpu.IdleUtilPercent + processes.Sum(process => process.GpuUtilPercent);
            if (refresh != 0 && util > 0) util += refresh % 5 - 2;
            return Math.Max(0, Math.Min(100, util));
        }

        private static string Nvidia(Machine machine, NvidiaOptions options, int refresh, out string error)
        {
            error = "";
            if (machine.Gpus.Count == 0) { error = "No devices were found\n"; return ""; }
            var gpus = machine.Gpus.OrderBy(gpu => gpu.Index).Where(gpu => options.Selector == null || options.Selector == gpu.Index.ToString(Invariant) ||
                string.Equals(options.Selector, gpu.BusId, StringComparison.OrdinalIgnoreCase) || options.Selector == GpuUuid(gpu)).ToList();
            if (gpus.Count == 0) { error = "No devices match the requested GPU identifier\n"; return ""; }
            if (options.List) return Lines(gpus.Select(gpu => Format("GPU {0}: {1} (UUID: {2})", gpu.Index, gpu.Name, GpuUuid(gpu))));

            Func<int, string> memory = value => value.ToString(Invariant) + (options.NoUnits ? "" : " MiB");
            var lines = new List<string>();
            if (options.Csv)
            {
                bool queryGpu = options.QueryMode == "--query-gpu";
                string[] supported = queryGpu ? new[] { "index", "name", "uuid", "pci.bus_id", "driver_version", "memory.total", "memory.used", "memory.free", "utilization.gpu", "temperature.gpu" } :
                    new[] { "gpu_uuid", "pid", "process_name", "used_gpu_memory", "used_memory" };
                string unknown = options.Fields.FirstOrDefault(field => !supported.Contains(field));
                if (unknown != null) { error = "Invalid query field: " + unknown + "\n"; return ""; }
                if (!options.NoHeader)
                    lines.Add(string.Join(", ", options.Fields.Select(field => {
                        if (field.StartsWith("memory.", StringComparison.Ordinal) || field == "used_gpu_memory" || field == "used_memory") return field + " [MiB]";
                        if (field == "utilization.gpu") return field + " [%]";
                        return field;
                    })));
                foreach (GpuResource gpu in gpus)
                {
                    var processes = machine.Processes.Where(process => process.GpuIndex == gpu.Index).OrderBy(process => process.Pid).ToList();
                    if (!queryGpu)
                    {
                        foreach (ProcessResource process in processes)
                        {
                            var row = new Dictionary<string, string> {
                                { "gpu_uuid", GpuUuid(gpu) }, { "pid", process.Pid.ToString(Invariant) }, { "process_name", process.Command },
                                { "used_gpu_memory", memory(process.GpuMemoryMiB) }, { "used_memory", memory(process.GpuMemoryMiB) }
                            };
                            lines.Add(string.Join(", ", options.Fields.Select(field => CsvValue(row[field]))));
                        }
                        continue;
                    }
                    int used = GpuUsed(gpu, processes);
                    var gpuRow = new Dictionary<string, string> {
                        { "index", gpu.Index.ToString(Invariant) }, { "name", gpu.Name }, { "uuid", GpuUuid(gpu) }, { "pci.bus_id", gpu.BusId },
                        { "driver_version", machine.DriverVersion }, { "memory.total", memory(gpu.MemoryMiB) }, { "memory.used", memory(used) },
                        { "memory.free", memory(gpu.MemoryMiB - used) }, { "utilization.gpu", GpuUtil(gpu, processes, refresh).ToString(Invariant) + (options.NoUnits ? "" : " %") },
                        { "temperature.gpu", gpu.TemperatureC.ToString(Invariant) }
                    };
                    lines.Add(string.Join(", ", options.Fields.Select(field => CsvValue(gpuRow[field]))));
                }
                return lines.Count == 0 ? "" : Lines(lines);
            }

            lines.Add(Format("NVIDIA-SMI {0}    Driver Version: {0}    CUDA Version: {1}", machine.DriverVersion, machine.DriverCudaVersion));
            lines.Add("GPU  Name                         Bus-Id           Temp     Memory-Usage              GPU-Util");
            foreach (GpuResource gpu in gpus)
            {
                var processes = machine.Processes.Where(process => process.GpuIndex == gpu.Index).ToList();
                lines.Add(Format("{0,3}  {1,-28} {2,-16} {3,3}C     {4,6}MiB / {5,6}MiB     {6,3}%",
                    gpu.Index, gpu.Name, gpu.BusId, gpu.TemperatureC, GpuUsed(gpu, processes), gpu.MemoryMiB, GpuUtil(gpu, processes, refresh)));
            }
            lines.Add("");
            lines.Add("Processes:");
            lines.Add("GPU      PID   Type   Process name                    GPU Memory");
            var jobs = machine.Processes.Where(process => gpus.Any(gpu => gpu.Index == process.GpuIndex)).OrderBy(process => process.GpuIndex).ThenBy(process => process.Pid).ToList();
            lines.AddRange(jobs.Select(process => Format("{0,3} {1,8}   C      {2,-30} {3,5}MiB", process.GpuIndex, process.Pid, process.Command, process.GpuMemoryMiB)));
            if (jobs.Count == 0) lines.Add("No running processes found");
            return Lines(lines);
        }

        private static string CsvValue(string value)
        {
            return value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) < 0 ? value : "\"" + value.Replace("\"", "\"\"") + "\"";
        }

        public static bool IsLiveCommand(List<string> argv)
        {
            if (argv.Count == 0) return false;
            if (argv[0] == "top")
            {
                var top = new TopOptions();
                return TopArgs(argv, top) && !top.Batch && !top.Count.HasValue;
            }
            if (argv[0] != "nvidia-smi") return false;
            var options = new NvidiaOptions();
            return NvidiaArgs(argv, options) && options.LoopIntervalMilliseconds.HasValue;
        }

        public static string LiveFrame(Scene scene, List<string> argv, int refresh)
        {
            refresh = Math.Max(0, refresh);
            if (argv.Count > 0 && argv[0] == "nvidia-smi")
            {
                var options = new NvidiaOptions();
                if (!NvidiaArgs(argv, options)) return "nvidia-smi: unsupported option or value\n";
                string error;
                return Nvidia(scene.Machine, options, refresh, out error) + error;
            }
            return Top(scene.Machine, refresh);
        }

        private static bool IsInside(string path, string directory)
        {
            return path == directory || path.StartsWith(directory == "/" ? "/" : directory + "/", StringComparison.Ordinal);
        }

        private const long BytesPerKiB = 1024;
        internal const long BytesPerMiB = 1024 * BytesPerKiB;

        private static List<DiskResource> DisksByMount(Scene scene)
        {
            return scene.Machine.Disks.OrderByDescending(disk => disk.Mount.Length).ToList();
        }

        private static DiskResource FindMount(List<DiskResource> mounts, string path)
        {
            return mounts.FirstOrDefault(disk => IsInside(path, disk.Mount));
        }

        private static Dictionary<string, decimal> LogicalBytes(Dictionary<string, Node> files, List<DiskResource> mounts)
        {
            // Individual virtual files can be long.MaxValue bytes. Use decimal so their sum stays exact.
            var totals = mounts.ToDictionary(disk => disk.Device, disk => 0m, StringComparer.Ordinal);
            foreach (var entry in files)
            {
                if (entry.Value.Dir) continue;
                DiskResource mount = FindMount(mounts, entry.Key);
                if (mount != null) totals[mount.Device] += Shell.NodeSize(entry.Value);
            }
            return totals;
        }

        internal static void SetDiskBaseline(Scene scene, Scene initial)
        {
            scene.DiskBaseline = LogicalBytes(initial.Files, DisksByMount(scene));
        }

        internal static void EnsureDiskBaseline(Scene scene)
        {
            if (scene.DiskBaseline == null) SetDiskBaseline(scene, scene);
        }

        internal static Dictionary<string, long> MeasureDiskUsage(Scene initial, Scene final)
        {
            var mounts = DisksByMount(final);
            var baseline = LogicalBytes(initial.Files, mounts);
            var current = LogicalBytes(final.Files, mounts);
            return mounts.ToDictionary(disk => disk.Device, disk => DiskUsedBytes(disk, baseline, current), StringComparer.Ordinal);
        }

        private static long DiskUsedBytes(DiskResource disk, Dictionary<string, decimal> baseline, Dictionary<string, decimal> current)
        {
            decimal used = disk.UsedMiB * BytesPerMiB + current[disk.Device] - baseline[disk.Device];
            return (long)Math.Min(disk.SizeMiB * BytesPerMiB, Math.Max(0m, used));
        }

        private static string DiskUsePercent(long used, long capacity)
        {
            return Math.Ceiling(100m * used / capacity).ToString(Invariant) + "%";
        }

        private static string DiskInfo(Scene scene, List<string> args, out string error)
        {
            error = "";
            bool human = HasAny(args, "-h", "--human-readable", "-hT", "-Th");
            bool types = HasAny(args, "-T", "--print-type", "-hT", "-Th");
            var mounts = DisksByMount(scene);
            var requested = args.Where(arg => !arg.StartsWith("-", StringComparison.Ordinal)).ToList();
            var disks = new List<DiskResource>();
            foreach (string path in requested)
            {
                string absolute;
                DiskResource disk = null;
                string failure = "No such file or directory";
                if (Shell.TryResolvePath(scene, path, out absolute))
                {
                    disk = scene.Machine.Disks.FirstOrDefault(candidate => candidate.Device == absolute);
                    if (disk == null)
                    {
                        Node node;
                        if (Shell.TryLookup(scene, absolute, out node)) disk = FindMount(mounts, absolute);
                        else if (scene.Files.ContainsKey(absolute)) failure = "Permission denied";
                        else disk = mounts.FirstOrDefault(candidate => candidate.Mount == absolute);
                    }
                }
                if (disk == null) error += "df: " + path + ": " + failure + "\n";
                else if (!disks.Contains(disk)) disks.Add(disk);
            }
            if (requested.Count == 0) disks.AddRange(scene.Machine.Disks);
            if (disks.Count == 0 && error.Length > 0) return "";
            EnsureDiskBaseline(scene);
            var current = LogicalBytes(scene.Files, mounts);
            var lines = new List<string> {
                Format("{0,-16}{1}{2,10} {3,8} {4,9} {5,5} {6}", "Filesystem", types ? "Type     " : "", human ? "Size" : "1K-blocks", "Used", "Avail", "Use%", "Mounted on")
            };
            foreach (DiskResource disk in disks)
            {
                long capacity = disk.SizeMiB * BytesPerMiB;
                long used = DiskUsedBytes(disk, scene.DiskBaseline, current);
                long available = capacity - used;
                lines.Add(Format("{0,-16}{1}{2,10} {3,8} {4,9} {5,5} {6}", disk.Device,
                    types ? Format("{0,-9}", disk.FsType) : "",
                    human ? HumanMiB(disk.SizeMiB) : (capacity / BytesPerKiB).ToString(Invariant),
                    human ? HumanMiB((double)used / BytesPerMiB) : ((used + BytesPerKiB - 1) / BytesPerKiB).ToString(Invariant),
                    human ? HumanMiB((double)available / BytesPerMiB) : (available / BytesPerKiB).ToString(Invariant),
                    DiskUsePercent(used, capacity), disk.Mount));
            }
            return Lines(lines);
        }

        private static string BlockDevices(Scene scene, bool filesystems)
        {
            var lines = new List<string> {
                filesystems ? "NAME        FSTYPE     FSAVAIL FSUSE% MOUNTPOINTS" : "NAME          SIZE TYPE MOUNTPOINTS"
            };
            Dictionary<string, decimal> current = null;
            if (filesystems)
            {
                EnsureDiskBaseline(scene);
                current = LogicalBytes(scene.Files, DisksByMount(scene));
            }
            foreach (DiskResource disk in scene.Machine.Disks)
            {
                string device = disk.Device.Substring(disk.Device.LastIndexOf('/') + 1);
                if (filesystems)
                {
                    long capacity = disk.SizeMiB * BytesPerMiB;
                    long used = DiskUsedBytes(disk, scene.DiskBaseline, current);
                    lines.Add(Format("{0,-11} {1,-8} {2,9} {3,6} {4}", device, disk.FsType,
                        HumanMiB((double)(capacity - used) / BytesPerMiB), DiskUsePercent(used, capacity), disk.Mount));
                }
                else lines.Add(Format("{0,-11} {1,6} {2,-4} {3}", device, HumanMiB(disk.SizeMiB),
                    Regex.IsMatch(device, @"\d$") ? "part" : "disk", disk.Mount));
            }
            return Lines(lines);
        }

        private static string Kill(Machine machine, List<string> args)
        {
            if (args.Count == 1 && args[0] == "-l") return "";
            string signal = "TERM";
            int index = 0;
            if (args.Count > 0 && (args[0] == "-s" || args[0] == "--signal"))
            {
                if (args.Count < 2) return "kill: --signal requires a value\n";
                signal = args[1];
                index = 2;
            }
            else if (args.Count > 0 && args[0].StartsWith("-", StringComparison.Ordinal))
            {
                signal = args[0].Substring(1);
                index = 1;
            }
            signal = signal.ToUpperInvariant();
            if (signal.StartsWith("SIG", StringComparison.Ordinal)) signal = signal.Substring(3);
            if (!new[] { "0", "1", "2", "9", "15", "HUP", "INT", "KILL", "TERM" }.Contains(signal) || index >= args.Count)
                return "kill: usage: kill [-s SIGNAL | -SIGNAL] PID...\n";
            var errors = new StringBuilder();
            for (; index < args.Count; index++)
            {
                string value = args[index];
                int pid;
                if (!int.TryParse(value, NumberStyles.None, Invariant, out pid) || pid < 1) { errors.AppendFormat("kill: {0}: invalid PID\n", value); continue; }
                var process = machine.Processes.FirstOrDefault(candidate => candidate.Pid == pid);
                if (process == null) errors.AppendFormat("kill: ({0}) - No such process\n", pid);
                else if (!process.Killable) errors.AppendFormat("kill: ({0}) - Operation not permitted\n", pid);
                else if (signal != "0")
                {
                    machine.Processes.Remove(process);
                    machine.MemoryUsedMiB = Math.Max(0, machine.MemoryUsedMiB - process.MemoryMiB);
                }
            }
            return errors.ToString();
        }

        private static List<string> LiveArguments(Scene scene)
        {
            string command;
            return scene.Editor.TryGetValue("liveCommand", out command) ? Json.Parse<List<string>>(command) : new List<string> { scene.Mode };
        }

        internal static int LiveIntervalMilliseconds(Scene scene)
        {
            if (scene.Mode == "top")
            {
                var options = new TopOptions();
                if (TopArgs(LiveArguments(scene), options)) return options.IntervalMilliseconds;
            }
            else if (scene.Mode == "nvidia-smi")
            {
                var options = new NvidiaOptions();
                if (NvidiaArgs(LiveArguments(scene), options) && options.LoopIntervalMilliseconds.HasValue)
                    return options.LoopIntervalMilliseconds.Value;
            }
            return DefaultLiveIntervalMilliseconds;
        }

        public static string Frame(Scene scene)
        {
            string refresh;
            int tick = 0;
            if (scene.Editor.TryGetValue("liveRefresh", out refresh)) int.TryParse(refresh, out tick);
            return LiveFrame(scene, LiveArguments(scene), tick);
        }

        public static bool TryRun(Scene scene, List<string> argv, out string output)
        {
            string error;
            int exitCode;
            if (!TryRun(scene, argv, out output, out error, out exitCode)) return false;
            output += error;
            scene.ExitCode = exitCode;
            if (exitCode == 0 && IsLiveCommand(argv))
            {
                scene.Mode = argv[0];
                scene.Editor["liveCommand"] = Json.Dump(argv);
                scene.Editor["liveRefresh"] = "0";
            }
            return true;
        }

        public static bool TryRun(Scene scene, List<string> argv, out string output, out string error, out int exitCode)
        {
            output = "";
            error = "";
            exitCode = 0;
            if (argv.Count == 0) return false;
            string command = argv[0];
            var args = argv.Skip(1).ToList();
            if (!Builtins.Contains(command))
            {
                ProgramTemplate template = scene.Templates.FirstOrDefault(program => program.Name == command || program.Aliases.Contains(command));
                if (template == null) return false;
                ExecuteTemplate(scene, template, args, out output, out error, out exitCode);
                return true;
            }

            var machine = scene.Machine;
            bool badOptions = false;
            switch (command)
            {
                case "hostname":
                    badOptions = args.Count > 0;
                    output = machine.Hostname + "\n";
                    break;
                case "lscpu":
                    badOptions = args.Count > 0;
                    output = CpuInfo(machine);
                    break;
                case "nproc":
                    badOptions = AreAnyOther(args, "--all");
                    output = Format("{0}\n", CpuCount(machine));
                    break;
                case "free":
                    badOptions = AreAnyOther(args, "-h", "--human", "-b", "-k", "-m", "-g");
                    output = MemoryInfo(machine, args);
                    break;
                case "uptime":
                    badOptions = AreAnyOther(args, "-p", "--pretty");
                    output = Uptime(machine, 0, args.Count > 0) + "\n";
                    break;
                case "ps":
                    badOptions = AreAnyOther(args, "aux", "-ef", "-e", "-f");
                    output = ProcessList(machine, args);
                    break;
                case "top":
                    var top = new TopOptions();
                    badOptions = !TopArgs(argv, top);
                    if (!badOptions) output = string.Join("\n", Enumerable.Range(0, top.Count ?? 1).Select(tick => Top(machine, tick)));
                    break;
                case "df":
                    badOptions = AreAnyOther(args.Where(IsOption).ToList(), "-h", "-T", "-hT", "-Th", "--human-readable", "--print-type");
                    if (!badOptions) output = DiskInfo(scene, args, out error);
                    break;
                case "lsblk":
                    badOptions = AreAnyOther(args, "-f", "--fs");
                    output = BlockDevices(scene, args.Count > 0);
                    break;
                case "nvidia-smi":
                    var options = new NvidiaOptions();
                    badOptions = !NvidiaArgs(argv, options);
                    if (!badOptions) output = Nvidia(machine, options, 0, out error);
                    break;
                case "nvcc":
                    if (string.IsNullOrEmpty(machine.ToolkitCudaVersion))
                    {
                        error = "nvcc: command not found\n";
                        exitCode = 127;
                    }
                    else if (args.Count != 1 || AreAnyOther(args, "--version", "-V")) badOptions = true;
                    else output = Format("nvcc: NVIDIA (R) Cuda compiler driver\nCuda compilation tools, release {0}, V{0}.0\n", machine.ToolkitCudaVersion);
                    break;
                case "kill":
                    if (args.Count == 1 && args[0] == "-l") output = "HUP INT KILL TERM\n";
                    else error = Kill(machine, args);
                    break;
            }
            if (badOptions)
            {
                output = "";
                error = command + ": unsupported option or argument\n";
                exitCode = 2;
            }
            else if (error.Length > 0 && exitCode == 0) exitCode = 1;
            return true;
        }

        private static bool IsOption(string argument) { return argument.Length > 1 && argument[0] == '-'; }

        private sealed class BoundArguments
        {
            public Dictionary<string, string> Values = new Dictionary<string, string>(StringComparer.Ordinal);
            public HashSet<string> Present = new HashSet<string>(StringComparer.Ordinal);
            public Regex PlaceholderPattern;
        }

        private static Regex GetPlaceholderPattern(ProgramTemplate template)
        {
            return template.EnablePlaceholderFilters ? FilteredPlaceholder : Placeholder;
        }

        private static string Bind(Scene scene, ProgramTemplate template, List<string> args, BoundArguments bound)
        {
            bound.Values.Add("cwd", scene.Cwd);
            bound.Values.Add("host", scene.Machine.Hostname);
            var flags = new Dictionary<string, ProgramArgument>(StringComparer.Ordinal);
            var positional = new List<ProgramArgument>();
            foreach (ProgramArgument argument in template.Arguments)
            {
                bound.Values.Add(argument.Id, argument.Default ?? (argument.Kind == "switch" ? "false" : ""));
                if (argument.Kind == "positional") positional.Add(argument);
                else foreach (string flag in argument.Flags) flags.Add(flag, argument);
            }
            bool literal = false;
            int position = 0;
            for (int index = 0; index < args.Count; index++)
            {
                string token = args[index];
                if (!literal && token == "--") { literal = true; continue; }
                ProgramArgument argument;
                string value = token;
                if (!literal && IsOption(token))
                {
                    int split = token.IndexOf('=');
                    string flag = split < 0 ? token : token.Substring(0, split);
                    if (!flags.TryGetValue(flag, out argument)) return "unrecognized option '" + flag + "'";
                    if (argument.Kind == "switch")
                    {
                        if (split >= 0) return "option '" + flag + "' takes no value";
                        value = "true";
                    }
                    else if (split >= 0) value = token.Substring(split + 1);
                    else if (index + 1 == args.Count || args[index + 1] == "--" || flags.ContainsKey(args[index + 1].Split('=')[0]))
                        return "option '" + flag + "' requires a value";
                    else value = args[++index];
                }
                else
                {
                    if (position == positional.Count) return "unexpected argument '" + token + "'";
                    argument = positional[position++];
                }
                bound.Present.Add(argument.Id);
                bound.Values[argument.Id] = value;
            }
            foreach (ProgramArgument argument in template.Arguments)
            {
                if (argument.Required && !bound.Present.Contains(argument.Id)) return "missing argument '" + argument.Id + "'";
                if (argument.Choices.Count > 0 && (bound.Present.Contains(argument.Id) || argument.Default != null) && !argument.Choices.Contains(bound.Values[argument.Id]))
                    return "invalid value for '" + argument.Id + "' (choose from " + string.Join(", ", argument.Choices) + ")";
            }
            return "";
        }

        private static string Expand(string text, BoundArguments bound)
        {
            return text == null ? "" : bound.PlaceholderPattern.Replace(text, match =>
            {
                string value = bound.Values[match.Groups[1].Value];
                if (match.Groups[2].Value == "html") return System.Net.WebUtility.HtmlEncode(value);
                if (match.Groups[2].Value != "basename") return value;

                string name = value.Substring(value.LastIndexOf('/') + 1);
                if (!match.Groups[3].Success) return name;
                string suffix = match.Groups[3].Value.Split(',').FirstOrDefault(candidate =>
                    name.Length > candidate.Length && name.EndsWith(candidate, StringComparison.Ordinal));
                return suffix == null ? name : name.Substring(0, name.Length - suffix.Length);
            });
        }

        private static bool Matches(Scene scene, ProgramCondition condition, BoundArguments bound)
        {
            string value = Expand(condition.Value, bound);
            bool match;
            switch (condition.Kind)
            {
                case "equals": match = value == Expand(condition.Expected, bound); break;
                case "present": match = bound.Present.Contains(value); break;
                case "path-exists": case "file-exists": case "file-readable": case "directory-exists":
                    Node node;
                    string absolute;
                    match = Shell.TryResolvePath(scene, value, out absolute) && Shell.TryLookup(scene, absolute, out node) &&
                        (condition.Kind == "path-exists" || node.Dir == (condition.Kind == "directory-exists")) &&
                        (condition.Kind != "file-readable" || node.AllowsOwner(4));
                    break;
                case "gpu-exists":
                    int gpu;
                    match = int.TryParse(value, NumberStyles.None, Invariant, out gpu) && scene.Machine.Gpus.Any(resource => resource.Index == gpu);
                    break;
                case "gpu-visible": match = VisibleGpu(scene, value) != null; break;
                default: throw new InvalidDataException("Invalid template condition: " + condition.Kind);
            }
            return condition.Negate ? !match : match;
        }

        private static string RunEffects(Scene scene, List<ProgramEffect> effects, BoundArguments bound)
        {
            if (effects.Count == 0) return "";
            var staged = scene.StageFiles();
            var files = staged.Files;
            var processes = new List<ProcessResource>(scene.Machine.Processes);
            int memoryUsed = scene.Machine.MemoryUsedMiB;
            foreach (ProgramEffect effect in effects)
            {
                if (effect.Kind == "start-process")
                {
                    var process = Json.Clone(effect.Process);
                    process.Command = Expand(process.Command, bound);
                    process.Arguments = Expand(process.Arguments, bound);
                    process.User = Expand(process.User, bound);
                    if (!IsLine(process.Command) || !IsLine(process.User)) return "invalid process command or user";
                    if (effect.VisibleGpuIndex != null)
                    {
                        string index = Expand(effect.VisibleGpuIndex, bound);
                        GpuResource visible = VisibleGpu(scene, index);
                        if (visible == null) return "CUDA GPU unavailable: " + index;
                        process.GpuIndex = visible.Index;
                    }
                    if (process.Pid == 0)
                    {
                        int highest = processes.Count == 0 ? 0 : processes.Max(candidate => candidate.Pid);
                        if (highest == int.MaxValue) return "no simulated PID available";
                        process.Pid = highest + 1;
                    }
                    if (processes.Any(candidate => candidate.Pid == process.Pid)) return "PID already exists: " + process.Pid.ToString(Invariant);
                    if (process.MemoryMiB > scene.Machine.MemoryMiB - memoryUsed) return "insufficient simulated memory";
                    if (process.GpuIndex.HasValue)
                    {
                        var gpu = scene.Machine.Gpus.FirstOrDefault(candidate => candidate.Index == process.GpuIndex);
                        if (gpu == null) return "GPU unavailable: " + process.GpuIndex.Value.ToString(Invariant);
                        if (process.GpuMemoryMiB > gpu.MemoryMiB - GpuUsed(gpu, processes.Where(candidate => candidate.GpuIndex == gpu.Index)))
                            return "insufficient simulated GPU memory";
                    }
                    memoryUsed += process.MemoryMiB;
                    processes.Add(process);
                    continue;
                }

                string relative = Expand(effect.Path, bound);
                if (relative.Length == 0) return "empty output path";
                string absolute;
                if (!Shell.TryResolvePath(staged, relative, out absolute)) return "output path unavailable: " + relative;
                if (absolute == "/") return "cannot modify the root directory";
                int separator = absolute.LastIndexOf('/');
                string parent = separator == 0 ? "/" : absolute.Substring(0, separator);
                Node parentNode;
                Node existing;
                if (!files.TryGetValue(parent, out parentNode) || !parentNode.Dir) return "output directory unavailable: " + parent;
                files.TryGetValue(absolute, out existing);
                if (!Shell.HasAccess(files, parent, existing == null ? 3 : 1))
                    return "permission denied: " + parent;
                if (effect.Kind == "mkdir")
                {
                    if (existing != null && !existing.Dir) return "path is a file: " + absolute;
                    if (existing == null) Shell.StoreNode(staged, absolute, new Node { Dir = true });
                }
                else
                {
                    if (relative.EndsWith("/", StringComparison.Ordinal) || (existing != null && existing.Dir)) return "path is a directory: " + absolute;
                    if (existing != null && !existing.AllowsOwner(2)) return "permission denied: " + absolute;
                    string content = Expand(effect.Content, bound);
                    Shell.StoreNode(staged, absolute, new Node { Text = content, Size = Encoding.UTF8.GetByteCount(content),
                        Executable = existing != null && existing.Executable, Mode = existing == null ? null : existing.Mode });
                }
            }
            scene.CommitFiles(staged);
            scene.Machine.Processes = processes;
            scene.Machine.MemoryUsedMiB = memoryUsed;
            return "";
        }

        private static string LineIfText(string text)
        {
            return string.IsNullOrEmpty(text) || text.EndsWith("\n", StringComparison.Ordinal) ? text ?? "" : text + "\n";
        }

        private static void ExecuteTemplate(Scene scene, ProgramTemplate template, List<string> args, out string output, out string error, out int exitCode)
        {
            output = "";
            error = "";
            exitCode = 0;
            if (args.Count == 1 && (args[0] == "--help" || args[0] == "-h") && template.Help != null)
            {
                output = LineIfText(template.Help);
                return;
            }
            if (args.Count == 1 && args[0] == "--version" && template.Version != null)
            {
                output = LineIfText(template.Version);
                return;
            }
            var bound = new BoundArguments { PlaceholderPattern = GetPlaceholderPattern(template) };
            string bindError = Bind(scene, template, args, bound);
            if (bindError.Length > 0)
            {
                error = template.Name + ": " + bindError + "\n" + LineIfText(template.UsageError);
                exitCode = 2;
                return;
            }
            ProgramRule rule = template.Rules.FirstOrDefault(candidate => candidate.When.All(condition => Matches(scene, condition, bound)));
            if (rule == null)
            {
                error = LineIfText(template.NoMatchError == null ? template.Name + ": no matching simulated behavior" : Expand(template.NoMatchError, bound));
                exitCode = template.NoMatchExitCode;
                return;
            }
            if (rule.ExitCode == 0)
            {
                string effectError = RunEffects(scene, rule.Effects, bound);
                if (effectError.Length > 0)
                {
                    error = template.Name + ": " + effectError + "\n";
                    exitCode = 1;
                    return;
                }
            }
            output = Expand(rule.Output, bound);
            error = Expand(rule.Error, bound);
            exitCode = rule.ExitCode;
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidDataException(message);
        }

        private static bool IsPath(string path)
        {
            if (path == "/") return true;
            if (string.IsNullOrEmpty(path) || path[0] != '/' || path.IndexOfAny(new[] { '\0', '\r', '\n' }) >= 0) return false;
            return path.Substring(1).Split('/').All(segment => segment != "" && segment != "." && segment != "..");
        }

        private static bool IsLine(string value)
        {
            return !string.IsNullOrWhiteSpace(value) && value.IndexOfAny(new[] { '\0', '\r', '\n' }) < 0;
        }

        private static bool InRange(int value, int max) { return value >= 0 && value <= max; }

        private static void ValidateProcess(ProcessResource process, string where, bool allowAutoPid, bool dynamicGpu = false)
        {
            Require(process != null, where + ": process must be an object");
            Require(process.Pid >= (allowAutoPid ? 0 : 1) && IsLine(process.Command) && IsLine(process.User), where + ": invalid PID, command, or user");
            Require(new[] { "R", "S", "D", "T", "Z", "I" }.Contains(process.State), where + ": invalid process State");
            Require(process.MemoryMiB >= 0 && process.CpuPercent >= 0 && !double.IsInfinity(process.CpuPercent), where + ": invalid CPU or memory use");
            Require(process.GpuMemoryMiB >= 0 && InRange(process.GpuUtilPercent, 100) &&
                (dynamicGpu ? !process.GpuIndex.HasValue : process.GpuIndex.HasValue ? process.GpuIndex.Value >= 0 : process.GpuMemoryMiB == 0 && process.GpuUtilPercent == 0), where + ": invalid GPU resource use");
        }

        internal static void ValidateMachine(Machine machine, string where)
        {
            Require(machine != null, where + ": missing Machine");
            Require(IsLine(machine.Hostname) && IsLine(machine.CpuModel), where + ": invalid Hostname or CpuModel");
            Require(machine.Sockets > 0 && machine.CoresPerSocket > 0 && machine.ThreadsPerCore > 0 &&
                (decimal)machine.Sockets * machine.CoresPerSocket * machine.ThreadsPerCore <= int.MaxValue, where + ": invalid CPU topology");
            Require((machine.CpuUserPercent ?? 0) >= 0 && machine.CpuSystemPercent >= 0 && machine.CpuWaitPercent >= 0 &&
                (machine.CpuUserPercent ?? 0) + machine.CpuSystemPercent + machine.CpuWaitPercent <= 100, where + ": invalid CPU utilization percentages");
            Require(machine.MemoryMiB > 0 && InRange(machine.MemoryUsedMiB, machine.MemoryMiB) && machine.SwapMiB >= 0 && InRange(machine.SwapUsedMiB, machine.SwapMiB), where + ": invalid system memory");
            Require(machine.UptimeMinutes >= 0 && machine.LoadAverage != null && machine.LoadAverage.Count == 3 &&
                machine.LoadAverage.All(load => load >= 0 && !double.IsInfinity(load)), where + ": invalid uptime or load averages");
            Require(machine.Disks != null && machine.Gpus != null && machine.Processes != null, where + ": missing disk, GPU, or process list");
            var devices = new HashSet<string>(StringComparer.Ordinal);
            var mounts = new HashSet<string>(StringComparer.Ordinal);
            foreach (DiskResource disk in machine.Disks)
            {
                Require(disk != null && IsPath(disk.Device) && IsPath(disk.Mount) && IsLine(disk.FsType) && disk.SizeMiB > 0 &&
                    InRange(disk.UsedMiB, disk.SizeMiB) && devices.Add(disk.Device) && mounts.Add(disk.Mount), where + ": invalid or duplicate disk");
            }
            var indices = new HashSet<int>();
            var buses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (GpuResource gpu in machine.Gpus)
            {
                Require(gpu != null && gpu.Index >= 0 && IsLine(gpu.Name) && IsLine(gpu.BusId) && indices.Add(gpu.Index) && buses.Add(gpu.BusId) &&
                    gpu.MemoryMiB > 0 && InRange(gpu.ReservedMiB, gpu.MemoryMiB) && InRange(gpu.IdleUtilPercent, 100) && gpu.TemperatureC >= 0, where + ": invalid or duplicate GPU");
            }
            Require(machine.Gpus.Count == 0 || (IsLine(machine.DriverVersion) && IsLine(machine.DriverCudaVersion)), where + ": missing GPU driver metadata");
            var pids = new HashSet<int>();
            foreach (ProcessResource process in machine.Processes)
            {
                ValidateProcess(process, where, false);
                Require(pids.Add(process.Pid), where + ": duplicate PID " + process.Pid.ToString(Invariant));
                Require(!process.GpuIndex.HasValue || indices.Contains(process.GpuIndex.Value), where + ": process uses a missing GPU");
            }
            Require(machine.Processes.Sum(process => (long)process.MemoryMiB) <= machine.MemoryUsedMiB, where + ": processes exceed used system memory");
            foreach (GpuResource gpu in machine.Gpus)
                Require(machine.Processes.Where(process => process.GpuIndex == gpu.Index).Sum(process => (long)process.GpuMemoryMiB) + gpu.ReservedMiB <= gpu.MemoryMiB,
                    where + ": processes and reservations exceed GPU memory");
        }

        private static void ValidateText(string text, HashSet<string> ids, string where, Regex pattern)
        {
            if (text == null) return;
            foreach (Match match in pattern.Matches(text))
            {
                Require(ids.Contains(match.Groups[1].Value), where + ": unknown placeholder " + match.Value);
                Require(match.Groups[2].Value != "html" || !match.Groups[3].Success, where + ": the html placeholder filter does not take suffixes");
            }
        }

        private static void ValidateTemplates(List<ProgramTemplate> templates, HashSet<string> names, string where)
        {
            Require(templates != null, where + ": missing Templates");
            foreach (ProgramTemplate template in templates)
            {
                Require(template != null && template.SchemaVersion == 1 && !string.IsNullOrEmpty(template.Name) && template.Aliases != null &&
                    template.Arguments != null && template.Rules != null && template.Rules.Count > 0 && InRange(template.NoMatchExitCode, 255), where + ": invalid template or unsupported SchemaVersion");
                string title = where + " / " + template.Name;
                foreach (string name in new[] { template.Name }.Concat(template.Aliases))
                    Require(name != null && NamePattern.IsMatch(name) && names.Add(name) && !Builtins.Contains(name) && !ShellBuiltins.Contains(name), title + ": invalid, reserved or duplicate command name " + name);
                var allIds = new HashSet<string>(new[] { "cwd", "host" }, StringComparer.Ordinal);
                var flags = new HashSet<string>(StringComparer.Ordinal);
                if (template.Help != null) { flags.Add("-h"); flags.Add("--help"); }
                if (template.Version != null) flags.Add("--version");
                bool optionalPositional = false;
                foreach (ProgramArgument argument in template.Arguments)
                {
                    Require(argument != null && argument.Id != null && IdPattern.IsMatch(argument.Id) && allIds.Add(argument.Id) && argument.Choices != null && argument.Flags != null,
                        title + ": invalid or duplicate argument Id");
                    string location = title + " / " + argument.Id;
                    Require(argument.Choices.All(value => value != null) && argument.Choices.Distinct(StringComparer.Ordinal).Count() == argument.Choices.Count, location + ": invalid or duplicate choice");
                    Require(!argument.Required || argument.Default == null, location + ": required argument cannot have a default");
                    Require(argument.Default == null || argument.Choices.Count == 0 || argument.Choices.Contains(argument.Default), location + ": default must be in Choices");
                    if (argument.Kind == "positional")
                    {
                        Require(argument.Flags.Count == 0 && (!optionalPositional || !argument.Required), location + ": positional arguments cannot use flags and required ones must come first");
                        optionalPositional = !argument.Required;
                    }
                    else
                    {
                        Require((argument.Kind == "option" || argument.Kind == "switch") && argument.Flags.Count > 0, location + ": invalid Kind or missing Flags");
                        if (argument.Kind == "switch") Require(argument.Default == null && argument.Choices.Count == 0, location + ": switch defaults to false and cannot have Choices");
                        foreach (string flag in argument.Flags)
                            Require(flag != null && Regex.IsMatch(flag, @"^--?[A-Za-z0-9][A-Za-z0-9_-]*$") && flags.Add(flag), location + ": invalid or duplicate flag " + flag);
                    }
                }
                Regex pattern = GetPlaceholderPattern(template);
                Action<string> validateText = value => ValidateText(value, allIds, title, pattern);
                validateText(template.NoMatchError);
                bool unconditional = false;
                foreach (ProgramRule rule in template.Rules)
                {
                    Require(!unconditional && rule != null && rule.When != null && rule.Effects != null && InRange(rule.ExitCode, 255), title + ": invalid rule or rule after unconditional fallback");
                    unconditional = rule.When.Count == 0;
                    validateText(rule.Output);
                    validateText(rule.Error);
                    foreach (ProgramCondition condition in rule.When)
                    {
                        Require(condition != null && new[] { "equals", "present", "path-exists", "file-exists", "file-readable", "directory-exists", "gpu-exists", "gpu-visible" }.Contains(condition.Kind) &&
                            condition.Value != null && (condition.Kind == "equals") == (condition.Expected != null), title + ": invalid condition or missing comparison value");
                        if (condition.Kind == "present") Require(allIds.Contains(condition.Value) && condition.Value != "cwd" && condition.Value != "host", title + ": present needs the literal argument Id");
                        validateText(condition.Value);
                        validateText(condition.Expected);
                    }
                    Require(rule.ExitCode == 0 || rule.Effects.Count == 0, title + ": rules with an error exit code cannot have effects");
                    foreach (ProgramEffect effect in rule.Effects)
                    {
                        Require(effect != null && new[] { "mkdir", "write-file", "start-process" }.Contains(effect.Kind), title + ": invalid effect Kind");
                        if (effect.Kind == "start-process")
                        {
                            Require(effect.Path == null && effect.Content == null && effect.VisibleGpuIndex != "", title + ": invalid start-process effect");
                            ValidateProcess(effect.Process, title, true, effect.VisibleGpuIndex != null);
                            validateText(effect.VisibleGpuIndex);
                            validateText(effect.Process.Command);
                            validateText(effect.Process.User);
                            validateText(effect.Process.Arguments);
                        }
                        else
                        {
                            Require(effect.Process == null && effect.VisibleGpuIndex == null && !string.IsNullOrEmpty(effect.Path) && (effect.Kind == "write-file" || effect.Content == null), title + ": invalid file effect");
                            validateText(effect.Path);
                            validateText(effect.Content);
                        }
                    }
                }
            }
        }

        public static void Validate(Exam exam)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            ValidateTemplates(exam.Templates, names, "Exam.Templates");
            if (exam.GlobalMachine != null) ValidateMachine(exam.GlobalMachine, "Exam.GlobalMachine");
            foreach (Question question in exam.Questions)
            {
                Require(question != null && question.Initial != null, "Question must have an Initial scene");
                string where = "Question " + question.Id;
                if (!exam.UsesGlobalMachine(question)) ValidateMachine(question.Initial.Machine, where);
                ValidateTemplates(question.Initial.Templates, new HashSet<string>(names, StringComparer.Ordinal), where + ".Initial.Templates");
            }
        }
    }
}
