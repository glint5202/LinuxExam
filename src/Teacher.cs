using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Net;

namespace LinuxExam
{
    public class Grade
    {
        public decimal Score { get; set; }
        public string Comment { get; set; }
    }

    public class ImportResult
    {
        public List<Answer> Answers = new List<Answer>();
        public List<string> Messages = new List<string>();
    }

    public sealed class ConflictingAnswer : Answer
    {
        public string OriginalAttempt { get; private set; }

        internal ConflictingAnswer(Answer answer, string reviewId)
        {
            OriginalAttempt = answer.Attempt;
            Attempt = reviewId;
            Version = answer.Version;
            ExamId = answer.ExamId;
            Identity = answer.Identity;
            Started = answer.Started;
            StartedLocal = answer.StartedLocal;
            SubmittedLocal = answer.SubmittedLocal;
            Deadline = answer.Deadline;
            Submitted = answer.Submitted;
            Reason = answer.Reason;
            Current = answer.Current;
            Scenes = answer.Scenes;
            Text = answer.Text;
            Events = answer.Events;
            Paper = answer.Paper;
        }
    }

    public static partial class Teacher
    {
        private const int MaxReviewFileStem = 96;
        public static Exam Demo(string baseDir)
        {
            return Json.Load<Exam>(Path.Combine(baseDir, "examples", "demo.json"));
        }

        static void Id(string s)
        {
            if (s == null || !Regex.IsMatch(s, @"\A[A-Za-z0-9_][A-Za-z0-9_.-]{0,79}\z"))
                throw new ArgumentException("标识应为 1 至 80 个英文字母、数字、点、下划线或连字符。");
        }

        static void Unique(IEnumerable<string> ids)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string id in ids)
            {
                Id(id);
                if (!seen.Add(id))
                    throw new ArgumentException("标识重复 " + id);
            }
        }

        public static Scene CreateEffectiveScene(Exam exam, Question question)
        {
            return exam.CreateEffectiveScene(question);
        }

        internal static void ValidateGlobalFiles(Dictionary<string, Node> files)
        {
            if (files == null) throw new ArgumentException("全局预置文件应为路径到文件或目录的映射。");
            ValidateFiles(files, "全局预置文件", true);
        }

        internal static void ValidateGlobalEnv(Dictionary<string, string> env)
        {
            if (env == null || env.Any(pair => !Regex.IsMatch(pair.Key, @"\A[A-Za-z_][A-Za-z0-9_]*\z") || pair.Value == null))
                throw new ArgumentException("请检查全局环境变量的名称和取值。");
        }

        private static void ValidateFiles(Dictionary<string, Node> files, string where, bool implicitRoot)
        {
            foreach (var kv in files)
            {
                string path = kv.Key;
                if (kv.Value == null || kv.Value.Size < 0 || !path.StartsWith("/", StringComparison.Ordinal) || path.Contains("\\") ||
                    path.Contains("//") || path.Split('/').Any(x => x == "." || x == "..") || (path.Length > 1 && path.EndsWith("/", StringComparison.Ordinal)))
                    throw new ArgumentException(where + "：无效虚拟路径 " + path);
                if (path == "/")
                {
                    if (!kv.Value.Dir) throw new ArgumentException(where + "：根路径必须为目录。");
                    continue;
                }
                string parent = path.Substring(0, path.LastIndexOf('/'));
                if (parent == "" && implicitRoot) continue;
                if (parent == "") parent = "/";
                Node node;
                if (!files.TryGetValue(parent, out node) || node == null || !node.Dir)
                    throw new ArgumentException(where + "：缺少父目录 " + path);
            }
        }

        public static void Validate(Exam e)
        {
            if (e == null || e.Version != 1 || String.IsNullOrWhiteSpace(e.Title) || e.Minutes < 1 || e.Minutes > 10080)
                throw new ArgumentException("请检查版本、考试名称及分钟数（1–10080）。");
            if (e.Fields == null || e.Questions == null || e.Questions.Count == 0 || e.Fields.Count == 0 || e.Templates == null)
                throw new ArgumentException("缺少身份字段、题目或模板列表。");
            Unique(e.Fields.Select(f => f.Id));
            Unique(e.Questions.Select(q => q.Id));
            if (e.MachineOverrides == null) throw new ArgumentException("机器覆盖题号应为列表。");
            Unique(e.MachineOverrides);
            var questionIds = new HashSet<string>(e.Questions.Select(q => q.Id), StringComparer.OrdinalIgnoreCase);
            foreach (string id in e.MachineOverrides)
                if (!questionIds.Contains(id)) throw new ArgumentException("机器覆盖设置引用了不存在的大题 " + id);
            ValidateGlobalFiles(e.GlobalFiles);
            ValidateGlobalEnv(e.GlobalEnv);
            if (e.Fields.Any(f => String.IsNullOrWhiteSpace(f.Label)))
                throw new ArgumentException("身份字段缺少名称。");
            foreach (var q in e.Questions)
            {
                if (String.IsNullOrWhiteSpace(q.Prompt) || q.Initial == null || q.Parts == null || q.Parts.Count == 0)
                    throw new ArgumentException("大题缺少内容 " + q.Id);
                Unique(q.Parts.Select(p => p.Id));
                foreach (var p in q.Parts)
                    if (p.Points < 0 || String.IsNullOrWhiteSpace(p.Prompt))
                        throw new ArgumentException("小问设置无效 " + q.Id + "/" + p.Id);
                var sc = q.Initial;
                var files = e.EffectiveFiles(q);
                Node root, cwd;
                if (files == null || !files.TryGetValue("/", out root) || root == null || !root.Dir || sc.Cwd == null ||
                    !files.TryGetValue(sc.Cwd, out cwd) || cwd == null || !cwd.Dir)
                    throw new ArgumentException("检查根目录及初始工作目录 " + q.Id);
                if (sc.Env == null) throw new ArgumentException("缺少环境变量映射 " + q.Id);
                ValidateFiles(files, q.Id, false);
            }

            Programs.Validate(e);
        }

        public static string BaseDir
        {
            get
            {
                return AppDomain.CurrentDomain.BaseDirectory;
            }
        }

        internal static string GeneratePassword()
        {
            var bytes = new byte[18];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
            return Convert.ToBase64String(bytes).Replace('+', '-').Replace('/', '_');
        }

        private const string StudentInstructions = "请先将学生端完整解压到可写目录。双击 check-environment.cmd 检查 Windows、.NET 和文件；能打开 student.exe 时，也可以在登录页做环境检测并复制报告。确认后填写身份和开考口令。交卷后按界面提示，将 .examanswer 附件发送给教师。";

        private static void IssuePaper(Exam exam, string password, string directory, string id, bool temporary)
        {
            Validate(exam);
            if (String.IsNullOrWhiteSpace(password) || password.Length < 10)
                throw new ArgumentException("开考密钥至少 10 个字符，且须包含非空白字符。");
            var paper = exam.HasGlobalSettings ? exam.MaterializeScenes() : Json.Clone(exam);
            paper.Id = id;
            foreach (var question in paper.Questions) question.Notes = null;
            Secure.Publish(paper, password, directory, temporary);
            var privateSource = Json.Clone(exam);
            privateSource.Id = id;
            AtomicText(Path.Combine(directory, "teacher-source.json"), Json.Dump(privateSource));
        }

        private static IEnumerable<string> StudentAssets(bool temporary)
        {
            var binaries = Path.Combine(BaseDir, "templates");
            if (!File.Exists(Path.Combine(binaries, "student.exe"))) binaries = BaseDir;
            yield return Path.Combine(binaries, "student.exe");
            yield return Path.Combine(binaries, "student.exe.config");
            yield return Path.Combine(binaries, "check-environment.cmd");
            if (temporary) yield return Path.Combine(binaries, "student-cli.exe");
            foreach (var notice in new[] { "LICENSE", "THIRD-PARTY-NOTICES.md" })
                yield return Path.Combine(BaseDir, notice);
        }

        public static string Publish(Exam exam, string password, string outDir)
        {
            var id = Guid.NewGuid().ToString("N");
            var root = Path.Combine(Path.GetFullPath(outDir), "formal-" + id);
            var assets = StudentAssets(false).ToArray();
            foreach (var path in assets)
                if (!File.Exists(path)) throw new FileNotFoundException("缺少学生发行文件", path);
            var staging = root + ".tmp";
            if (Directory.Exists(staging) || Directory.Exists(root)) throw new IOException("发布目录已存在。");
            try
            {
                IssuePaper(exam, password, staging, id, false);
                using (var archive = ZipFile.Open(Path.Combine(staging, "student.zip"), ZipArchiveMode.Create))
                {
                    foreach (var file in assets) archive.CreateEntryFromFile(file, Path.GetFileName(file));
                    archive.CreateEntryFromFile(Path.Combine(staging, "exam.package"), "exam.package");
                    using (var writer = new StreamWriter(archive.CreateEntry("README.txt").Open(), new UTF8Encoding(true)))
                        writer.WriteLine(StudentInstructions);
                }
                Directory.Move(staging, root);
                return Path.Combine(root, "student.zip");
            }
            finally { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
        }

        internal static void PublishTemporary(Exam exam, string password, string directory, string studentDirectory)
        {
            IssuePaper(exam, password, directory, Guid.NewGuid().ToString("N"), true);
            Directory.CreateDirectory(studentDirectory);
            File.Move(Path.Combine(directory, "exam.package"), Path.Combine(studentDirectory, "exam.package"));
            foreach (var path in StudentAssets(true))
                File.Copy(path, Path.Combine(studentDirectory, Path.GetFileName(path)));
            File.WriteAllText(Path.Combine(studentDirectory, "README.txt"), StudentInstructions + Environment.NewLine, new UTF8Encoding(true));
        }

        public static void AtomicText(string path, string text)
        {
            WriteAtomicText(path, writer => writer.Write(text));
        }

        private static void WriteAtomicText(string path, Action<TextWriter> write)
        {
            WriteAtomicFile(path, stream =>
            {
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false), 4096, true))
                    write(writer);
            }, true);
        }

        private static void WriteAtomicFile(string path, Action<FileStream> write, bool replaceExisting)
        {
            path = Path.GetFullPath(path);
            string dir = Path.GetDirectoryName(path);
            Directory.CreateDirectory(dir);
            string temp = Path.Combine(dir, ".linuxexam-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    write(stream);
                    stream.Flush(true);
                }

                if (replaceExisting && File.Exists(path))
                    File.Replace(temp, path, null);
                else
                    File.Move(temp, path);
            }
            finally
            {
                if (File.Exists(temp))
                    File.Delete(temp);
            }
        }

        public static Dictionary<string, Grade> LoadGrades(string path)
        {
            if (!File.Exists(path)) return new Dictionary<string, Grade>();
            return OpenGrades(path);
        }

        internal static Dictionary<string, Grade> OpenGrades(string path)
        {
            return ParseGrades(File.ReadAllText(path));
        }

        private static Dictionary<string, Grade> ParseGrades(string raw)
        {
            var grades = Json.Parse<Dictionary<string, Grade>>(raw);
            if (grades == null || grades.Values.Any(grade => grade == null || grade.Score < 0))
                throw new InvalidDataException("人工评分文件含有无效分数。");
            return grades;
        }

        public static void SaveGrades(string path, Dictionary<string, Grade> grades)
        {
            AtomicText(path, Json.Dump(grades));
        }

        internal static int SaveGradesCopy(string path, string source)
        {
            byte[] data = source == null ? Encoding.UTF8.GetBytes("{}") : File.ReadAllBytes(source);
            int count;
            using (var reader = new StreamReader(new MemoryStream(data)))
                count = ParseGrades(reader.ReadToEnd()).Count;
            if (File.Exists(path) || Directory.Exists(path))
                throw new IOException("评分进度输出路径已存在，请选择新的 Out。");
            WriteAtomicFile(path, stream => stream.Write(data, 0, data.Length), false);
            return count;
        }

        internal static string GradeKey(string attempt, string question, string part)
        {
            return attempt + "/" + question + "/" + part;
        }

        internal static Grade ReadGrade(Dictionary<string, Grade> grades, string attempt, Question question, Part part)
        {
            var key = GradeKey(attempt, question.Id, part.Id);
            Grade grade;
            if (!grades.TryGetValue(key, out grade)) return null;
            if (grade == null || grade.Score < 0 || grade.Score > part.Points)
                throw new InvalidDataException("分数超出范围 " + key);
            return grade;
        }

        private sealed class ImportedAnswer
        {
            internal Answer Value;
            internal string Digest;
        }

        internal static string FindGradingKey(string directory)
        {
            var adjacent = Path.Combine(directory, "teacher.key");
            return File.Exists(adjacent) ? adjacent : null;
        }

        internal static string GradingRunDirectory(string parent)
        {
            return Path.Combine(parent, "LinuxExam-review-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) +
                "-" + Guid.NewGuid().ToString("N").Substring(0, 6));
        }

        public static ImportResult Import(string dir, string key)
        {
            dir = Path.GetFullPath(dir);
            key = ExistingImportFile(key, "教师密钥");
            var result = new ImportResult();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var students = new HashSet<string>(StringComparer.Ordinal);
            var staged = new List<ImportedAnswer>();
            using (var hash = SHA256.Create())
            {
                foreach (string path in EnumerateAnswers(dir).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ThenBy(p => p, StringComparer.Ordinal))
                {
                    try
                    {
                        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                        {
                            result.Messages.Add("跳过链接形式的答卷 · " + Path.GetFileName(path));
                            continue;
                        }

                        using (var source = File.OpenRead(path))
                        {
                            if (source.Length > Secure.MaximumAnswerFileBytes)
                                throw new InvalidDataException("答卷文件超出允许大小。");
                            string digest = Hex(hash.ComputeHash(source));
                            if (seen.Contains(digest))
                            {
                                result.Messages.Add("相同附件已去重 · " + Path.GetFileName(path));
                                continue;
                            }

                            Answer answer = Secure.ReadAnswer(path, key);
                            var match = answer.Paper.Fields.Where(field => field.Match).Select(field => answer.Identity[field.Id]).ToArray();
                            if (match.Any(String.IsNullOrWhiteSpace))
                                result.Messages.Add("重复答卷判定依据未填全，需人工核对 · " + answer.Attempt);
                            else if (match.Length > 0 && !students.Add(answer.ExamId + ":" + Json.Dump(match)))
                                result.Messages.Add("重复身份 · " + answer.Attempt);
                            seen.Add(digest);
                            staged.Add(new ImportedAnswer { Value = answer, Digest = digest });
                        }
                    }
                    catch (ArgumentException ex)
                    {
                        result.Messages.Add(Path.GetFileName(path) + " · " + ex.Message);
                    }
                    catch (InvalidOperationException ex)
                    {
                        result.Messages.Add(Path.GetFileName(path) + " · " + ex.Message);
                    }
                    catch (InvalidDataException ex)
                    {
                        result.Messages.Add(Path.GetFileName(path) + " · " + ex.Message);
                    }
                    catch (IOException ex)
                    {
                        result.Messages.Add(Path.GetFileName(path) + " · " + ex.Message);
                    }
                    catch (UnauthorizedAccessException ex)
                    {
                        result.Messages.Add(Path.GetFileName(path) + " · " + ex.Message);
                    }
                    catch (CryptographicException ex)
                    {
                        result.Messages.Add(Path.GetFileName(path) + " · " + ex.Message);
                    }
                    catch (FormatException ex)
                    {
                        result.Messages.Add(Path.GetFileName(path) + " · " + ex.Message);
                    }
                }
            }

            var conflicts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var group in staged.GroupBy(item => item.Value.Attempt, StringComparer.OrdinalIgnoreCase))
            {
                if (group.Count() < 2)
                    continue;
                conflicts.Add(group.Key);
                result.Messages.Add("同一作答编号对应不同内容，已分配独立复核编号 · " + group.Key);
            }

            foreach (var item in staged)
            {
                if (!conflicts.Contains(item.Value.Attempt))
                {
                    result.Answers.Add(item.Value);
                    continue;
                }

                string reviewId = FileStem(item.Value.Attempt, 36).ToLowerInvariant() + "-conflict-" + item.Digest;
                result.Answers.Add(new ConflictingAnswer(item.Value, reviewId));
            }

            return result;
        }

        private static string ExistingImportFile(string path, string description)
        {
            string absolute = Path.GetFullPath(path);
            if (!File.Exists(absolute))
                throw new FileNotFoundException(description + "文件不存在。", absolute);
            return absolute;
        }

        private static IEnumerable<string> EnumerateAnswers(string dir)
        {
            var pending = new Stack<string>();
            pending.Push(dir);
            while (pending.Count > 0)
            {
                string current = pending.Pop();
                foreach (string file in Directory.EnumerateFiles(current, "*.examanswer"))
                    if (String.Equals(Path.GetExtension(file), ".examanswer", StringComparison.OrdinalIgnoreCase))
                        yield return file;
                foreach (string child in Directory.EnumerateDirectories(current))
                {
                    if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) == 0)
                        pending.Push(child);
                }
            }
        }

        private static string Hex(byte[] bytes)
        {
            return BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
        }

        private static string FileStem(string value, int maxLength)
        {
            value = value ?? "answer";
            return Regex.Replace(value.Substring(0, Math.Min(maxLength, value.Length)), "[^A-Za-z0-9_-]", "_");
        }

        private static string ClaimReportFile(string attempt, HashSet<string> used)
        {
            string stem = FileStem(attempt, MaxReviewFileStem);
            if (used.Add(stem))
                return "review-" + stem + ".html";
            string digest;
            using (var hash = SHA256.Create())
            {
                digest = Hex(hash.ComputeHash(Encoding.UTF8.GetBytes(attempt ?? ""))).Substring(0, 24);
            }

            string prefix = FileStem(attempt, MaxReviewFileStem - 34) + "-" + digest;
            stem = prefix;
            for (int number = 2; !used.Add(stem); number++)
                stem = prefix + "-" + number.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return "review-" + stem + ".html";
        }

        static string Csv(string s)
        {
            s = s ?? "";
            if (s.Length > 0 && "=+-@\t\r\n".Contains(s[0]))
                s = "'" + s;
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        }

        public static void Export(List<Answer> answers, string dir, Dictionary<string, Grade> grades)
        {
            foreach (var answer in answers)
                foreach (var question in answer.Paper.Questions)
                    foreach (var part in question.Parts)
                        ReadGrade(grades, answer.Attempt, question, part);
            Directory.CreateDirectory(dir);
            var csv = new StringBuilder("\uFEFF考试,作答编号,身份,正卷已评分合计,附加已评分合计,已评小问,小问总数\r\n");
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in answers)
            {
                var paper = a.Paper;
                decimal main = 0, bonus = 0;
                int done = 0, total = 0;
                string identity = String.Join(" · ", paper.Fields.Where(x => x.Report && a.Identity.ContainsKey(x.Id)).Select(x => x.Label + " " + a.Identity[x.Id]));
                var html = new StringBuilder("<!doctype html><meta charset=utf-8><style>body{font:16px system-ui;max-width:980px;margin:3em auto;line-height:1.6}pre{white-space:pre-wrap;overflow-wrap:anywhere;background:#f3f6f8;padding:1em}h2{border-bottom:1px solid #bbb}</style><h1>" + WebUtility.HtmlEncode(paper.Title) + "</h1><p>" + WebUtility.HtmlEncode(identity) + "</p>");
                foreach (var q in paper.Questions)
                {
                    html.Append("<h2>" + WebUtility.HtmlEncode(q.Prompt) + "</h2>");
                    foreach (var p in q.Parts)
                    {
                        Grade g;
                        total++;
                        bool graded = grades.TryGetValue(GradeKey(a.Attempt, q.Id, p.Id), out g);
                        if (graded)
                        {
                            if (q.Bonus)
                                bonus += g.Score;
                            else
                                main += g.Score;
                            done++;
                        }

                        string t;
                        a.Text.TryGetValue(q.Id + "/" + p.Id, out t);
                        html.Append("<h3>" + WebUtility.HtmlEncode(p.Prompt) + "</h3><pre>" + WebUtility.HtmlEncode(t ?? "") + "</pre><p>" + (graded ? g.Score.ToString() : "待评") + " / " + p.Points + " " + WebUtility.HtmlEncode(graded ? g.Comment : "") + "</p>");
                    }

                    Scene end;
                    if (a.Scenes.TryGetValue(q.Id, out end))
                        html.Append("<details><summary>文件变化与命令记录</summary><pre>" + WebUtility.HtmlEncode(Evidence(a, q.Id)) + "</pre></details>");
                }

                html.Append("<h2>事件及时间记录</h2><pre>" + WebUtility.HtmlEncode(String.Join("\n", a.Events.Select(ev => Json.Dump(ev)))) + "</pre>");
                AtomicText(Path.Combine(dir, ClaimReportFile(a.Attempt, used)), html.ToString());
                csv.AppendLine(String.Join(",", new[] { paper.Title, a.Attempt, identity, main.ToString(), bonus.ToString(), done.ToString(), total.ToString() }.Select(Csv)));
            }

            AtomicText(Path.Combine(dir, "scores.csv"), csv.ToString());
            WriteAtomicText(Path.Combine(dir, "evidence.json"), writer =>
            {
                writer.Write('[');
                for (int index = 0; index < answers.Count; index++)
                {
                    if (index > 0)
                        writer.Write(',');
                    writer.Write(Json.Dump(answers[index]));
                }

                writer.Write(']');
            });
        }

        private static bool SameFile(Node left, Node right)
        {
            if (left == null || right == null) return left == right;
            if (left.Dir != right.Dir || left.Text != right.Text || left.Size != right.Size ||
                left.EffectiveMode != right.EffectiveMode) return false;
            if (left.Members == null || right.Members == null) return left.Members == right.Members;
            return left.Members.Count == right.Members.Count && left.Members.All(entry =>
            {
                Node other;
                return right.Members.TryGetValue(entry.Key, out other) && SameFile(entry.Value, other);
            });
        }

        public static string Evidence(Answer a, string qid)
        {
            var q = a.Paper.Questions.First(x => x.Id == qid);
            Scene s;
            if (!a.Scenes.TryGetValue(qid, out s))
                return "";
            var b = new StringBuilder();
            foreach (string path in q.Initial.Files.Keys.Union(s.Files.Keys).OrderBy(x => x, StringComparer.Ordinal))
            {
                Node before, after;
                q.Initial.Files.TryGetValue(path, out before);
                s.Files.TryGetValue(path, out after);
                if (!SameFile(before, after))
                    b.AppendLine((before == null ? "新增" : after == null ? "删除" : "修改") + " " + path + " " + Json.Dump(after));
            }

            b.AppendLine("最终位置 " + s.Cwd);
            foreach (var ev in a.Events.Where(x => x.Question == qid))
                b.AppendLine(Json.Dump(ev));
            foreach (var t in s.Trace)
                b.AppendLine(t);
            return b.ToString();
        }
    }
}
