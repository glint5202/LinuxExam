using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace LinuxExam
{
    public static partial class Teacher
    {
        private const string ReviewPrefix = "review-";
        private const string ReviewExtension = ".md";

        public static List<string> ExportReview(List<Answer> answers, string dir, Exam rubric = null)
        {
            if (rubric != null && !ReviewRubricMatches(rubric, answers))
                throw new InvalidDataException("The marking notes refer to a different exam or different question IDs.");

            var output = new List<string>(answers.Count);
            if (answers.Count == 0) return output;

            dir = Path.GetFullPath(dir);
            int stemLimit = ReportStemLimit(dir, ReviewExtension);
            Directory.CreateDirectory(dir);
            var rubricQuestions = rubric == null ? null : rubric.Questions.ToDictionary(q => q.Id, StringComparer.Ordinal);
            try
            {
                foreach (Answer answer in answers)
                {
                    string staged;
                    string path = ReviewFilePath(dir, answer.Attempt, stemLimit, 1);
                    var stream = CreateAtomicFile(dir, path, out staged);
                    try
                    {
                        using (stream)
                        {
                            using (var writer = new StreamWriter(stream, new UTF8Encoding(false), 4096, true))
                                WriteReview(writer, answer, rubricQuestions);
                            stream.Flush(true);
                        }

                        for (int copy = 2; ; copy++)
                        {
                            try
                            {
                                File.Move(staged, path);
                            }
                            catch (IOException)
                            {
                                if (!File.Exists(path) && !Directory.Exists(path)) throw;
                                path = ReviewFilePath(dir, answer.Attempt, stemLimit, copy);
                                continue;
                            }
                            staged = null;
                            output.Add(path);
                            break;
                        }
                    }
                    finally
                    {
                        if (staged != null && File.Exists(staged)) File.Delete(staged);
                    }
                }
            }
            catch (Exception error)
            {
                var cleanupErrors = new List<string>();
                foreach (string path in output)
                {
                    try { File.Delete(path); }
                    catch (IOException failure) { cleanupErrors.Add(failure.Message); }
                    catch (UnauthorizedAccessException failure) { cleanupErrors.Add(failure.Message); }
                }
                if (cleanupErrors.Count > 0)
                    throw new IOException("Readable report export failed. Some files created by this export could not be removed.\n" + error.Message + "\n" + String.Join("\n", cleanupErrors), error);
                throw;
            }
            return output;
        }

        private static int ReportStemLimit(string dir, string extension)
        {
            int limit = MaxLegacyFilePath - Path.Combine(dir, ReviewPrefix + extension).Length;
            if (limit <= 0)
                throw new PathTooLongException("Output directory too long for a submission filename: " + dir);
            return limit;
        }

        private static string BoundedReportStem(string preferred, string attempt, int limit)
        {
            if (preferred.Length <= limit) return preferred;
            string digest;
            using (var hash = SHA256.Create())
                digest = Hex(hash.ComputeHash(Encoding.UTF8.GetBytes(attempt ?? ""))).Substring(0, Math.Min(16, limit));
            int prefixLength = limit - digest.Length - 1;
            return prefixLength > 0 ? preferred.Substring(0, prefixLength) + "-" + digest : digest;
        }

        private static string ReviewFilePath(string dir, string attempt, int stemLimit, int copy)
        {
            string suffix = copy == 1 ? "" : "-" + copy.ToString(CultureInfo.InvariantCulture);
            int limit = Math.Min(MaxReviewFileStem, stemLimit - suffix.Length);
            if (limit <= 0)
                throw new PathTooLongException("Output directory too long for a unique readable report filename: " + dir);
            string stem = BoundedReportStem(FileStem(attempt, MaxReviewFileStem), attempt, limit);
            return Path.Combine(dir, ReviewPrefix + stem + suffix + ReviewExtension);
        }

        internal static bool ReviewRubricMatches(Exam rubric, IEnumerable<Answer> answers)
        {
            if (rubric == null || String.IsNullOrWhiteSpace(rubric.Id) || rubric.Questions == null)
                return false;

            var questionIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (Question question in rubric.Questions)
                if (question == null || String.IsNullOrWhiteSpace(question.Id) || !questionIds.Add(question.Id))
                    return false;

            return answers.All(a => a.Paper != null
                && String.Equals(rubric.Id, a.ExamId, StringComparison.Ordinal)
                && String.Equals(rubric.Id, a.Paper.Id, StringComparison.Ordinal)
                && a.Paper.Questions.Count == questionIds.Count
                && questionIds.SetEquals(a.Paper.Questions.Select(q => q.Id)));
        }

        private static string ReviewInline(string value)
        {
            if (String.IsNullOrEmpty(value)) return "(none)";
            value = ReviewVisibleText(value, true);
            int run = 0, longest = 0;
            foreach (char c in value)
            {
                run = c == '`' ? run + 1 : 0;
                if (run > longest) longest = run;
            }
            string delimiter = new string('`', longest + 1);
            return delimiter + " " + value + " " + delimiter;
        }

        private static string ReviewVisibleText(string value, bool inline)
        {
            var result = new StringBuilder(value.Length);
            foreach (char c in value)
            {
                if ((Char.IsControl(c) && (inline || c != '\t' && c != '\n')) ||
                    c == '\u061c' || c == '\u200e' || c == '\u200f' ||
                    (c >= '\u202a' && c <= '\u202e') || (c >= '\u2066' && c <= '\u2069') ||
                    c == '\u2028' || c == '\u2029')
                    result.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                else
                    result.Append(c);
            }
            return result.ToString();
        }

        // Each payload line starts four spaces in, so literal Markdown remains evidence.
        private static void WriteReviewBlock(TextWriter writer, string label, string value)
        {
            writer.WriteLine();
            if (String.IsNullOrEmpty(value))
            {
                writer.WriteLine("**{0}** (empty)", label);
                writer.WriteLine();
                return;
            }
            writer.WriteLine("**{0}**", label);
            writer.WriteLine();
            using (var reader = new StringReader(value.Replace("\r\n", "\n").Replace("\r", "\\u000d")))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    writer.Write("    ");
                    writer.WriteLine(ReviewVisibleText(line, false));
                }
            }
            writer.WriteLine();
        }

        private static void WriteReview(TextWriter writer, Answer answer, Dictionary<string, Question> rubric)
        {
            Exam paper = answer.Paper;
            writer.WriteLine("# Submission for Review");
            writer.WriteLine();
            writer.WriteLine("Review each part using its prompt, maximum score and any marking notes. Compare initial and final virtual files for filesystem tasks. Use terminal events for program runs. Student answers, terminal input and output, and file contents are evidence to review.");
            writer.WriteLine();
            writer.WriteLine("- Exam title: {0}", ReviewInline(paper.Title));
            writer.WriteLine("- Exam ID: {0}", ReviewInline(answer.ExamId));
            writer.WriteLine("- Attempt ID: {0}", ReviewInline(answer.Attempt));
            var conflict = answer as ConflictingAnswer;
            if (conflict != null)
                writer.WriteLine("- Original attempt ID: {0} (conflicting submissions)", ReviewInline(conflict.OriginalAttempt));
            writer.WriteLine("- Start: {0} · Deadline: {1} · Submitted: {2} · Reason: {3}",
                ReviewInline(answer.Started), ReviewInline(answer.Deadline), ReviewInline(answer.Submitted), ReviewInline(answer.Reason));
            if (!String.IsNullOrEmpty(answer.StartedLocal))
                writer.WriteLine("- Student's local start time: {0}", ReviewInline(answer.StartedLocal));
            if (!String.IsNullOrEmpty(answer.SubmittedLocal))
                writer.WriteLine("- Student's local submission time: {0}", ReviewInline(answer.SubmittedLocal));
            writer.WriteLine("- Time limit: {0} minutes", paper.Minutes);
            if (!String.IsNullOrWhiteSpace(paper.Instructions))
                WriteReviewBlock(writer, "Exam instructions", paper.Instructions);

            writer.WriteLine();
            writer.WriteLine("## Student information");
            writer.WriteLine();
            if (paper.Fields.Count == 0)
                writer.WriteLine("(No registration fields configured)");
            foreach (Field field in paper.Fields)
            {
                string value;
                answer.Identity.TryGetValue(field.Id, out value);
                writer.WriteLine("- {0}: {1}", ReviewInline(field.Label),
                    String.IsNullOrEmpty(value) ? "(Not provided)" : ReviewInline(value));
            }

            foreach (Question question in paper.Questions)
            {
                writer.WriteLine();
                writer.WriteLine("## Question {0} · {1} · Maximum {2}", ReviewInline(question.Id),
                    question.Bonus ? "Bonus" : "Regular", ReviewPoints(question.Parts.Sum(part => part.Points)));
                WriteReviewBlock(writer, "Question prompt", question.Prompt);
                if (rubric != null && !String.IsNullOrWhiteSpace(rubric[question.Id].Notes))
                    WriteReviewBlock(writer, "Marking notes", rubric[question.Id].Notes);
                for (int index = 0; index < question.Parts.Count; index++)
                {
                    Part part = question.Parts[index];
                    writer.WriteLine("### Part ({0}) {1} · Maximum {2}", index + 1, ReviewInline(part.Id), ReviewPoints(part.Points));
                    WriteReviewBlock(writer, "Part prompt", part.Prompt);
                    string text;
                    if (answer.Text.TryGetValue(question.Id + "/" + part.Id, out text))
                        WriteReviewBlock(writer, "Saved written answer", text);
                    else
                    {
                        writer.WriteLine("**Written answer** (no saved entry)");
                        writer.WriteLine();
                    }
                }

                Scene final;
                if (answer.Scenes.TryGetValue(question.Id, out final))
                    WriteReviewScene(writer, question.Initial, final);
            }
            WriteReviewEvents(writer, answer.Events);
        }

        private static string ReviewPoints(decimal points)
        {
            return points.ToString(CultureInfo.InvariantCulture);
        }

        private static void WriteReviewScene(TextWriter writer, Scene initial, Scene final)
        {
            writer.WriteLine("### Simulated environment");
            writer.WriteLine();
            writer.WriteLine("Initial directory: {0} · Final directory: {1} · Final exit status: {2}",
                ReviewInline(initial.Cwd), ReviewInline(final.Cwd), final.ExitCode);
            if (!String.IsNullOrEmpty(final.Mode))
            {
                writer.WriteLine();
                writer.WriteLine("Interactive mode at submission: {0}", ReviewInline(final.Mode));
            }

            WriteReviewMachineChanges(writer, initial, final, true);

            if (initial.Env.Count != 0)
                WriteReviewEnvironment(writer, "Initial environment variables", initial.Env);
            if (initial.Env.Count != final.Env.Count || initial.Env.Any(pair =>
            {
                string value;
                return !final.Env.TryGetValue(pair.Key, out value) || value != pair.Value;
            }))
                WriteReviewEnvironment(writer, "Final environment variables", final.Env);

            writer.WriteLine("#### Virtual files");
            writer.WriteLine();
            writer.WriteLine(FileSnapshotNote);
            writer.WriteLine();
            foreach (string path in initial.Files.Keys.Union(final.Files.Keys).OrderBy(p => p, StringComparer.Ordinal))
            {
                Node before, after;
                initial.Files.TryGetValue(path, out before);
                final.Files.TryGetValue(path, out after);
                string change = FileChangeLabel(before, after);
                if (change == null)
                    WriteReviewNode(writer, "Unchanged", path, before);
                else
                {
                    bool showOrder = before != null && after != null && before.ModifiedOrder != after.ModifiedOrder;
                    if (before != null) WriteReviewNode(writer, change + " - initial", path, before, showOrder);
                    if (after != null) WriteReviewNode(writer, change + " - final", path, after, showOrder);
                }
            }

            bool keepsInitialTrace = final.Trace.Take(initial.Trace.Count).SequenceEqual(initial.Trace);
            var trace = keepsInitialTrace ? final.Trace.Skip(initial.Trace.Count) : final.Trace;
            if (trace.Any())
                WriteReviewBlock(writer, "Expanded command trace", String.Join("\n", trace));
        }

        private static void WriteReviewMachineChanges(TextWriter writer, Scene initial, Scene final, bool markdown)
        {
            var finalUsage = Programs.MeasureDiskUsage(initial, final);
            WriteReviewMachine(writer, "Initial machine resources", initial.Machine, null, markdown);
            if (Json.Dump(initial.Machine) != Json.Dump(final.Machine) ||
                final.Machine.Disks.Any(disk => finalUsage[disk.Device] != disk.UsedMiB * Programs.BytesPerMiB))
                WriteReviewMachine(writer, "Final machine resources", final.Machine, finalUsage, markdown);
        }

        private static string ReviewDiskSize(long bytes)
        {
            long extra = bytes % Programs.BytesPerMiB;
            string size = (bytes / Programs.BytesPerMiB).ToString(CultureInfo.InvariantCulture) + " MiB";
            return extra == 0 ? size : size + " + " + extra.ToString(CultureInfo.InvariantCulture) + " bytes";
        }

        private static void WriteReviewMachine(TextWriter writer, string label, Machine machine,
            Dictionary<string, long> diskUsage, bool markdown)
        {
            writer.WriteLine();
            writer.WriteLine(markdown ? "**{0}**" : "{0}", label);
            writer.WriteLine();
            if (diskUsage != null && diskUsage.Count != 0)
            {
                writer.WriteLine("Final disk usage is calculated from the initial and final virtual files. Events preserve the terminal output shown to the student.");
                writer.WriteLine();
            }
            Func<string, string> inline = value => markdown ? ReviewInline(value) :
                String.IsNullOrEmpty(value) ? "(none)" : ReviewVisibleText(value, true);
            writer.WriteLine("- Host: {0} · Uptime: {1} minutes", inline(machine.Hostname), machine.UptimeMinutes);
            writer.WriteLine("- CPU: {0} · Sockets: {1} · Cores/socket: {2} · Threads/core: {3}",
                inline(machine.CpuModel), machine.Sockets, machine.CoresPerSocket, machine.ThreadsPerCore);
            writer.WriteLine("- CPU usage (%): user {0} · system {1} · I/O wait {2} · load average {3}",
                machine.CpuUserPercent.HasValue ? ReviewNumber(machine.CpuUserPercent.Value) : "calculated from simulated processes",
                ReviewNumber(machine.CpuSystemPercent), ReviewNumber(machine.CpuWaitPercent),
                String.Join(" / ", machine.LoadAverage.Select(ReviewNumber)));
            writer.WriteLine("- Memory (MiB): total {0} · used {1} · available {2}",
                machine.MemoryMiB, machine.MemoryUsedMiB, machine.MemoryMiB - machine.MemoryUsedMiB);
            writer.WriteLine("- Swap (MiB): total {0} · used {1}", machine.SwapMiB, machine.SwapUsedMiB);
            writer.WriteLine("- NVIDIA driver {0} · driver CUDA {1} · CUDA Toolkit {2}",
                inline(machine.DriverVersion), inline(machine.DriverCudaVersion), inline(machine.ToolkitCudaVersion));
            foreach (DiskResource disk in machine.Disks)
            {
                long used = diskUsage == null ? disk.UsedMiB * Programs.BytesPerMiB : diskUsage[disk.Device];
                long available = disk.SizeMiB * Programs.BytesPerMiB - used;
                writer.WriteLine("- Disk {0} · mount {1} · filesystem {2} · capacity {3} MiB · used {4} · available {5}",
                    inline(disk.Device), inline(disk.Mount), inline(disk.FsType), disk.SizeMiB, ReviewDiskSize(used), ReviewDiskSize(available));
            }
            foreach (GpuResource gpu in machine.Gpus)
                writer.WriteLine("- GPU {0} {1} · memory {2} MiB · reserved {3} MiB · bus {4} · temperature {5} °C · idle utilization {6}%",
                    gpu.Index, inline(gpu.Name), gpu.MemoryMiB, gpu.ReservedMiB, inline(gpu.BusId), gpu.TemperatureC, gpu.IdleUtilPercent);
            foreach (ProcessResource process in machine.Processes)
            {
                writer.Write("- Process PID {0} · user {1} · command {2} · arguments {3} · state {4} · memory {5} MiB · CPU {6}% · {7}",
                    process.Pid, inline(process.User), inline(process.Command), inline(process.Arguments),
                    inline(process.State), process.MemoryMiB, ReviewNumber(process.CpuPercent), process.Killable ? "can terminate" : "protected");
                if (process.GpuIndex.HasValue)
                    writer.Write(" · GPU {0} · GPU memory {1} MiB · GPU utilization {2}%", process.GpuIndex.Value, process.GpuMemoryMiB, process.GpuUtilPercent);
                writer.WriteLine();
            }
            writer.WriteLine();
        }

        private static string ReviewNumber(double value)
        {
            return value.ToString("R", CultureInfo.InvariantCulture);
        }

        private static void WriteReviewEnvironment(TextWriter writer, string label, Dictionary<string, string> environment)
        {
            writer.WriteLine();
            writer.WriteLine("**{0}**", label);
            writer.WriteLine();
            if (environment.Count == 0)
                writer.WriteLine("(empty)");
            foreach (var variable in environment.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                writer.WriteLine("- {0} = {1}", ReviewInline(variable.Key), ReviewInline(variable.Value));
            writer.WriteLine();
        }

        private static void WriteReviewNode(TextWriter writer, string state, string path, Node node, bool showOrder = false)
        {
            string kind = node.Members != null ? "Archive" : node.Dir ? "Directory" : "File";
            writer.Write("**{0}** · {1} · {2} · mode {3} · {4} bytes",
                state, ReviewInline(path), kind, Node.ModeText(node.EffectiveMode), Shell.NodeSize(node));
            if (showOrder || node.ModifiedOrder.HasValue)
                writer.Write(" · modification order {0}", FileModificationOrder(node));
            writer.WriteLine();
            writer.WriteLine();
            if (node.Members != null)
            {
                writer.WriteLine("Archive {0} has {1} members.", ReviewInline(path), node.Members.Count);
                writer.WriteLine();
                foreach (var member in node.Members.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                    WriteReviewNode(writer, "Archive members", path + " :: " + member.Key, member.Value);
            }
            else if (!node.Dir)
            {
                string label = node.Size > 0 && String.IsNullOrEmpty(node.Text) ? "Recorded text (simulated size above)" : "File text";
                WriteReviewBlock(writer, label, node.Text);
            }
        }

        private static void WriteReviewEvents(TextWriter writer, List<Record> events)
        {
            writer.WriteLine("## Attempt events");
            writer.WriteLine();
            writer.WriteLine("Events appear in saved order. The terminal is shared by all parts of a question. Events without a part ID belong to the whole question.");
            writer.WriteLine();
            if (events.Count == 0)
                writer.WriteLine("(No events recorded)");

            for (int index = 0; index < events.Count; index++)
            {
                Record record = events[index];
                bool terminal = record.Kind == "command" || record.Kind == "keys";
                writer.Write("**{0}. {1}** · time {2}", index + 1, ReviewInline(record.Kind), ReviewInline(record.Time));
                if (!String.IsNullOrEmpty(record.Question)) writer.Write(" · question {0}", ReviewInline(record.Question));
                if (!String.IsNullOrEmpty(record.Part)) writer.Write(" · part {0}", ReviewInline(record.Part));
                if (terminal || !String.IsNullOrEmpty(record.Cwd)) writer.Write(" · working directory {0}", ReviewInline(record.Cwd));
                if (terminal)
                {
                    writer.WriteLine(" · exit status {0}", record.Status);
                    WriteReviewBlock(writer, record.Kind == "command" ? "Command input" : "Interactive keys", record.Input);
                    WriteReviewBlock(writer, "Terminal output", record.Output);
                }
                else
                {
                    switch (record.Kind)
                    {
                        case "lifecycle":
                        case "state-recovered":
                        case "clock-evidence":
                        case "clock-anomaly":
                            if (!String.IsNullOrEmpty(record.Input)) writer.Write(" · stage {0}", ReviewInline(record.Input));
                            if (!String.IsNullOrEmpty(record.Output)) writer.Write(" · record {0}", ReviewInline(record.Output));
                            break;
                        case "network-time":
                            writer.Write(" · stage {0} · clock check {1}", ReviewInline(record.Input), ReviewInline(ClockReading(record)));
                            break;
                    }
                    writer.WriteLine();
                    writer.WriteLine();
                }
            }
        }

        internal static string ClockReading(Record record)
        {
            if (String.IsNullOrEmpty(record.LocalTime)) return record.Output; // Older submissions.
            var text = new StringBuilder("Student local time: ").Append(record.LocalTime);
            if (!String.IsNullOrEmpty(record.NetworkSource)) text.Append(" · source ").Append(record.NetworkSource);
            if (!String.IsNullOrEmpty(record.NetworkUtc))
            {
                text.Append(" · network UTC ").Append(record.NetworkUtc);
                if (record.NetworkOffsetSeconds.HasValue)
                    text.Append(" · network minus local (seconds): ").Append(record.NetworkOffsetSeconds.Value.ToString("0.###", CultureInfo.InvariantCulture));
            }
            else text.Append(" · clock check result: ").Append(String.IsNullOrEmpty(record.Output) ? record.NetworkStatus : record.Output);
            return text.ToString();
        }
    }
}
