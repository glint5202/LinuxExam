using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using System.Xml;
using Microsoft.Win32;

namespace LinuxExam
{
    internal sealed class StudentEnvironmentCheck
    {
        public string Id { get; private set; }
        public string Label { get; private set; }
        public bool Required { get; private set; }
        public string Status { get; private set; }
        public string Detail { get; private set; }
        public string Remediation { get; private set; }

        internal StudentEnvironmentCheck(string id, string label, bool required, string status, string detail, string remediation)
        {
            Id = id;
            Label = label;
            Required = required;
            Status = status;
            Detail = detail;
            Remediation = remediation;
        }
    }

    internal sealed class StudentEnvironmentReport
    {
        private readonly List<StudentEnvironmentCheck> checks = new List<StudentEnvironmentCheck>();

        public bool Ready { get { return checks.All(check => !check.Required || check.Status == "pass"); } }
        public IEnumerable<StudentEnvironmentCheck> Checks { get { return checks.AsReadOnly(); } }
        internal bool Writable { get { return checks.Where(check => check.Id == "data" || check.Id == "submitted").All(check => check.Status == "pass"); } }
        internal string PackageSummary;
        internal List<Field> Fields;
        internal bool Validation;
        internal string Instructions;

        internal void Required(string id, string label, bool passed, string detail, string remediation)
        {
            checks.Add(new StudentEnvironmentCheck(id, label, true, passed ? "pass" : "fail", detail, passed ? String.Empty : remediation));
        }

        internal void Advisory(string id, string label, string detail, string remediation)
        {
            checks.Add(new StudentEnvironmentCheck(id, label, false, "advisory", detail, remediation));
        }

        public string ToDisplayText()
        {
            var output = new StringBuilder("LinuxExam 运行环境检查");
            output.AppendLine().AppendLine(Ready ? "必需项全部通过。" : "有必需项未通过，请按下列提示处理。").AppendLine();
            foreach (var check in checks)
            {
                var status = check.Status == "pass" ? "通过" : check.Status == "fail" ? "未通过" : "提示";
                output.Append('[').Append(status).Append("] ").Append(check.Label).Append("　").AppendLine(check.Detail);
                if (check.Remediation.Length > 0) output.Append("    ").AppendLine(check.Remediation);
            }
            return output.ToString();
        }
    }

    internal static class StudentEnvironment
    {
        private const int Framework48Release = 528040;
        private const ushort Amd64 = 0x8664, Arm64 = 0xaa64, X86 = 0x014c, Arm = 0x01c4;
        private const string Reextract = "请重新完整解压教师提供的学生 ZIP，然后从解压后的文件夹启动。";

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WindowsVersion
        {
            internal int Size, Major, Minor, Build, Platform;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            internal string ServicePack;
            internal ushort ServicePackMajor, ServicePackMinor, SuiteMask;
            internal byte ProductType, Reserved;
        }

        [DllImport("ntdll.dll", ExactSpelling = true)]
        private static extern int RtlGetVersion(ref WindowsVersion version);

        [DllImport("kernel32.dll", ExactSpelling = true)]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll", ExactSpelling = true)]
        private static extern bool IsWow64Process2(IntPtr process, out ushort processMachine, out ushort nativeMachine);

        [DllImport("kernel32.dll", ExactSpelling = true)]
        private static extern ulong GetTickCount64();

        internal static StudentEnvironmentReport Check(string baseDir, string workDir)
        {
            var report = new StudentEnvironmentReport();
            CheckWindows(report);
            CheckArchitecture(report);
            CheckFramework(report);
            CheckStudentFile(report, baseDir, "student_exe", "student.exe", IsStudentExecutable,
                "已读取学生端 x64 程序的程序集信息。", "无法确认是可读的学生端 x64 程序。");
            CheckStudentFile(report, baseDir, "student_config", "student.exe.config", IsStudentConfiguration,
                "找到有效的 .NET Framework 4.8 启动配置。", "找不到有效的 .NET Framework 4.8 启动配置。");
            CheckPackage(report, Path.Combine(baseDir, "exam.package"));
            var fields = report.Fields ?? new List<Field> { new Field { Filename = true } };
            CheckStorage(report, baseDir, workDir, SecurePaths.StateName(new string('0', Secure.DigestLength * 2)),
                SecurePaths.AnswerName(fields, null, Guid.Empty.ToString("N")));
            CheckClock(report);
            report.Advisory("network", "联网校时", "本次检查未发起网络请求。考试支持离线作答。", String.Empty);
            return report;
        }

        private static void CheckWindows(StudentEnvironmentReport report)
        {
            var version = new WindowsVersion { Size = Marshal.SizeOf(typeof(WindowsVersion)) };
            bool detected = Environment.OSVersion.Platform == PlatformID.Win32NT && RtlGetVersion(ref version) == 0;
            bool supported = detected && version.ProductType == 1 && version.Major == 10 && version.Build >= 10240;
            string detail = "无法读取 Windows 版本。";
            if (detected)
            {
                string family = version.ProductType != 1 ? "Windows Server" :
                    supported ? (version.Build >= 22000 ? "Windows 11" : "Windows 10") : "Windows 客户端";
                detail = String.Format(CultureInfo.InvariantCulture, "{0}（{1}.{2}，内部版本 {3}）。", family, version.Major, version.Minor, version.Build);
            }
            report.Required("windows", "Windows 版本", supported, detail, "请使用 Windows 10 或 Windows 11 客户端电脑。");
        }

        private static void CheckArchitecture(StudentEnvironmentReport report)
        {
            ushort machine = 0;
            if (Environment.OSVersion.Platform == PlatformID.Win32NT)
            {
                ushort process, native;
                try
                {
                    if (IsWow64Process2(GetCurrentProcess(), out process, out native)) machine = native;
                }
                catch (EntryPointNotFoundException)
                {
                    // Older Windows releases predate IsWow64Process2. Read the system value, not this process's environment.
                    try
                    {
                        using (var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager\Environment"))
                        {
                            var value = key == null ? null : key.GetValue("PROCESSOR_ARCHITECTURE") as string;
                            if (String.Equals(value, "AMD64", StringComparison.OrdinalIgnoreCase)) machine = Amd64;
                            else if (String.Equals(value, "ARM64", StringComparison.OrdinalIgnoreCase)) machine = Arm64;
                            else if (String.Equals(value, "x86", StringComparison.OrdinalIgnoreCase)) machine = X86;
                            else if (String.Equals(value, "ARM", StringComparison.OrdinalIgnoreCase)) machine = Arm;
                        }
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                    catch (SecurityException) { }
                }
            }
            string family = machine == Amd64 ? "x64 (AMD64)" : machine == Arm64 ? "ARM64" :
                machine == X86 ? "x86" : machine == Arm ? "ARM" : "未知";
            report.Required("architecture", "系统架构", machine == Amd64, "Windows 原生架构为 " + family + "。",
                "请使用原生 x64 (AMD64) Windows 电脑。");
        }

        private static void CheckFramework(StudentEnvironmentReport report)
        {
            int release = 0;
            try
            {
                var view = Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Registry32;
                using (var hive = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                using (var key = hive.OpenSubKey(@"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full"))
                {
                    var value = key == null ? null : key.GetValue("Release");
                    if (value is int) release = (int)value;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (SecurityException) { }
            string detail = release > 0
                ? "检测到 Release " + release.ToString(CultureInfo.InvariantCulture) + "（要求至少 528040）。"
                : "未读取到受支持的 .NET Framework Release 记录。";
            report.Required("framework", ".NET Framework", release >= Framework48Release, detail,
                "请在 Windows 中安装或启用 .NET Framework 4.8 或更新的 4.x 版本，再重新运行检查。");
        }

        private static void CheckStudentFile(StudentEnvironmentReport report, string baseDir, string id, string filename,
                                             Func<string, bool> validate, string passedDetail, string failedDetail)
        {
            bool passed = false;
            try { passed = validate(Path.Combine(baseDir, filename)); }
            catch (FileNotFoundException) { failedDetail = "缺少该文件。"; }
            catch (DirectoryNotFoundException) { failedDetail = "缺少该文件。"; }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (SecurityException) { }
            catch (BadImageFormatException) { }
            catch (XmlException) { }
            report.Required(id, filename, passed, passed ? passedDetail : failedDetail, Reextract);
        }

        private static bool IsStudentExecutable(string path)
        {
            var assembly = AssemblyName.GetAssemblyName(path);
            return assembly.ProcessorArchitecture == ProcessorArchitecture.Amd64 &&
                String.Equals(assembly.Name, "student", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsStudentConfiguration(string path)
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 65536 };
            var configuration = new XmlDocument { XmlResolver = null };
            using (var stream = File.OpenRead(path))
            using (var reader = XmlReader.Create(stream, settings)) configuration.Load(reader);
            const string skuPrefix = ".NETFramework,Version=v";
            foreach (XmlElement runtime in configuration.SelectNodes("/configuration/startup/supportedRuntime"))
            {
                var sku = runtime.GetAttribute("sku");
                Version version;
                if (runtime.GetAttribute("version") == "v4.0" && sku.StartsWith(skuPrefix, StringComparison.Ordinal) &&
                    Version.TryParse(sku.Substring(skuPrefix.Length), out version) && version.Major == 4 && version.Minor >= 8) return true;
            }
            return false;
        }

        private static void CheckPackage(StudentEnvironmentReport report, string path)
        {
            string failure = "试卷格式或校验和无效。";
            try { report.PackageSummary = Secure.ReadOpening(path, out report.Fields, out report.Validation, out report.Instructions); }
            catch (FileNotFoundException) { failure = "缺少该文件。"; }
            catch (DirectoryNotFoundException) { failure = "缺少该文件。"; }
            catch (InvalidDataException) { }
            catch (EndOfStreamException) { }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            catch (IOException) { failure = "无法读取试卷文件。"; }
            catch (UnauthorizedAccessException) { failure = "无法读取试卷文件。"; }
            catch (SecurityException) { failure = "无法读取试卷文件。"; }
            report.Required("package", "exam.package", report.PackageSummary != null, report.PackageSummary ?? failure,
                "请重新解压教师提供的学生 ZIP，确保 exam.package 和 student.exe 在同一文件夹。若仍失败，请联系教师确认试卷包。");
        }

        internal static void CheckStorage(StudentEnvironmentReport report, string baseDir, string workDir, string stateName, string answerName)
        {
            bool defaultWork = String.Equals(Path.Combine(baseDir, "data"), workDir, StringComparison.OrdinalIgnoreCase);
            CheckWritable(report, baseDir, workDir, "data", defaultWork ? "作答目录（data）" : "作答目录",
                Math.Max(stateName.Length + SecurePaths.PendingAnswer.Length, SecurePaths.AtomicName().Length));
            CheckWritable(report, baseDir, Path.Combine(workDir, "submitted"), "submitted",
                defaultWork ? "答卷输出目录（data\\submitted）" : "答卷输出目录（submitted）",
                Math.Max(answerName.Length, SecurePaths.AtomicName().Length));
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CreateDirectory(string path, IntPtr securityAttributes);

        private static string CreateProbeDirectory(string parent, string component)
        {
            for (int tries = 0; tries < 32; ++tries)
            {
                string nonce = Guid.NewGuid().ToString("N");
                int length = Math.Max(12, component.Length);
                string name = nonce.PadRight(length, 'x').Substring(0, length);
                if (String.Equals(name, component, StringComparison.OrdinalIgnoreCase)) continue;
                string path = Path.Combine(parent, name);
                if (CreateDirectory(path, IntPtr.Zero)) return path;
                int error = Marshal.GetLastWin32Error();
                if (error != 183 && error != 80) throw new IOException("无法创建临时检测目录。", new System.ComponentModel.Win32Exception(error));
            }
            throw new IOException("无法分配临时检测目录。");
        }

        private static void CheckWritable(StudentEnvironmentReport report, string baseDir, string directory, string id, string label, int filenameLength)
        {
            bool passed = false;
            bool exists = false;
            string failure = "无法创建、写入或清理临时测试文件。";
            var created = new List<string>();
            try
            {
                string boundary = new DirectoryInfo(baseDir).FullName.TrimEnd(Path.DirectorySeparatorChar);
                string closest = null;
                var missing = new List<string>();
                var target = new DirectoryInfo(directory);
                for (var parent = target; parent != null; parent = parent.Parent)
                {
                    try
                    {
                        var attributes = File.GetAttributes(parent.FullName);
                        string location = parent == target ? "该目录" : "上级目录";
                        if ((attributes & FileAttributes.Directory) == 0)
                        {
                            failure = location + "被同名文件占用。";
                            throw new IOException();
                        }
                        if ((attributes & FileAttributes.ReparsePoint) != 0)
                        {
                            failure = location + "指向其他位置。";
                            throw new IOException();
                        }
                        if (closest == null) closest = parent.FullName;
                    }
                    catch (FileNotFoundException) { missing.Add(parent.Name); }
                    catch (DirectoryNotFoundException) { missing.Add(parent.Name); }
                    if (String.Equals(parent.FullName.TrimEnd(Path.DirectorySeparatorChar), boundary, StringComparison.OrdinalIgnoreCase)) break;
                }
                exists = missing.Count == 0;
                if (closest == null) throw new DirectoryNotFoundException();

                // The permanent path may be created by another client at any moment. Use a separate tree for absent directories.
                string probeDirectory = closest;
                if (missing.Count > 0)
                {
                    int first = missing.Count - 1;
                    probeDirectory = CreateProbeDirectory(closest, missing[first]);
                    created.Add(probeDirectory);
                    // Borrow name length from the probe file so even a one-character missing
                    // directory can use a private sibling without changing the exact path boundary.
                    filenameLength -= Path.GetFileName(probeDirectory).Length - missing[first].Length;
                    for (int depth = first - 1; depth >= 0; depth--)
                    {
                        probeDirectory = Path.Combine(probeDirectory, missing[depth]);
                        Directory.CreateDirectory(probeDirectory);
                        created.Add(probeDirectory);
                    }
                }
                // Use the same path length as the longest file this phase will write.
                string probe = Path.Combine(probeDirectory, Guid.NewGuid().ToString("N").PadRight(filenameLength, 'x'));
                using (var stream = new FileStream(probe, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 256, FileOptions.DeleteOnClose))
                {
                    stream.WriteByte(42);
                    stream.Flush(true);
                    stream.Position = 0;
                    passed = stream.ReadByte() == 42;
                }
            }
            catch (PathTooLongException) { passed = false; failure = "该目录下的存档或交卷文件路径过长，请缩短解压路径。"; }
            catch (IOException) { passed = false; }
            catch (UnauthorizedAccessException) { passed = false; failure = "Windows 拒绝访问该目录或临时文件。"; }
            catch (SecurityException) { passed = false; failure = "Windows 拒绝访问该目录或临时文件。"; }
            finally
            {
                for (int i = created.Count - 1; i >= 0; i--)
                {
                    try { Directory.Delete(created[i]); }
                    catch (IOException) { passed = false; }
                    catch (UnauthorizedAccessException) { passed = false; }
                    catch (SecurityException) { passed = false; }
                }
            }
            string detail = passed
                ? (exists ? "已在实际目录写入并读回临时测试文件。" : "目录尚未建立，已在上级目录试建并完成临时文件读写。")
                : failure;
            report.Required(id, label, passed, detail,
                "请确认目录可写、有可用磁盘空间，且目录名未被文件或链接占用。已有作答时请先保留原目录及其 data。必要时将整套学生文件解压到层级较浅的可写文件夹。");
        }

        private static void CheckClock(StudentEnvironmentReport report)
        {
            try
            {
                var start = GetTickCount64();
                bool available = GetTickCount64() >= start;
                report.Required("clock", "本机计时", available, available ? "可读取 Windows 单调计时器。" : "Windows 单调计时器读数异常。",
                    "请重启电脑后重试，若仍失败请换一台电脑。");
            }
            catch (EntryPointNotFoundException)
            {
                report.Required("clock", "本机计时", false, "无法读取 Windows 单调计时器。", "请换一台受支持的 Windows 电脑。");
            }
            report.Advisory("clock_accuracy", "系统日期和时间", "请在 Windows 设置中确认日期、时间及时区。", "本次离线检查无法确认系统时间是否准确。");
        }
    }
}
