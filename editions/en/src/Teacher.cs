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
using System.Diagnostics;
using System.Threading;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace LinuxExam
{
    public class Grade
    {
        public decimal? Score { get; set; }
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
                throw new ArgumentException("IDs must be 1 to 80 characters using ASCII letters, digits, periods, underscores or hyphens.");
        }

        static void Unique(IEnumerable<string> ids)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string id in ids)
            {
                Id(id);
                if (!seen.Add(id))
                    throw new ArgumentException("Duplicate ID: " + id);
            }
        }

        public static Scene CreateEffectiveScene(Exam exam, Question question)
        {
            return exam.CreateEffectiveScene(question);
        }

        internal static void ValidateGlobalFiles(Dictionary<string, Node> files)
        {
            if (files == null) throw new ArgumentException("Global files must map paths to files or directories.");
            ValidateFiles(files, "Global files", true);
        }

        internal static void ValidateGlobalEnv(Dictionary<string, string> env)
        {
            if (env == null || env.Any(pair => !Regex.IsMatch(pair.Key, @"\A[A-Za-z_][A-Za-z0-9_]*\z") || pair.Value == null))
                throw new ArgumentException("Check global environment variable names and values.");
        }

        private static void ValidateFiles(Dictionary<string, Node> files, string where, bool implicitRoot)
        {
            foreach (var kv in files)
            {
                string path = kv.Key;
                if (kv.Value == null || kv.Value.Size < 0 || !path.StartsWith("/", StringComparison.Ordinal) || path.Contains("\\") ||
                    path.Contains("//") || path.Split('/').Any(x => x == "." || x == "..") || (path.Length > 1 && path.EndsWith("/", StringComparison.Ordinal)))
                    throw new ArgumentException(where + ": invalid virtual path: " + path);
                if (path == "/")
                {
                    if (!kv.Value.Dir) throw new ArgumentException(where + ": root must be a directory.");
                    continue;
                }
                string parent = path.Substring(0, path.LastIndexOf('/'));
                if (parent == "" && implicitRoot) continue;
                if (parent == "") parent = "/";
                Node node;
                if (!files.TryGetValue(parent, out node) || node == null || !node.Dir)
                    throw new ArgumentException(where + ": missing parent directory: " + path);
            }
        }

        private static void ValidateInitialScene(Scene scene, Dictionary<string, Node> files, string where)
        {
            Node root, cwd;
            if (files == null || !files.TryGetValue("/", out root) || root == null || !root.Dir || scene.Cwd == null ||
                !files.TryGetValue(scene.Cwd, out cwd) || cwd == null || !cwd.Dir)
                throw new ArgumentException("Check the root and initial working directory: " + where);
            if (scene.Env == null) throw new ArgumentException("Missing environment variables: " + where);
            if (scene.Trace == null || scene.Editor == null)
                throw new ArgumentException("Missing initial Trace log or Editor state: " + where);
            ValidateFiles(files, where, false);
        }

        public static void Validate(Exam e)
        {
            if (e == null || e.Version != 1 || String.IsNullOrWhiteSpace(e.Title) || e.Minutes < 1 || e.Minutes > 10080)
                throw new ArgumentException("Check version, exam title and duration (1-10080 minutes).");
            if (e.Fields == null || e.Questions == null || e.Questions.Count == 0 || e.Fields.Count == 0 || e.Templates == null)
                throw new ArgumentException("Missing identity fields, questions or template list.");
            Unique(e.Fields.Select(f => f.Id));
            Unique(e.Questions.Select(q => q.Id));
            if (e.MachineOverrides == null) throw new ArgumentException("Machine override question IDs must form a list.");
            Unique(e.MachineOverrides);
            var questionIds = new HashSet<string>(e.Questions.Select(q => q.Id), StringComparer.OrdinalIgnoreCase);
            foreach (string id in e.MachineOverrides)
                if (!questionIds.Contains(id)) throw new ArgumentException("Machine override references unknown question: " + id);
            ValidateGlobalFiles(e.GlobalFiles);
            ValidateGlobalEnv(e.GlobalEnv);
            if (e.Fields.Any(f => String.IsNullOrWhiteSpace(f.Label)))
                throw new ArgumentException("Missing identity field label.");
            Secure.ValidateOpening(e);
            foreach (var q in e.Questions)
            {
                if (String.IsNullOrWhiteSpace(q.Prompt) || q.Initial == null || q.Parts == null || q.Parts.Count == 0)
                    throw new ArgumentException("Missing question content: " + q.Id);
                Unique(q.Parts.Select(p => p.Id));
                foreach (var p in q.Parts)
                    if (p.Points < 0 || String.IsNullOrWhiteSpace(p.Prompt))
                        throw new ArgumentException("Invalid part settings: " + q.Id + "/" + p.Id);
                ValidateInitialScene(q.Initial, e.EffectiveFiles(q), q.Id);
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

        private const string StudentInstructions = "Extract the entire student ZIP to a writable folder. Double-click check-environment.cmd to check Windows, .NET and required files. You can also check the environment on the sign-in screen and copy the report. Enter your details and the exam password to start. After submitting, send the .examanswer attachment to your teacher as instructed.";

        private static void IssuePaper(Exam exam, string password, string directory, string id, bool temporary)
        {
            Validate(exam);
            if (String.IsNullOrWhiteSpace(password) || password.Length < 10)
                throw new ArgumentException("The exam password must contain at least 10 characters, including a non-whitespace character.");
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
                if (!File.Exists(path)) throw new FileNotFoundException("Missing student distribution file", path);
            var staging = root + ".tmp";
            if (Directory.Exists(staging) || Directory.Exists(root)) throw new IOException("Publication directory already exists.");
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

        private static void WriteAtomicText(string path, Action<TextWriter> write, bool replaceExisting = true)
        {
            WriteAtomicFile(path, stream =>
            {
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false), 4096, true))
                    write(writer);
            }, replaceExisting);
        }

        private static void WriteAtomicFile(string path, Action<FileStream> write, bool replaceExisting)
        {
            path = Path.GetFullPath(path);
            string dir = Path.GetDirectoryName(path);
            Directory.CreateDirectory(dir);
            string temp;
            var temporary = CreateAtomicFile(dir, path, out temp);
            try
            {
                using (temporary)
                {
                    write(temporary);
                    temporary.Flush(true);
                }

                if (replaceExisting && File.Exists(path))
                    File.Replace(temp, path, null);
                else
                    File.Move(temp, path);
                temp = null;
            }
            finally
            {
                if (temp != null && File.Exists(temp))
                    File.Delete(temp);
            }
        }

        private const int MaxLegacyFilePath = 259;

        private static FileStream CreateAtomicFile(string dir, string destination, out string path)
        {
            int nameLimit = MaxLegacyFilePath - Path.Combine(dir, "x").Length + 1;
            for (int attempt = 0; attempt < 32; ++attempt)
            {
                string nonce = Guid.NewGuid().ToString("N");
                string name = ".linuxexam-" + nonce + ".tmp";
                if (nameLimit > 0 && name.Length > nameLimit)
                    name = nonce.Substring(0, Math.Min(nonce.Length, nameLimit));
                path = Path.Combine(dir, name);
                if (String.Equals(path, destination, StringComparison.OrdinalIgnoreCase)) continue;
                try { return File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.None); }
                catch (IOException ex)
                {
                    int error = ex.HResult & 0xffff;
                    if (error != 80 && error != 183) throw;
                }
            }
            throw new IOException("Cannot allocate temporary save path: " + destination);
        }

        public static Dictionary<string, Grade> LoadGrades(string path)
        {
            if (!File.Exists(path)) return new Dictionary<string, Grade>();
            return OpenGrades(path);
        }

        internal static Dictionary<string, Grade> OpenGrades(string path)
        {
            using (var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            using (var reader = new StreamReader(stream))
                return ParseGrades(reader.ReadToEnd());
        }

        private static Dictionary<string, Grade> ParseGrades(string raw)
        {
            var grades = Json.Parse<Dictionary<string, Grade>>(raw);
            if (grades == null || grades.Values.Any(grade => grade == null || grade.Score < 0 ||
                (!grade.Score.HasValue && String.IsNullOrWhiteSpace(grade.Comment))))
                throw new InvalidDataException("Invalid entry in the grading file.");
            return grades;
        }

        private static FileStream LockGrades(string path)
        {
            string lockPath = path + ".lock";
            string name = Path.GetFileName(path);
            // NTFS filenames can reach 255 characters even when their directory is short.
            if (name.Length > 255 - ".lock".Length)
            {
                using (var hash = SHA256.Create())
                {
                    var key = hash.ComputeHash(Encoding.UTF8.GetBytes(name.ToUpperInvariant()));
                    lockPath = Path.Combine(Path.GetDirectoryName(path),
                        ".linuxexam-grades-" + BitConverter.ToString(key).Replace("-", "") + ".lock");
                }
            }
            var timer = Stopwatch.StartNew();
            for (;;)
            {
                try { return OpenExclusiveFileLock(lockPath); }
                catch (IOException ex)
                {
                    int error = ex.HResult & 0xffff;
                    if (error != 32 && error != 33) throw;
                    if (timer.ElapsedMilliseconds >= 3000)
                        throw new IOException("Another operation is saving grades. Try again shortly: " + path, ex);
                    Thread.Sleep(25);
                }
            }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
        private static extern SafeFileHandle CreateFileW(string path, uint access, FileShare share, IntPtr security,
            FileMode creation, FileAttributes flags, IntPtr templateFile);

        internal static FileStream OpenExclusiveFileLock(string path)
        {
            if (path.Length <= MaxLegacyFilePath)
                return File.Open(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

            // Keep the same on-disk lock when using a longer directory spelling or a UNC path.
            string extended = path;
            if (!path.StartsWith(@"\\?\", StringComparison.Ordinal))
                extended = path.StartsWith(@"\\", StringComparison.Ordinal)
                    ? @"\\?\UNC\" + path.Substring(2) : @"\\?\" + path;
            const uint genericReadWrite = 0xc0000000;
            var handle = CreateFileW(extended, genericReadWrite, FileShare.None, IntPtr.Zero,
                FileMode.OpenOrCreate, FileAttributes.Normal, IntPtr.Zero);
            if (!handle.IsInvalid) return new FileStream(handle, FileAccess.ReadWrite);
            int error = Marshal.GetLastWin32Error();
            handle.Dispose();
            throw new IOException(new System.ComponentModel.Win32Exception(error).Message + " · " + path,
                unchecked((int)0x80070000) | error);
        }

        private static bool SameGrade(Grade left, Grade right)
        {
            if (left == null || right == null) return left == right;
            return left.Score == right.Score && (left.Comment ?? "") == (right.Comment ?? "");
        }

        internal static Dictionary<string, Grade> GradeUpdates(Dictionary<string, Grade> baseline, Dictionary<string, Grade> edited)
        {
            var updates = new Dictionary<string, Grade>(StringComparer.Ordinal);
            foreach (var key in baseline.Keys.Union(edited.Keys))
            {
                Grade before, after;
                baseline.TryGetValue(key, out before);
                edited.TryGetValue(key, out after);
                if (!SameGrade(before, after)) updates.Add(key, after);
            }
            return updates;
        }

        internal static Dictionary<string, Grade> MergeGrades(string path, Dictionary<string, Grade> baseline,
            Dictionary<string, Grade> updates, bool allowCreate, out int changed)
        {
            path = Path.GetFullPath(path);
            using (LockGrades(path))
            {
                bool exists = File.Exists(path);
                if (!exists && !allowCreate)
                    throw new FileNotFoundException("Grading file no longer exists: " + path, path);
                var current = exists ? OpenGrades(path) : new Dictionary<string, Grade>();
                var conflicts = new List<string>();
                changed = 0;
                foreach (var update in updates)
                {
                    Grade before, saved;
                    baseline.TryGetValue(update.Key, out before);
                    current.TryGetValue(update.Key, out saved);
                    if (SameGrade(saved, update.Value)) continue;
                    if (!SameGrade(saved, before))
                    {
                        conflicts.Add(update.Key);
                        continue;
                    }
                    if (update.Value == null) current.Remove(update.Key);
                    else current[update.Key] = update.Value;
                    changed++;
                }
                if (conflicts.Count > 0)
                    throw new IOException("Grading conflict. Another operation changed the following parts. You can save your edits to a new file.\n" + String.Join("\n", conflicts));
                if (changed > 0 || !exists)
                    WriteAtomicText(path, writer => writer.Write(Json.Dump(current)), exists);
                return current;
            }
        }

        private static void WriteNewGrades(string path, Action<FileStream> write)
        {
            path = Path.GetFullPath(path);
            if (File.Exists(path) || Directory.Exists(path))
                throw new IOException("The output grading file already exists. Choose a new file: " + path);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (LockGrades(path))
            {
                if (File.Exists(path) || Directory.Exists(path))
                    throw new IOException("The output grading file already exists. Choose a new file: " + path);
                WriteAtomicFile(path, write, false);
            }
        }

        internal static void SaveNewGrades(string path, Dictionary<string, Grade> grades)
        {
            var data = Encoding.UTF8.GetBytes(Json.Dump(grades));
            WriteNewGrades(path, stream => stream.Write(data, 0, data.Length));
        }

        internal static int SaveGradesCopy(string path, string source)
        {
            byte[] data;
            if (source == null) data = Encoding.UTF8.GetBytes("{}");
            else
            {
                using (var input = File.Open(source, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                using (var output = new MemoryStream())
                {
                    input.CopyTo(output);
                    data = output.ToArray();
                }
            }
            int count;
            using (var reader = new StreamReader(new MemoryStream(data)))
                count = ParseGrades(reader.ReadToEnd()).Count;
            WriteNewGrades(path, stream => stream.Write(data, 0, data.Length));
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
                throw new InvalidDataException("Score out of range: " + key);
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
            key = ExistingImportFile(key, "Teacher key");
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
                            result.Messages.Add("Skipped linked submission: " + Path.GetFileName(path));
                            continue;
                        }

                        using (var source = File.OpenRead(path))
                        {
                            if (source.Length > Secure.MaximumAnswerFileBytes)
                                throw new InvalidDataException("Submission file exceeds the size limit.");
                            string digest = Hex(hash.ComputeHash(source));
                            if (seen.Contains(digest))
                            {
                                result.Messages.Add("Identical attachment skipped: " + Path.GetFileName(path));
                                continue;
                            }

                            Answer answer = Secure.ReadAnswer(path, key);
                            var match = answer.Paper.Fields.Where(field => field.Match).Select(field => answer.Identity[field.Id]).ToArray();
                            if (match.Any(String.IsNullOrWhiteSpace))
                                result.Messages.Add("Incomplete duplicate-matching fields. Review manually: " + answer.Attempt);
                            else if (match.Length > 0 && !students.Add(answer.ExamId + ":" + Json.Dump(match)))
                                result.Messages.Add("Duplicate identity: " + answer.Attempt);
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
                result.Messages.Add("Conflicting contents for the same attempt ID. Assigned a separate review ID: " + group.Key);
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
                throw new FileNotFoundException(description + "File does not exist.", absolute);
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

        private static string ClaimReportFile(string attempt, HashSet<string> used, int stemLimit)
        {
            string stem = BoundedReportStem(FileStem(attempt, MaxReviewFileStem), attempt, stemLimit);
            if (used.Add(stem))
                return ReviewPrefix + stem + ".html";
            string digest;
            using (var hash = SHA256.Create())
            {
                digest = Hex(hash.ComputeHash(Encoding.UTF8.GetBytes(attempt ?? ""))).Substring(0, 24);
            }

            string prefix = FileStem(attempt, MaxReviewFileStem - 34) + "-" + digest;
            stem = BoundedReportStem(prefix, attempt, stemLimit);
            for (int number = 2; !used.Add(stem); number++)
            {
                string suffix = "-" + number.ToString(CultureInfo.InvariantCulture);
                if (stemLimit <= suffix.Length)
                    throw new PathTooLongException("Output path too long to allocate a unique report filename.");
                stem = BoundedReportStem(prefix, attempt, stemLimit - suffix.Length) + suffix;
            }
            return ReviewPrefix + stem + ".html";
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
            dir = Path.GetFullPath(dir);
            string destination = dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).ToUpperInvariant();
            using (var hash = SHA256.Create())
            using (var gate = new Mutex(false, @"Global\LinuxExam.GradingExport." + Hex(hash.ComputeHash(Encoding.UTF8.GetBytes(destination)))))
            {
                bool acquired = false;
                try
                {
                    try { acquired = gate.WaitOne(TimeSpan.FromSeconds(3)); }
                    catch (AbandonedMutexException) { acquired = true; }
                    if (!acquired) throw new IOException("Another export is using this directory. Retry later or set NewRun=true: " + dir);
                    ExportGradesToDirectory(answers, dir, grades);
                }
                finally
                {
                    if (acquired) gate.ReleaseMutex();
                }
            }
        }

        private static void ExportGradesToDirectory(List<Answer> answers, string dir, Dictionary<string, Grade> grades)
        {
            if (Directory.Exists(dir) && Directory.EnumerateFileSystemEntries(dir).Select(Path.GetFileName).Any(name =>
                String.Equals(name, "scores.csv", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(name, "evidence.json", StringComparison.OrdinalIgnoreCase) ||
                (name.StartsWith("review-", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".html", StringComparison.OrdinalIgnoreCase))))
                throw new IOException("Previous results or evidence exist here. Choose a new directory or set NewRun=true: " + dir);
            foreach (var answer in answers)
                foreach (var question in answer.Paper.Questions)
                    foreach (var part in question.Parts)
                        ReadGrade(grades, answer.Attempt, question, part);
            Directory.CreateDirectory(dir);
            var created = new List<string>();
            try { WriteGradeReports(answers, dir, grades, created); }
            catch (Exception error)
            {
                var cleanupErrors = new List<string>();
                foreach (string path in created)
                {
                    try { File.Delete(path); }
                    catch (IOException failure) { cleanupErrors.Add(failure.Message); }
                    catch (UnauthorizedAccessException failure) { cleanupErrors.Add(failure.Message); }
                }
                if (cleanupErrors.Count > 0)
                    throw new IOException("Export failed. Some files created by this export could not be removed.\n" + error.Message + "\n" + String.Join("\n", cleanupErrors), error);
                throw;
            }
        }

        private static void WriteGradeReport(string path, Action<TextWriter> write, List<string> created)
        {
            WriteAtomicText(path, write, false);
            created.Add(path);
        }

        private static void WriteGradeReports(List<Answer> answers, string dir, Dictionary<string, Grade> grades, List<string> created)
        {
            int stemLimit = ReportStemLimit(dir, ".html");
            var csv = new StringBuilder("\uFEFFExam,Attempt ID,Identity,Regular points awarded,Bonus points awarded,Graded parts,Total parts\r\n");
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in answers)
            {
                var paper = a.Paper;
                decimal main = 0, bonus = 0;
                int done = 0, total = 0;
                string identity = String.Join(" · ", paper.Fields.Where(x => x.Report && a.Identity.ContainsKey(x.Id)).Select(x => x.Label + " " + a.Identity[x.Id]));
                var html = new StringBuilder("<!doctype html><meta charset=utf-8><style>" +
                    "body{font:16px system-ui;max-width:980px;margin:3em auto;line-height:1.6}" +
                    "h1,h2,h3,p,pre{white-space:pre-wrap;overflow-wrap:anywhere}" +
                    "pre{background:#f3f6f8;padding:1em}h2{border-bottom:1px solid #bbb}</style><h1>" +
                    WebUtility.HtmlEncode(paper.Title) + "</h1><p>" + WebUtility.HtmlEncode(identity) + "</p>");
                html.Append("<p>Attempt ID: ").Append(WebUtility.HtmlEncode(a.Attempt)).Append("</p>");
                foreach (var q in paper.Questions)
                {
                    html.Append("<h2>" + WebUtility.HtmlEncode(q.Prompt) + "</h2>");
                    foreach (var p in q.Parts)
                    {
                        total++;
                        var grade = ReadGrade(grades, a.Attempt, q, p);
                        bool scored = grade != null && grade.Score.HasValue;
                        if (scored)
                        {
                            if (q.Bonus)
                                bonus += grade.Score.Value;
                            else
                                main += grade.Score.Value;
                            done++;
                        }

                        string t;
                        a.Text.TryGetValue(q.Id + "/" + p.Id, out t);
                        // HTML removes one leading newline immediately after a <pre> start tag.
                        html.Append("<h3>" + WebUtility.HtmlEncode(p.Prompt) + "</h3><pre><span>" + WebUtility.HtmlEncode(t ?? "") + "</span></pre><p>" +
                            (scored ? grade.Score.ToString() : "Pending") + " / " + p.Points + " " + WebUtility.HtmlEncode(grade == null ? "" : grade.Comment) + "</p>");
                    }

                    Scene end;
                    if (a.Scenes.TryGetValue(q.Id, out end))
                        html.Append("<details><summary>Machine resources, file changes and command history</summary><pre>" + WebUtility.HtmlEncode(Evidence(a, q.Id)) + "</pre></details>");
                }

                html.Append("<h2>Events and times</h2><pre>" + WebUtility.HtmlEncode(String.Join("\n", a.Events.Select(ev => Json.Dump(ev)))) + "</pre>");
                WriteGradeReport(Path.Combine(dir, ClaimReportFile(a.Attempt, used, stemLimit)), writer => writer.Write(html), created);
                csv.AppendLine(String.Join(",", new[] { paper.Title, a.Attempt, identity, main.ToString(CultureInfo.InvariantCulture),
                    bonus.ToString(CultureInfo.InvariantCulture), done.ToString(), total.ToString() }.Select(Csv)));
            }

            WriteGradeReport(Path.Combine(dir, "scores.csv"), writer => writer.Write(csv), created);
            WriteGradeReport(Path.Combine(dir, "evidence.json"), writer =>
            {
                writer.Write('[');
                for (int index = 0; index < answers.Count; index++)
                {
                    if (index > 0)
                        writer.Write(',');
                    writer.Write(Json.Dump(answers[index]));
                }

                writer.Write(']');
            }, created);
        }

        private static bool SameFile(Node left, Node right, bool includeOrder)
        {
            if (left == null || right == null) return left == right;
            if (left.Dir != right.Dir || left.Text != right.Text || left.Size != right.Size ||
                left.EffectiveMode != right.EffectiveMode || (includeOrder && left.ModifiedOrder != right.ModifiedOrder)) return false;
            if (left.Members == null || right.Members == null) return left.Members == right.Members;
            return left.Members.Count == right.Members.Count && left.Members.All(entry =>
            {
                Node other;
                return right.Members.TryGetValue(entry.Key, out other) && SameFile(entry.Value, other, includeOrder);
            });
        }

        private const string OrderChangeLabel = "Modification order updated";
        private const string FileSnapshotNote = "Files are compared using initial and final snapshots. Modification order is relative to this environment. See the events for the actual operations.";

        private static string FileChangeLabel(Node before, Node after)
        {
            if (SameFile(before, after, true)) return null;
            if (before == null) return "Added";
            if (after == null) return "Deleted";
            return SameFile(before, after, false) ? OrderChangeLabel : "Modified";
        }

        private static string FileModificationOrder(Node node)
        {
            return node.ModifiedOrder.HasValue ? node.ModifiedOrder.Value.ToString(CultureInfo.InvariantCulture) : "Not recorded";
        }

        public static string Evidence(Answer a, string qid)
        {
            var q = a.Paper.Questions.First(x => x.Id == qid);
            Scene s;
            if (!a.Scenes.TryGetValue(qid, out s))
                return "";
            var b = new StringBuilder();
            using (var writer = new StringWriter(b, CultureInfo.InvariantCulture))
                WriteReviewMachineChanges(writer, q.Initial, s, false);
            b.AppendLine(FileSnapshotNote);
            foreach (string path in q.Initial.Files.Keys.Union(s.Files.Keys).OrderBy(x => x, StringComparer.Ordinal))
            {
                Node before, after;
                q.Initial.Files.TryGetValue(path, out before);
                s.Files.TryGetValue(path, out after);
                string change = FileChangeLabel(before, after);
                if (change == null) continue;
                b.Append(change).Append(' ').Append(path);
                if (before != null && after != null && before.ModifiedOrder != after.ModifiedOrder)
                    b.Append(" - modification order ").Append(FileModificationOrder(before)).Append(" → ").Append(FileModificationOrder(after));
                if (change == OrderChangeLabel && before.Members != null)
                    b.Append(" - initial ").Append(Json.Dump(before)).Append(" - final");
                b.Append(' ').AppendLine(Json.Dump(after));
            }

            b.AppendLine("Final location: " + s.Cwd);
            foreach (var ev in a.Events.Where(x => x.Question == qid))
                b.AppendLine(Json.Dump(ev));
            foreach (var t in s.Trace)
                b.AppendLine(t);
            return b.ToString();
        }
    }
}
