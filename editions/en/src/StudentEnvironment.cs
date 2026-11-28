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
            var output = new StringBuilder("LinuxExam Environment Check");
            output.AppendLine().AppendLine(Ready ? "All required checks passed." : "Some required checks failed. See the details below.").AppendLine();
            foreach (var check in checks)
            {
                var status = check.Status == "pass" ? "Pass" : check.Status == "fail" ? "Fail" : "Note";
                output.Append('[').Append(status).Append("] ").Append(check.Label).Append(" ").AppendLine(check.Detail);
                if (check.Remediation.Length > 0) output.Append("    ").AppendLine(check.Remediation);
            }
            return output.ToString();
        }
    }

    internal static class StudentEnvironment
    {
        private const int Framework48Release = 528040;
        private const ushort Amd64 = 0x8664, Arm64 = 0xaa64, X86 = 0x014c, Arm = 0x01c4;
        private const string Reextract = "Extract the entire student ZIP provided by your teacher and start the program from the extracted folder.";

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
                "Read the x64 student application's assembly information.", "Could not verify a readable x64 student application.");
            CheckStudentFile(report, baseDir, "student_config", "student.exe.config", IsStudentConfiguration,
                "Found a valid .NET Framework 4.8 startup configuration.", "No valid .NET Framework 4.8 startup configuration found.");
            CheckPackage(report, Path.Combine(baseDir, "exam.package"));
            var fields = report.Fields ?? new List<Field> { new Field { Filename = true } };
            CheckStorage(report, baseDir, workDir, SecurePaths.StateName(new string('0', Secure.DigestLength * 2)),
                SecurePaths.AnswerName(fields, null, Guid.Empty.ToString("N")));
            CheckClock(report);
            report.Advisory("network", "Network time", "No network request was made during this check. You can take the exam offline.", String.Empty);
            return report;
        }

        private static void CheckWindows(StudentEnvironmentReport report)
        {
            var version = new WindowsVersion { Size = Marshal.SizeOf(typeof(WindowsVersion)) };
            bool detected = Environment.OSVersion.Platform == PlatformID.Win32NT && RtlGetVersion(ref version) == 0;
            bool supported = detected && version.ProductType == 1 && version.Major == 10 && version.Build >= 10240;
            string detail = "Could not read Windows version.";
            if (detected)
            {
                string family = version.ProductType != 1 ? "Windows Server" :
                    supported ? (version.Build >= 22000 ? "Windows 11" : "Windows 10") : "Windows client";
                detail = String.Format(CultureInfo.InvariantCulture, "{0} ({1}.{2}, build {3}).", family, version.Major, version.Minor, version.Build);
            }
            report.Required("windows", "Windows version", supported, detail, "Use a desktop edition of Windows 10 or 11.");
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
                machine == X86 ? "x86" : machine == Arm ? "ARM" : "Unknown";
            report.Required("architecture", "System architecture", machine == Amd64, "Native Windows architecture: " + family + ".",
                "Use a computer running native x64 (AMD64) Windows.");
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
                ? "Detected Release " + release.ToString(CultureInfo.InvariantCulture) + " (528040 or later required)."
                : "No supported .NET Framework Release registry value found.";
            report.Required("framework", ".NET Framework", release >= Framework48Release, detail,
                "Install or enable .NET Framework 4.8 or a later 4.x release, then run the check again.");
        }

        private static void CheckStudentFile(StudentEnvironmentReport report, string baseDir, string id, string filename,
                                             Func<string, bool> validate, string passedDetail, string failedDetail)
        {
            bool passed = false;
            try { passed = validate(Path.Combine(baseDir, filename)); }
            catch (FileNotFoundException) { failedDetail = "File missing."; }
            catch (DirectoryNotFoundException) { failedDetail = "File missing."; }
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
            string failure = "Invalid exam format or checksum.";
            try { report.PackageSummary = Secure.ReadOpening(path, out report.Fields, out report.Validation, out report.Instructions); }
            catch (FileNotFoundException) { failure = "File missing."; }
            catch (DirectoryNotFoundException) { failure = "File missing."; }
            catch (InvalidDataException) { }
            catch (EndOfStreamException) { }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            catch (IOException) { failure = "Cannot read the exam file."; }
            catch (UnauthorizedAccessException) { failure = "Cannot read the exam file."; }
            catch (SecurityException) { failure = "Cannot read the exam file."; }
            report.Required("package", "exam.package", report.PackageSummary != null, report.PackageSummary ?? failure,
                "Extract the student ZIP again. Place exam.package and student.exe in the same folder. If this fails again, ask your teacher to check the package.");
        }

        internal static void CheckStorage(StudentEnvironmentReport report, string baseDir, string workDir, string stateName, string answerName)
        {
            bool defaultWork = String.Equals(Path.Combine(baseDir, "data"), workDir, StringComparison.OrdinalIgnoreCase);
            CheckWritable(report, baseDir, workDir, "data", defaultWork ? "Attempt directory (data)" : "Attempt directory",
                Math.Max(stateName.Length + SecurePaths.PendingAnswer.Length, SecurePaths.AtomicName().Length));
            CheckWritable(report, baseDir, Path.Combine(workDir, "submitted"), "submitted",
                defaultWork ? "Submission directory (data\\submitted)" : "Submission directory (submitted)",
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
                if (error != 183 && error != 80) throw new IOException("Could not create a temporary test directory.", new System.ComponentModel.Win32Exception(error));
            }
            throw new IOException("Could not allocate a temporary test directory.");
        }

        private static void CheckWritable(StudentEnvironmentReport report, string baseDir, string directory, string id, string label, int filenameLength)
        {
            bool passed = false;
            bool exists = false;
            string failure = "Could not create, write or clean up the temporary test file.";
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
                        string location = parent == target ? "The directory" : "The parent directory";
                        if ((attributes & FileAttributes.Directory) == 0)
                        {
                            failure = location + " is occupied by a file of the same name.";
                            throw new IOException();
                        }
                        if ((attributes & FileAttributes.ReparsePoint) != 0)
                        {
                            failure = location + " points to another location.";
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
            catch (PathTooLongException) { passed = false; failure = "The checkpoint or submission path would be too long. Extract to a shorter path."; }
            catch (IOException) { passed = false; }
            catch (UnauthorizedAccessException) { passed = false; failure = "Windows denied access to the directory or temporary file."; }
            catch (SecurityException) { passed = false; failure = "Windows denied access to the directory or temporary file."; }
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
                ? (exists ? "Wrote and read back a temporary file in the target directory." : "Directory does not exist yet. Successfully created and tested a temporary directory under its parent.")
                : failure;
            report.Required(id, label, passed, detail,
                "Check that you can write here, that the disk has free space, and that no file or link uses the directory name. If you have already started, keep the original folder and its data directory. If needed, extract the complete ZIP to a writable folder with a shorter path.");
        }

        private static void CheckClock(StudentEnvironmentReport report)
        {
            try
            {
                var start = GetTickCount64();
                bool available = GetTickCount64() >= start;
                report.Required("clock", "Local timer", available, available ? "Windows monotonic timer is available." : "Unexpected reading from the Windows monotonic timer.",
                    "Restart the computer and try again. If the problem persists, use another computer.");
            }
            catch (EntryPointNotFoundException)
            {
                report.Required("clock", "Local timer", false, "Could not read the Windows monotonic timer.", "Use a supported Windows computer.");
            }
            report.Advisory("clock_accuracy", "System date and time", "Check the date, time and time zone in Windows Settings.", "This offline check cannot verify the accuracy of the system clock.");
        }
    }
}
