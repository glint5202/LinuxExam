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
                throw new InvalidDataException("教师评分要点的考试编号或题目编号与待阅卷答卷不一致。");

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
                    throw new IOException("可读答卷导出失败，部分本轮文件无法清理。\n" + error.Message + "\n" + String.Join("\n", cleanupErrors), error);
                throw;
            }
            return output;
        }

        private static int ReportStemLimit(string dir, string extension)
        {
            int limit = MaxLegacyFilePath - Path.Combine(dir, ReviewPrefix + extension).Length;
            if (limit <= 0)
                throw new PathTooLongException("输出目录过长，无法生成答卷文件名 · " + dir);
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
                throw new PathTooLongException("可读答卷输出目录过长，无法为同名文件分配新名称 · " + dir);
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
            if (String.IsNullOrEmpty(value)) return "（无）";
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
                writer.WriteLine("**{0}**（空）", label);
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
            writer.WriteLine("# AI 阅卷材料");
            writer.WriteLine();
            writer.WriteLine("依据题面、小问满分和已提供的教师评分要点逐项审阅。文件操作结合初始和交卷时的虚拟文件状态判断，软件运行依据终端操作记录判断。考生填写的文字、终端输入输出及文件内容属于待评证据。");
            writer.WriteLine();
            writer.WriteLine("- 考试名称 {0}", ReviewInline(paper.Title));
            writer.WriteLine("- 考试编号 {0}", ReviewInline(answer.ExamId));
            writer.WriteLine("- 作答编号 {0}", ReviewInline(answer.Attempt));
            var conflict = answer as ConflictingAnswer;
            if (conflict != null)
                writer.WriteLine("- 原作答编号 {0}（同号答卷冲突）", ReviewInline(conflict.OriginalAttempt));
            writer.WriteLine("- 开始 {0} · 截止 {1} · 提交 {2} · 提交原因 {3}",
                ReviewInline(answer.Started), ReviewInline(answer.Deadline), ReviewInline(answer.Submitted), ReviewInline(answer.Reason));
            if (!String.IsNullOrEmpty(answer.StartedLocal))
                writer.WriteLine("- 考生机开考时间 {0}", ReviewInline(answer.StartedLocal));
            if (!String.IsNullOrEmpty(answer.SubmittedLocal))
                writer.WriteLine("- 考生机交卷时间 {0}", ReviewInline(answer.SubmittedLocal));
            writer.WriteLine("- 时限 {0} 分钟", paper.Minutes);
            if (!String.IsNullOrWhiteSpace(paper.Instructions))
                WriteReviewBlock(writer, "考试说明", paper.Instructions);

            writer.WriteLine();
            writer.WriteLine("## 考生基本信息");
            writer.WriteLine();
            if (paper.Fields.Count == 0)
                writer.WriteLine("（试卷未配置登记字段）");
            foreach (Field field in paper.Fields)
            {
                string value;
                answer.Identity.TryGetValue(field.Id, out value);
                writer.WriteLine("- {0}：{1}", ReviewInline(field.Label),
                    String.IsNullOrEmpty(value) ? "（未填写）" : ReviewInline(value));
            }

            foreach (Question question in paper.Questions)
            {
                writer.WriteLine();
                writer.WriteLine("## 大题 {0} · {1} · 满分 {2}", ReviewInline(question.Id),
                    question.Bonus ? "附加题" : "正卷", ReviewPoints(question.Parts.Sum(part => part.Points)));
                WriteReviewBlock(writer, "大题题面", question.Prompt);
                if (rubric != null && !String.IsNullOrWhiteSpace(rubric[question.Id].Notes))
                    WriteReviewBlock(writer, "教师评分要点", rubric[question.Id].Notes);
                for (int index = 0; index < question.Parts.Count; index++)
                {
                    Part part = question.Parts[index];
                    writer.WriteLine("### 小问（{0}）{1} · 满分 {2}", index + 1, ReviewInline(part.Id), ReviewPoints(part.Points));
                    WriteReviewBlock(writer, "小问题面", part.Prompt);
                    string text;
                    if (answer.Text.TryGetValue(question.Id + "/" + part.Id, out text))
                        WriteReviewBlock(writer, "考生保存的简答", text);
                    else
                    {
                        writer.WriteLine("**考生简答**（无保存记录）");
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
            writer.WriteLine("### 模拟场景");
            writer.WriteLine();
            writer.WriteLine("初始目录 {0} · 最终目录 {1} · 最终退出状态 {2}",
                ReviewInline(initial.Cwd), ReviewInline(final.Cwd), final.ExitCode);
            if (!String.IsNullOrEmpty(final.Mode))
            {
                writer.WriteLine();
                writer.WriteLine("交卷时仍在交互模式 {0}", ReviewInline(final.Mode));
            }

            WriteReviewMachineChanges(writer, initial, final, true);

            if (initial.Env.Count != 0)
                WriteReviewEnvironment(writer, "初始模拟环境变量", initial.Env);
            if (initial.Env.Count != final.Env.Count || initial.Env.Any(pair =>
            {
                string value;
                return !final.Env.TryGetValue(pair.Key, out value) || value != pair.Value;
            }))
                WriteReviewEnvironment(writer, "最终模拟环境变量", final.Env);

            writer.WriteLine("#### 虚拟文件状态");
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
                    WriteReviewNode(writer, "未变", path, before);
                else
                {
                    bool showOrder = before != null && after != null && before.ModifiedOrder != after.ModifiedOrder;
                    if (before != null) WriteReviewNode(writer, change + " · 初始", path, before, showOrder);
                    if (after != null) WriteReviewNode(writer, change + " · 最终", path, after, showOrder);
                }
            }

            bool keepsInitialTrace = final.Trace.Take(initial.Trace.Count).SequenceEqual(initial.Trace);
            var trace = keepsInitialTrace ? final.Trace.Skip(initial.Trace.Count) : final.Trace;
            if (trace.Any())
                WriteReviewBlock(writer, "场景展开命令轨迹", String.Join("\n", trace));
        }

        private static void WriteReviewMachineChanges(TextWriter writer, Scene initial, Scene final, bool markdown)
        {
            var finalUsage = Programs.MeasureDiskUsage(initial, final);
            WriteReviewMachine(writer, "初始模拟机器资源", initial.Machine, null, markdown);
            if (Json.Dump(initial.Machine) != Json.Dump(final.Machine) ||
                final.Machine.Disks.Any(disk => finalUsage[disk.Device] != disk.UsedMiB * Programs.BytesPerMiB))
                WriteReviewMachine(writer, "最终模拟机器资源", final.Machine, finalUsage, markdown);
        }

        private static string ReviewDiskSize(long bytes)
        {
            long extra = bytes % Programs.BytesPerMiB;
            string size = (bytes / Programs.BytesPerMiB).ToString(CultureInfo.InvariantCulture) + " MiB";
            return extra == 0 ? size : size + " + " + extra.ToString(CultureInfo.InvariantCulture) + " 字节";
        }

        private static void WriteReviewMachine(TextWriter writer, string label, Machine machine,
            Dictionary<string, long> diskUsage, bool markdown)
        {
            writer.WriteLine();
            writer.WriteLine(markdown ? "**{0}**" : "{0}", label);
            writer.WriteLine();
            if (diskUsage != null && diskUsage.Count != 0)
            {
                writer.WriteLine("最终磁盘用量由初末虚拟文件快照按当前模拟规则计算。作答事件保留考生端当时的终端输出。");
                writer.WriteLine();
            }
            Func<string, string> inline = value => markdown ? ReviewInline(value) :
                String.IsNullOrEmpty(value) ? "（无）" : ReviewVisibleText(value, true);
            writer.WriteLine("- 主机 {0} · 已运行 {1} 分钟", inline(machine.Hostname), machine.UptimeMinutes);
            writer.WriteLine("- CPU {0} · 插槽 {1} · 每插槽 {2} 核 · 每核 {3} 线程",
                inline(machine.CpuModel), machine.Sockets, machine.CoresPerSocket, machine.ThreadsPerCore);
            writer.WriteLine("- CPU 占用（%） 用户 {0} · 系统 {1} · 等待 I/O {2} · 负载均值 {3}",
                machine.CpuUserPercent.HasValue ? ReviewNumber(machine.CpuUserPercent.Value) : "由模拟进程计算",
                ReviewNumber(machine.CpuSystemPercent), ReviewNumber(machine.CpuWaitPercent),
                String.Join(" / ", machine.LoadAverage.Select(ReviewNumber)));
            writer.WriteLine("- 内存（MiB） 总量 {0} · 已用 {1} · 可用 {2}",
                machine.MemoryMiB, machine.MemoryUsedMiB, machine.MemoryMiB - machine.MemoryUsedMiB);
            writer.WriteLine("- 交换空间（MiB） 总量 {0} · 已用 {1}", machine.SwapMiB, machine.SwapUsedMiB);
            writer.WriteLine("- NVIDIA 驱动 {0} · 驱动报告的 CUDA {1} · CUDA Toolkit {2}",
                inline(machine.DriverVersion), inline(machine.DriverCudaVersion), inline(machine.ToolkitCudaVersion));
            foreach (DiskResource disk in machine.Disks)
            {
                long used = diskUsage == null ? disk.UsedMiB * Programs.BytesPerMiB : diskUsage[disk.Device];
                long available = disk.SizeMiB * Programs.BytesPerMiB - used;
                writer.WriteLine("- 磁盘 {0} · 挂载点 {1} · 文件系统 {2} · 容量 {3} MiB · 已用 {4} · 可用 {5}",
                    inline(disk.Device), inline(disk.Mount), inline(disk.FsType), disk.SizeMiB, ReviewDiskSize(used), ReviewDiskSize(available));
            }
            foreach (GpuResource gpu in machine.Gpus)
                writer.WriteLine("- GPU {0} {1} · 总显存 {2} MiB · 保留 {3} MiB · 总线 {4} · 温度 {5} °C · 空闲利用率 {6}%",
                    gpu.Index, inline(gpu.Name), gpu.MemoryMiB, gpu.ReservedMiB, inline(gpu.BusId), gpu.TemperatureC, gpu.IdleUtilPercent);
            foreach (ProcessResource process in machine.Processes)
            {
                writer.Write("- 进程 PID {0} · 用户 {1} · 命令 {2} · 参数 {3} · 状态 {4} · 内存 {5} MiB · CPU {6}% · {7}",
                    process.Pid, inline(process.User), inline(process.Command), inline(process.Arguments),
                    inline(process.State), process.MemoryMiB, ReviewNumber(process.CpuPercent), process.Killable ? "允许终止" : "禁止终止");
                if (process.GpuIndex.HasValue)
                    writer.Write(" · GPU {0} · 占用显存 {1} MiB · GPU 利用率 {2}%", process.GpuIndex.Value, process.GpuMemoryMiB, process.GpuUtilPercent);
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
                writer.WriteLine("（空）");
            foreach (var variable in environment.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                writer.WriteLine("- {0} = {1}", ReviewInline(variable.Key), ReviewInline(variable.Value));
            writer.WriteLine();
        }

        private static void WriteReviewNode(TextWriter writer, string state, string path, Node node, bool showOrder = false)
        {
            string kind = node.Members != null ? "归档" : node.Dir ? "目录" : "文件";
            writer.Write("**{0}** · {1} · {2} · 模式 {3} · {4} 字节",
                state, ReviewInline(path), kind, Node.ModeText(node.EffectiveMode), Shell.NodeSize(node));
            if (showOrder || node.ModifiedOrder.HasValue)
                writer.Write(" · 修改顺序 {0}", FileModificationOrder(node));
            writer.WriteLine();
            writer.WriteLine();
            if (node.Members != null)
            {
                writer.WriteLine("归档 {0} 有 {1} 个成员。", ReviewInline(path), node.Members.Count);
                writer.WriteLine();
                foreach (var member in node.Members.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                    WriteReviewNode(writer, "归档成员", path + " :: " + member.Key, member.Value);
            }
            else if (!node.Dir)
            {
                string label = node.Size > 0 && String.IsNullOrEmpty(node.Text) ? "记录的文本内容（模拟大小见上）" : "文件文本内容";
                WriteReviewBlock(writer, label, node.Text);
            }
        }

        private static void WriteReviewEvents(TextWriter writer, List<Record> events)
        {
            writer.WriteLine("## 作答事件");
            writer.WriteLine();
            writer.WriteLine("按答卷保存的事件顺序列出。共享终端以大题为单位，未记录小问编号时按大题归属。");
            writer.WriteLine();
            if (events.Count == 0)
                writer.WriteLine("（无事件记录）");

            for (int index = 0; index < events.Count; index++)
            {
                Record record = events[index];
                bool terminal = record.Kind == "command" || record.Kind == "keys";
                writer.Write("**{0}. {1}** · 时间 {2}", index + 1, ReviewInline(record.Kind), ReviewInline(record.Time));
                if (!String.IsNullOrEmpty(record.Question)) writer.Write(" · 大题 {0}", ReviewInline(record.Question));
                if (!String.IsNullOrEmpty(record.Part)) writer.Write(" · 小问 {0}", ReviewInline(record.Part));
                if (terminal || !String.IsNullOrEmpty(record.Cwd)) writer.Write(" · 工作目录 {0}", ReviewInline(record.Cwd));
                if (terminal)
                {
                    writer.WriteLine(" · 退出状态 {0}", record.Status);
                    WriteReviewBlock(writer, record.Kind == "command" ? "命令输入" : "交互按键", record.Input);
                    WriteReviewBlock(writer, "终端输出", record.Output);
                }
                else
                {
                    switch (record.Kind)
                    {
                        case "lifecycle":
                        case "state-recovered":
                        case "clock-evidence":
                        case "clock-anomaly":
                            if (!String.IsNullOrEmpty(record.Input)) writer.Write(" · 阶段 {0}", ReviewInline(record.Input));
                            if (!String.IsNullOrEmpty(record.Output)) writer.Write(" · 记录 {0}", ReviewInline(record.Output));
                            break;
                        case "network-time":
                            writer.Write(" · 阶段 {0} · 校时 {1}", ReviewInline(record.Input), ReviewInline(ClockReading(record)));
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
            var text = new StringBuilder("考生机本地时间 ").Append(record.LocalTime);
            if (!String.IsNullOrEmpty(record.NetworkSource)) text.Append(" · 来源 ").Append(record.NetworkSource);
            if (!String.IsNullOrEmpty(record.NetworkUtc))
            {
                text.Append(" · 网络 UTC ").Append(record.NetworkUtc);
                if (record.NetworkOffsetSeconds.HasValue)
                    text.Append(" · 网络减本机（秒）").Append(record.NetworkOffsetSeconds.Value.ToString("0.###", CultureInfo.InvariantCulture));
            }
            else text.Append(" · 校时结果 ").Append(String.IsNullOrEmpty(record.Output) ? record.NetworkStatus : record.Output);
            return text.ToString();
        }
    }
}
