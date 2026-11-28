using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace LinuxExam
{
    public static partial class Teacher
    {
        internal static void PrepareTemplateTrial(ProgramTemplate template, Scene scene, string questionId = "trial")
        {
            var exam = new Exam { Templates = new List<ProgramTemplate> { template } };
            var context = Json.Clone(scene);
            context.Templates = new List<ProgramTemplate>();
            ValidateInitialScene(context, context.Files, questionId);
            exam.Questions.Add(new Question { Id = questionId, Initial = context });
            Programs.Validate(exam);
            scene.Templates = new List<ProgramTemplate> { Json.Clone(template) };
        }

        internal static Scene PrepareQuestionTrial(Exam exam, Question question)
        {
            var scene = CreateEffectiveScene(exam, question);
            scene.Templates = Json.Clone(exam.Templates.Concat(scene.Templates).ToList());
            ValidateTrialScene(scene, question.Id);
            return scene;
        }

        internal static void ValidateTrialScene(Scene scene, string questionId)
        {
            // Test the effective scene before the draft's prompts and registration are complete.
            ValidateInitialScene(scene, scene.Files, questionId);
            var exam = new Exam { Questions = { new Question { Id = questionId, Initial = scene } } };
            Programs.Validate(exam);
        }

        internal static string PreviewRoot(string work = null) { return ManagedPreview.Root(work); }
    }

    internal static class TeacherPreviewCli
    {
        private const string TrialFormat = "LinuxExam trial 1";

        private sealed class TrialState
        {
            public string Format { get; set; }
            public string Source { get; set; }
            public string Context { get; set; }
            public Scene Scene { get; set; }
        }

        internal static object Run(string command, Request request)
        {
            switch (command)
            {
                case "trial":
                case "template-trial":
                    return Trial(command, request);
                case "preview-start":
                    return StartPreview(request);
                case "preview-list":
                    return new { previews = ManagedPreview.List(request.Work).Select(p => new { preview = p.Id, directory = p.Directory }).ToList() };
                case "preview-info":
                case "preview-run":
                case "preview-import":
                    return OpenPreview(command, request);
                case "preview-cleanup":
                    if (request.All)
                    {
                        if (request.Preview != null) throw new ArgumentException("Choose either All or Preview.");
                        var result = ManagedPreview.CleanupAll(request.Work);
                        return new { deleted = result.Deleted, skipped = result.Skipped.Select(item => new { id = item.Id, error = item.Error }).ToList() };
                    }
                    var id = ManagedPreview.ParseId(request.Preview);
                    return new { preview = id, deleted = ManagedPreview.Cleanup(id, request.Work) };
                default:
                    throw new ArgumentException("Unknown preview action: " + command);
            }
        }

        private static string Need(string value, string field)
        {
            if (String.IsNullOrWhiteSpace(value)) throw new ArgumentException("Missing argument: " + field);
            return value;
        }

        private static object Trial(string kind, Request request)
        {
            string source = Path.GetFullPath(Need(request.Source, "Source"));
            var exam = Json.Load<Exam>(source);
            bool templateTrial = kind == "template-trial";
            bool legacy = !templateTrial && request.Actions == null && request.Work == null && !request.Reset;
            Teacher.CheckEditableDraft(exam);

            var question = request.Question != null
                ? exam.Questions.FirstOrDefault(q => q.Id == request.Question)
                : templateTrial ? null : exam.Questions.FirstOrDefault();
            if (question == null && (request.Question != null || !templateTrial))
                throw new ArgumentException("Question not found." + request.Question);
            Scene initial;
            string templateName = null;
            if (templateTrial)
            {
                initial = question == null ? new Scene() : Teacher.CreateEffectiveScene(exam, question);
                templateName = Need(request.Name, "Name");
                var template = (question == null ? null : question.Initial.Templates.FirstOrDefault(t => t.Name == templateName))
                    ?? exam.Templates.FirstOrDefault(t => t.Name == templateName);
                if (template == null) throw new ArgumentException("Template not found: " + templateName);
                Teacher.PrepareTemplateTrial(template, initial, question == null ? "trial" : question.Id);
            }
            else if (legacy)
            {
                initial = Teacher.CreateEffectiveScene(exam, question);
                initial.Templates.AddRange(exam.Templates);
                Teacher.ValidateTrialScene(initial, question.Id);
                string output = Shell.Run(initial, Need(request.Command, "Command"));
                return new { output, exit = initial.ExitCode, scene = initial };
            }
            else
            {
                initial = Teacher.PrepareQuestionTrial(exam, question);
            }

            if (request.Actions != null && request.Command != null)
                throw new ArgumentException("Choose either Command or Actions.");
            var actions = request.Actions ?? new List<ActionItem>();
            if (request.Command != null || (templateTrial && request.Actions == null && request.Work == null))
                actions.Add(new ActionItem { Op = "command", Value = request.Command ?? templateName + " --help" });

            if (request.Work == null) return ExecuteTrial(question, initial, Json.Clone(initial), actions);

            string work = Path.GetFullPath(Need(request.Work, "Work"));
            string lockPath = work + ".lock";
            if (String.Equals(work, source, StringComparison.OrdinalIgnoreCase) ||
                String.Equals(lockPath, source, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Work and Source must use different files.");
            string serializedContext = Json.Dump(new { kind, question = question == null ? null : question.Id, templateName, initial });
            string context = Digest(Json.Dump(OrderContextProperties(Json.Parse<object>(serializedContext))));
            Directory.CreateDirectory(Path.GetDirectoryName(work));
            using (Teacher.OpenExclusiveFileLock(lockPath))
            {
                bool exists = File.Exists(work);
                var saved = exists ? Json.Load<TrialState>(work) : null;
                if (exists && (saved == null || saved.Format != TrialFormat || saved.Scene == null))
                    throw new InvalidDataException("Work must refer to a teacher trial state file created by this application.");
                // Older Work files hashed the original JSON object order. Adopt the ordered hash on their next successful run.
                if (saved != null && !request.Reset &&
                    (!String.Equals(saved.Source, source, StringComparison.OrdinalIgnoreCase) ||
                     (saved.Context != context && saved.Context != Digest(serializedContext))))
                    throw new ArgumentException("The exam or initial environment has changed. Use a different Work file or set Reset=true to restart.");
                var trial = ExecuteTrial(question, initial, saved == null || request.Reset ? Json.Clone(initial) : saved.Scene, actions);
                Teacher.AtomicText(work, Json.Dump(new TrialState { Format = TrialFormat, Source = source, Context = context, Scene = trial.scene }));
                return trial;
            }
        }

        private sealed class TrialResult
        {
            public List<object> replies { get; set; }
            public Scene scene { get; set; }
        }

        private static TrialResult ExecuteTrial(Question question, Scene initial, Scene scene, IEnumerable<ActionItem> actions)
        {
            Programs.SetDiskBaseline(scene, initial);
            var replies = new List<object>();
            foreach (var action in actions)
            {
                if (action == null) throw new ArgumentException("Actions cannot contain a null action.");
                if (action.Question != null && (question == null || action.Question != question.Id))
                    throw new ArgumentException("Teacher trials include only the requested environment.");
                object output;
                switch (action.Op)
                {
                    case "command":
                        if (scene.Mode != "") throw new InvalidOperationException("Use keys for the interactive program. Exit it before using command.");
                        output = Shell.Run(scene, Need(action.Value, "Value"));
                        break;
                    case "keys":
                        if (action.Value == null) throw new ArgumentException("Missing parameter: Value");
                        output = Shell.Keys(scene, action.Value);
                        break;
                    case "view":
                        output = Shell.View(scene);
                        break;
                    case "scene":
                        output = Json.Clone(scene);
                        break;
                    case "files":
                        output = Json.Clone(scene.Files);
                        break;
                    case "status":
                        output = null;
                        break;
                    case "reset":
                        scene = Json.Clone(initial);
                        Programs.SetDiskBaseline(scene, initial);
                        output = null;
                        break;
                    default:
                        throw new ArgumentException("Unknown trial action: " + action.Op);
                }
                replies.Add(new { op = action.Op, output, exit = scene.ExitCode, cwd = scene.Cwd, mode = scene.Mode });
            }
            return new TrialResult { replies = replies, scene = scene };
        }

        private static string Digest(string value)
        {
            using (var hash = SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-", "");
        }

        private static object OrderContextProperties(object value)
        {
            var properties = value as IDictionary<string, object>;
            if (properties != null)
                return properties.OrderBy(property => property.Key, StringComparer.Ordinal)
                    .ToDictionary(property => property.Key, property => OrderContextProperties(property.Value), StringComparer.Ordinal);
            var items = value as System.Collections.IList;
            return items == null ? value : items.Cast<object>().Select(OrderContextProperties).ToArray();
        }

        private static object StartPreview(Request request)
        {
            bool startSession = request.Identity != null;
            if (startSession != (request.Actions != null))
                throw new ArgumentException("To start a preview, provide both Identity and Actions or omit both.");
            var exam = Json.Load<Exam>(Need(request.Source, "Source"));
            var password = request.Password ?? Teacher.GeneratePassword();
            Dictionary<string, object> result = null;
            ManagedPreview.Start(exam, password, request.Work, preview =>
            {
                result = DescribePreview(preview);
                result.Add("password", password);
                if (startSession)
                {
                    request.Password = password;
                    result.Add("session", StudentPreviewActions.Run(preview.Package, preview.Work, request, allowTeacherDiagnostics: true));
                }
            });
            return result;
        }

        private static object OpenPreview(string command, Request request)
        {
            using (var lease = ManagedPreview.Open(request.Preview, request.Work))
            {
                var preview = lease.Location;
                if (command == "preview-run") return StudentPreviewActions.Run(preview.Package, preview.Work, request, allowTeacherDiagnostics: true);
                if (command == "preview-import")
                {
                    var imported = Teacher.Import(lease.EnsureWork(), preview.TeacherKey);
                    var result = TeacherWorkflowCli.ImportSummary(request, imported, preview.TeacherKey);
                    result.Add("preview", preview.Id);
                    result.Add("directory", preview.Work);
                    result.Add("source", preview.TeacherSource);
                    result.Add("grades", preview.Grades);
                    result.Add("attempt", imported.Answers.Count == 0 ? null : imported.Answers[0].Attempt);
                    return result;
                }
                var description = DescribePreview(preview);
                if (request.IncludePassword)
                {
                    string password = lease.ReadPassword();
                    if (password != null) description.Add("password", password);
                }
                return description;
            }
        }

        private static Dictionary<string, object> DescribePreview(PreviewLocation location)
        {
            List<Field> fields;
            bool validation;
            string instructions;
            string summary = Secure.ReadOpening(location.Package, out fields, out validation, out instructions);
            if (!validation) throw new InvalidDataException("Preview requires a validation package.");
            var result = new Dictionary<string, object>
            {
                { "preview", location.Id }, { "directory", location.Directory }, { "package", location.Package },
                { "work", location.Work }, { "student", location.Student }, { "studentCli", location.StudentCli },
                { "teacherKey", location.TeacherKey }, { "teacherSource", location.TeacherSource }, { "grades", location.Grades },
                { "opening", new { summary, validation, instructions, fields = fields.Select(f => new { f.Id, f.Label, f.Required }).ToList() } }
            };
            if (location.LegacyZip != null) result.Add("zip", location.LegacyZip);
            return result;
        }
    }

    internal sealed class PreviewLocation
    {
        internal PreviewLocation(string id, string directory, string teacherDirectory)
        {
            Id = id;
            Directory = directory;
            string studentDirectory = Path.Combine(directory, "student");
            Student = Path.Combine(studentDirectory, "student.exe");
            StudentCli = Path.Combine(studentDirectory, "student-cli.exe");
            Package = Path.Combine(studentDirectory, "exam.package");
            Work = Path.Combine(studentDirectory, "data");
            TeacherKey = Path.Combine(teacherDirectory, "teacher.key");
            TeacherSource = Path.Combine(teacherDirectory, "teacher-source.json");
            Grades = Path.Combine(directory, "grades.json");
            Reports = Path.Combine(directory, "reports");
            ReadableReports = Path.Combine(Reports, "readable");
            if (teacherDirectory != directory) LegacyZip = Path.Combine(teacherDirectory, "validation.zip");
        }

        public string Id { get; private set; }
        internal string Directory { get; private set; }
        internal string Student { get; private set; }
        internal string StudentCli { get; private set; }
        internal string Package { get; private set; }
        internal string Work { get; private set; }
        internal string TeacherKey { get; private set; }
        internal string TeacherSource { get; private set; }
        internal string Grades { get; private set; }
        internal string Reports { get; private set; }
        internal string ReadableReports { get; private set; }
        internal string LegacyZip { get; private set; }
        public override string ToString() { return Id; }
    }

    internal sealed class PreviewLease : IDisposable
    {
        private readonly FileStream operation;

        internal PreviewLease(PreviewLocation location, FileStream operation)
        {
            Location = location;
            this.operation = operation;
        }

        internal PreviewLocation Location { get; private set; }

        internal string ReadPassword() { return ManagedPreview.ReadPassword(Location); }

        internal string EnsureWork()
        {
            Directory.CreateDirectory(Location.Work);
            return Location.Work;
        }

        public void Dispose() { operation.Dispose(); }
    }

    internal sealed class PreviewCleanupIssue
    {
        internal string Id { get; set; }
        internal string Error { get; set; }
    }

    internal sealed class PreviewCleanupResult
    {
        internal readonly List<string> Deleted = new List<string>();
        internal readonly List<PreviewCleanupIssue> Skipped = new List<PreviewCleanupIssue>();
    }

    internal static class ManagedPreview
    {
        private const string LegacyMarker = ".teacher-cli-preview";
        private const string ProtectedPassword = ".opening.dpapi";
        private const int MaxProtectedBytes = 65536;

        internal static PreviewLocation Start(Exam exam, string password, string work = null, Action<PreviewLocation> initialize = null)
        {
            string root = Root(work);
            Directory.CreateDirectory(root);
            CheckPath(root);
            string id = Guid.NewGuid().ToString("N");
            string directory = Path.Combine(root, id);
            string studentAccess = StudentAccessPath(root, id);
            using (OperationLock(root, id))
            {
                FileAttributes unused;
                if (TryAttributes(directory, out unused))
                    throw new IOException("Preview directory already exists. Try again.");
                var owner = Protect(id, OwnerEntropy(id));
                var location = new PreviewLocation(id, directory, directory);
                bool createdGate = false;
                try
                {
                    using (var gate = File.Open(studentAccess, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        createdGate = true;
                        gate.Write(owner, 0, owner.Length);
                    }
                    Directory.CreateDirectory(directory);
                    File.WriteAllBytes(Path.Combine(directory, ProtectedPassword), Protect(password, PasswordEntropy(id)));
                    File.WriteAllText(Path.Combine(directory, Secure.StudentPreviewMarker), id, new UTF8Encoding(false));
                    Teacher.PublishTemporary(exam, password, directory, Path.GetDirectoryName(location.Student));
                    Directory.CreateDirectory(location.Work);
                    if (initialize != null) initialize(location);
                    return location;
                }
                catch (Exception creationError)
                {
                    if (!createdGate) throw;
                    try { DeleteOwnedDirectory(directory, studentAccess, id, false); }
                    catch (Exception cleanupError)
                    {
                        throw new IOException("Preview " + id + " could not be created or cleaned up: " + cleanupError.Message, creationError);
                    }
                    throw;
                }
            }
        }

        internal static List<PreviewLocation> List(string work = null)
        {
            string root = Root(work);
            var result = new List<PreviewLocation>();
            foreach (var id in CandidateIds(root))
            {
                try { result.Add(Locate(root, id)); }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
                catch (InvalidDataException) { }
            }
            return result;
        }

        internal static PreviewLease Open(string id, string work = null)
        {
            return OpenFromRoot(ParseId(id), Root(work));
        }

        private static PreviewLease OpenFromRoot(string id, string root)
        {
            var operation = OperationLock(root, id);
            try
            {
                var preview = Locate(root, id);
                foreach (string path in new[] { preview.Student, preview.StudentCli, preview.Package, preview.Work,
                    preview.TeacherKey, preview.TeacherSource, preview.Grades, preview.Reports, preview.ReadableReports })
                    CheckPath(path);
                return new PreviewLease(preview, operation);
            }
            catch
            {
                operation.Dispose();
                throw;
            }
        }

        internal static void Launch(PreviewLocation preview)
        {
            string root = Path.GetDirectoryName(preview.Directory);
            CheckPath(root);
            using (var lease = OpenFromRoot(preview.Id, root))
            using (var process = Process.Start(new ProcessStartInfo
            {
                FileName = lease.Location.Student,
                WorkingDirectory = Path.GetDirectoryName(lease.Location.Student),
                UseShellExecute = false
            }))
            {
            }
        }

        internal static bool Cleanup(string id, string work = null)
        {
            return CleanupFromRoot(ParseId(id), Root(work));
        }

        internal static PreviewCleanupResult CleanupAll(string work = null)
        {
            string root = Root(work);
            var result = new PreviewCleanupResult();
            foreach (var id in CandidateIds(root))
            {
                try
                {
                    if (CleanupFromRoot(id, root)) result.Deleted.Add(id);
                }
                catch (Exception error)
                {
                    if (!(error is IOException) && !(error is UnauthorizedAccessException) && !(error is InvalidDataException)) throw;
                    result.Skipped.Add(new PreviewCleanupIssue { Id = id, Error = error.Message });
                }
            }
            return result;
        }

        private static bool CleanupFromRoot(string id, string root)
        {
            if (!Directory.Exists(root)) return false;
            string directory = Path.Combine(root, id);
            using (OperationLock(root, id))
            {
                FileAttributes attributes;
                if (!TryAttributes(directory, out attributes)) return false;
                var preview = Locate(root, id);
                if (preview.LegacyZip != null)
                {
                    foreach (string path in new[] { preview.TeacherKey, preview.TeacherSource, preview.LegacyZip, preview.Package })
                    {
                        CheckPath(path);
                        if (!File.Exists(path)) throw new InvalidDataException("The preview lacks verifiable legacy files.");
                    }
                    if (!Secure.IsValidation(preview.Package)) throw new InvalidDataException("Legacy preview requires a validation package.");
                }
                DeleteOwnedDirectory(directory, preview.LegacyZip == null ? StudentAccessPath(root, id) : null, id, true);
                return true;
            }
        }

        internal static string ReadPassword(PreviewLocation location)
        {
            if (location.LegacyZip != null) return null;
            string path = Path.Combine(location.Directory, ProtectedPassword);
            CheckPath(path);
            using (var file = File.OpenRead(path)) return ReadProtected(file, PasswordEntropy(location.Id), "Opening password");
        }

        private static byte[] Protect(string value, byte[] entropy)
        {
            return ProtectedData.Protect(Encoding.UTF8.GetBytes(value), entropy, DataProtectionScope.CurrentUser);
        }

        private static string ReadProtected(FileStream file, byte[] entropy, string description)
        {
            if (file.Length == 0 || file.Length > MaxProtectedBytes) throw new InvalidDataException("Invalid preview " + description + " file.");
            byte[] encoded;
            using (var reader = new BinaryReader(file, Encoding.UTF8, true))
                encoded = reader.ReadBytes((int)file.Length);
            try
            {
                return Encoding.UTF8.GetString(ProtectedData.Unprotect(encoded, entropy, DataProtectionScope.CurrentUser));
            }
            catch (CryptographicException error)
            {
                throw new InvalidDataException("The current Windows user cannot authenticate this preview's " + description + ".", error);
            }
        }

        private static byte[] OwnerEntropy(string id) { return Encoding.UTF8.GetBytes("LinuxExam teacher preview ownership " + id); }
        private static byte[] PasswordEntropy(string id) { return Encoding.UTF8.GetBytes("LinuxExam teacher preview " + id); }

        internal static string ParseId(string value)
        {
            Guid id;
            if (value == null || !Guid.TryParseExact(value, "N", out id) || value.Length != 32)
                throw new ArgumentException("Preview must be the 32-character ID returned by preview-start.");
            return id.ToString("N");
        }

        internal static string Root(string work)
        {
            if (work != null && String.IsNullOrWhiteSpace(work)) throw new ArgumentException("Missing parameter: Work");
            string root = Path.GetFullPath(Path.Combine(work ?? Teacher.BaseDir, Secure.StudentPreviewRoot));
            CheckPath(root);
            FileAttributes attributes;
            if (TryAttributes(root, out attributes) && (attributes & FileAttributes.Directory) == 0)
                throw new IOException("Preview root is not a directory: " + root);
            return root;
        }

        private static IEnumerable<string> CandidateIds(string root)
        {
            if (!Directory.Exists(root)) return Enumerable.Empty<string>();
            var result = new List<string>();
            foreach (var directory in Directory.EnumerateDirectories(root))
            {
                string id = Path.GetFileName(directory);
                Guid guid;
                FileAttributes attributes;
                if (!Guid.TryParseExact(id, "N", out guid) || id != guid.ToString("N") ||
                    !TryAttributes(directory, out attributes) || (attributes & FileAttributes.ReparsePoint) != 0) continue;
                try
                {
                    if (ValidMarker(directory, Secure.StudentPreviewMarker, id) || ValidMarker(directory, LegacyMarker, id)) result.Add(id);
                }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
            }
            return result.OrderBy(id => id, StringComparer.Ordinal);
        }

        private static PreviewLocation Locate(string root, string id)
        {
            string directory = Path.Combine(root, id);
            CheckPath(directory);
            if (ValidMarker(directory, Secure.StudentPreviewMarker, id)) return new PreviewLocation(id, directory, directory);
            if (!ValidMarker(directory, LegacyMarker, id))
                throw new InvalidDataException("This is not a managed teacher preview directory.");
            var publications = Directory.GetDirectories(directory, "validation-*");
            if (publications.Length != 1) throw new InvalidDataException("Unrecognized legacy validation package directory.");
            CheckPath(publications[0]);
            return new PreviewLocation(id, directory, publications[0]);
        }

        private static bool ValidMarker(string directory, string name, string id)
        {
            string path = Path.Combine(directory, name);
            FileAttributes attributes;
            return TryAttributes(path, out attributes) &&
                (attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) == 0 &&
                new FileInfo(path).Length == id.Length && File.ReadAllText(path) == id;
        }

        private static FileStream OperationLock(string root, string id)
        {
            string path = Path.Combine(root, id + ".cli.lock");
            CheckPath(path);
            try { return new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose); }
            catch (IOException error) { throw new IOException("Cannot lock preview " + id + ". Make sure other teacher windows or commands have finished.", error); }
        }

        private static string StudentAccessPath(string root, string id) { return Path.Combine(root, id + Secure.StudentAccessSuffix); }

        private static void DeleteOwnedDirectory(string directory, string studentAccess, string id, bool verifyOwnership)
        {
            // Keep the gate outside the tree so it remains locked through recursive deletion.
            using (var access = studentAccess == null ? null : LockPreviewFile(studentAccess))
            {
                if (access != null && verifyOwnership && ReadProtected(access, OwnerEntropy(id), "ownership credential") != id)
                    throw new InvalidDataException("This is not a managed teacher preview directory.");
                CheckPath(directory);
                if (Directory.Exists(directory))
                {
                    var files = new List<FileStream>();
                    try
                    {
                        LockPreviewTree(directory, files);
                        Directory.Delete(directory, true);
                    }
                    finally { foreach (var file in files) file.Dispose(); }
                }
                if (studentAccess != null) File.Delete(studentAccess);
            }
        }

        private static FileStream LockPreviewFile(string path)
        {
            CheckPath(path);
            try { return File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Delete); }
            catch (IOException error)
            {
                throw new IOException("Cannot remove a preview file in use. Close the student application or the program reading the file." + Environment.NewLine + path, error);
            }
        }

        private static void LockPreviewTree(string directory, List<FileStream> files)
        {
            var pending = new Stack<string>();
            pending.Push(directory);
            while (pending.Count != 0)
            {
                string path = pending.Pop();
                var attributes = File.GetAttributes(path);
                RejectReparsePoint(path, attributes);
                if ((attributes & FileAttributes.Directory) != 0)
                    foreach (var entry in Directory.EnumerateFileSystemEntries(path)) pending.Push(entry);
                else files.Add(LockPreviewFile(path));
            }
        }

        private static void CheckPath(string path)
        {
            for (var cursor = path; cursor != null; cursor = Path.GetDirectoryName(cursor))
            {
                FileAttributes attributes;
                if (TryAttributes(cursor, out attributes)) RejectReparsePoint(cursor, attributes);
            }
        }

        private static bool TryAttributes(string path, out FileAttributes attributes)
        {
            try
            {
                attributes = File.GetAttributes(path);
                return true;
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
            attributes = 0;
            return false;
        }

        private static void RejectReparsePoint(string path, FileAttributes attributes)
        {
            if ((attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Preview path contains a reparse point: " + path);
        }
    }
}
