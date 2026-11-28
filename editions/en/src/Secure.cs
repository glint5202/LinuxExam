using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Cache;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace LinuxExam
{
    public sealed class Session
    {
        public Exam Exam { get; internal set; }
        public Answer Data { get { return Stored.Data; } }
        public bool Validation { get; internal set; }
        public string StatePath { get; internal set; }
        public string AnswerPath { get; internal set; }
        public TimeSpan Remaining { get { return Secure.Remaining(this); } }

        internal readonly object Sync = new object();
        internal StoredSession Stored;
        internal FileStream Lock;
        internal string WorkingDirectory;
        internal byte[] PackageId;
        internal byte[] StateSecret;
        internal string PublicKey;
        internal long LastUptime;
        internal long LastLocal;
        internal long LastSavedElapsed;
        internal int LastSavedEvents;
        internal bool NeedsSave;
        internal bool WriteFailed;
        internal byte[] PendingAnswerFrame;
        internal bool AnswerStaged;
        internal bool AnswerCommitted;
        internal long LastProbeElapsed;
        internal long LastNetworkSampleUptime = -1;
        internal bool NetworkRecoveryPending;
        internal TimeProbe PendingProbe;
    }

    internal sealed class SessionWriteException : IOException
    {
        internal readonly string Stage;
        internal bool OperationApplied;
        internal string Output;
        internal int? ActionIndex { get; set; }
        internal string Action { get; set; }
        internal string Attempt { get; set; }
        internal int CompletedActions { get; set; }
        internal bool SelectionApplied { get; set; }
        internal bool SelectionPersisted { get; set; }
        internal bool OperationPersisted;
        internal bool AnswerSealed;
        internal bool Retried { get; set; }

        internal SessionWriteException(string stage, Exception cause)
            : base("Could not write the submission." + cause.Message, cause)
        {
            Stage = stage;
        }

        internal string StudentMessage
        {
            get
            {
                return (OperationApplied ? "Action applied. Waiting to save. Do not enter it again."
                    : "Action not applied. Waiting to save.") + Message;
            }
        }
    }

    internal sealed class StoredSession
    {
        public Answer Data { get; set; }
        public long Elapsed { get; set; }
        public long LocalUtc { get; set; }
        public long Uptime { get; set; }
        public long NetworkUtc { get; set; }
        public long NetworkElapsed { get; set; }
        public string AnswerFile { get; set; }
        public string AnswerDigest { get; set; }
    }

    internal sealed class TimeProbe
    {
        internal string Phase;
        internal DateTimeOffset LocalTime;
        internal Task<NetworkSample> Task;
    }

    internal sealed class NetworkSample
    {
        internal string Status;
        internal string Source;
        internal string Detail;
        internal long Utc;
        internal long Uptime;
        internal DateTimeOffset LocalTime;
    }

    public static class Secure
    {
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        private static readonly byte[] PackageMagic = Encoding.ASCII.GetBytes("LXPK0001");
        private static readonly byte[] StateMagic = Encoding.ASCII.GetBytes("LXST0001");
        private static readonly byte[] AnswerMagic = Encoding.ASCII.GetBytes("LXAN0001");
        private static readonly byte[] KeyMagic = Encoding.ASCII.GetBytes("LXKY0001");
        internal const int DigestLength = 32;
        private const int IvLength = 16;
        private const int Iterations = 600000;
        private const int MaxPayload = 64 * 1024 * 1024;
        internal const int MaximumAnswerFileBytes = MaxPayload + 1024;
        private const int MaxFields = 64 * 1024;
        private const int MaxKey = 16 * 1024;
        private const int ClockToleranceSeconds = 5;
        private const int NetworkBudgetMilliseconds = 2000;
        private const int BackupDelayMilliseconds = 300;
        private const int MaximumTimeResponseBytes = 4096;
        private static readonly long UnixEpochTicks = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;
        internal static readonly Uri PreferredTimeEndpoint = new Uri("https://h5api.m.taobao.com/h5/mtop.common.gettimestamp/1.0/");
        internal static readonly Uri BackupTimeEndpoint = new Uri("https://cloud.tencent.com/robots.txt");
        private static readonly long SaveInterval = TimeSpan.FromSeconds(15).Ticks;
        private static readonly long ProbeInterval = TimeSpan.FromSeconds(60).Ticks;
        private const string OpeningCheckPassed = "Exam format and checksum passed. The password and authentication code will be verified when you open the exam.";
        internal const string StudentPreviewRoot = "LinuxExam-TeacherPreview";
        internal const string StudentPreviewMarker = ".teacher-preview";
        internal const string StudentAccessSuffix = ".use.lock";

        [DllImport("kernel32.dll")]
        private static extern ulong GetTickCount64();

        private sealed class Package
        {
            internal byte[] Frame;
            internal byte[] Id;
            internal byte[] Salt;
            internal bool Validation;
            internal int HeaderLength;
            internal List<Field> Fields;
            internal string PreExamInstructions;
        }

        private sealed class OpeningInfo
        {
            public List<Field> Fields { get; set; }
            public string PreExamInstructions { get; set; }
        }

        private static List<Dictionary<string, object>> FieldRecords(List<Field> fields, bool legacyReportFirst = false)
        {
            // Reflection can enumerate Field properties in different orders across v1 builds.
            var records = new List<Dictionary<string, object>>(fields.Count);
            foreach (var field in fields)
            {
                var record = new Dictionary<string, object> {
                    { "Id", field.Id }, { "Label", field.Label }, { "Required", field.Required }, { "Filename", field.Filename }
                };
                if (legacyReportFirst) record.Add("Report", field.Report);
                record.Add("Match", field.Match);
                if (!legacyReportFirst) record.Add("Report", field.Report);
                records.Add(record);
            }
            return records;
        }

        private static byte[] OpeningBytes(Exam exam)
        {
            var fields = FieldRecords(exam.Fields);
            string json = exam.PreExamInstructions == Exam.Version1DefaultOpening
                ? Json.Dump(fields)
                : Json.Dump(new Dictionary<string, object> { { "Fields", fields }, { "PreExamInstructions", exam.PreExamInstructions } });
            var bytes = Utf8.GetBytes(json);
            if (bytes.Length > MaxFields) throw new InvalidDataException("Pre-exam instructions and identity fields together exceed 64 KiB.");
            return bytes;
        }

        internal static void ValidateOpening(Exam exam)
        {
            CheckFields(exam.Fields);
            OpeningBytes(exam);
        }

        private static bool OpeningMatches(Exam exam, Package package)
        {
            if (!String.Equals(exam.PreExamInstructions, package.PreExamInstructions, StringComparison.Ordinal) ||
                exam.Fields.Count != package.Fields.Count)
                return false;

            for (int i = 0; i < exam.Fields.Count; ++i)
            {
                Field expected = exam.Fields[i];
                Field published = package.Fields[i];
                if (!String.Equals(expected.Id, published.Id, StringComparison.Ordinal) ||
                    !String.Equals(expected.Label, published.Label, StringComparison.Ordinal) ||
                    expected.Required != published.Required || expected.Filename != published.Filename ||
                    expected.Match != published.Match || expected.Report != published.Report)
                    return false;
            }
            return true;
        }

        private sealed class PackagePayload
        {
            public Exam Paper { get; set; }
            public string PublicKey { get; set; }
        }

        public static void Publish(Exam exam, string password, string outputDir, bool validation)
        {
            CheckExam(exam);
            byte[] fields = OpeningBytes(exam);
            byte[] privateKeyFile = null;
            try
            {
                byte[] salt = RandomBytes(DigestLength);
                byte[] secret = PasswordKey(password, salt);
                byte[] packed;
                try
                {
                    using (var rsa = new RSACng(3072))
                    {
                        var payload = new PackagePayload { Paper = exam, PublicKey = Convert.ToBase64String(EncodeRsa(rsa, false)) };
                        byte[] header = Join(PackageMagic, ModeBytes(validation), salt, LengthBytes(fields.Length), fields);
                        byte[] frame = Encrypt(Utf8.GetBytes(Json.Dump(payload)), header, secret, "paper");
                        byte[] packageId = Hash(frame);
                        packed = Join(frame, packageId);
                        privateKeyFile = EncodeTeacherKey(rsa, validation, packageId, PaperDigest(exam));
                    }
                }
                finally { Array.Clear(secret, 0, secret.Length); }

                outputDir = Path.GetFullPath(outputDir);
                Directory.CreateDirectory(outputDir);
                string packagePath = Path.Combine(outputDir, "exam.package");
                string keyPath = Path.Combine(outputDir, "teacher.key");
                if (File.Exists(packagePath) || File.Exists(keyPath))
                    throw new IOException("The publication directory already contains an exam or teacher key.");
                WriteAtomic(keyPath, privateKeyFile, false, null);
                try { WriteAtomic(packagePath, packed, false, null); }
                catch { File.Delete(keyPath); throw; }
            }
            finally
            {
                if (privateKeyFile != null) Array.Clear(privateKeyFile, 0, privateKeyFile.Length);
            }
        }

        public static List<Field> Fields(string packagePath)
        {
            return ReadPackage(packagePath).Fields;
        }

        public static bool IsValidation(string packagePath)
        {
            return ReadPackage(packagePath).Validation;
        }

        public static string SelfCheck(string packagePath)
        {
            ReadPackage(packagePath);
            return OpeningCheckPassed;
        }

        internal static string ReadOpening(string path, out List<Field> fields, out bool validation, out string instructions)
        {
            var package = ReadPackage(path);
            fields = package.Fields;
            validation = package.Validation;
            instructions = package.PreExamInstructions;
            return OpeningCheckPassed;
        }

        internal static FileStream HoldStudentAccess(string baseDir)
        {
            var student = new DirectoryInfo(baseDir);
            if (!student.Name.Equals("student", StringComparison.OrdinalIgnoreCase)) return null;
            var preview = student.Parent;
            var root = preview == null ? null : preview.Parent;
            Guid id;
            if (root == null || !root.Name.Equals(StudentPreviewRoot, StringComparison.OrdinalIgnoreCase) ||
                !Guid.TryParseExact(preview.Name, "N", out id) || preview.Name != id.ToString("N")) return null;

            var marker = new FileInfo(Path.Combine(preview.FullName, StudentPreviewMarker));
            string accessPath = Path.Combine(root.FullName, preview.Name + StudentAccessSuffix);
            bool marked = marker.Exists;
            if (!marked && !File.Exists(accessPath)) return null;
            if ((marked && (marker.Attributes & FileAttributes.ReparsePoint) != 0) ||
                (File.GetAttributes(accessPath) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("A student preview marker or lock contains a reparse point.");
            var lease = new FileStream(accessPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            try
            {
                if (!String.Equals(Utf8.GetString(ReadFile(marker.FullName, preview.Name.Length)), preview.Name, StringComparison.Ordinal))
                    throw new InvalidDataException("Invalid student preview directory marker.");
                return lease;
            }
            catch
            {
                lease.Dispose();
                throw;
            }
        }

        public static string ProbeTimeStatus()
        {
            Task<NetworkSample> probe = StartNetworkProbe();
            if (!WaitForProbes(probe)) return "timeout";
            return NetworkEvidence(ProbeResult(probe));
        }

        public static Session Open(string packagePath, string password, Dictionary<string, string> identity,
                                   string workDir, bool requireValidation)
        {
            return OpenInternal(packagePath, password, identity, workDir, requireValidation, false);
        }

        public static Session Resume(string packagePath, string password, Dictionary<string, string> identity,
                                     string workDir, bool requireValidation)
        {
            return OpenInternal(packagePath, password, identity, workDir, requireValidation, true);
        }

        private static Session OpenInternal(string packagePath, string password, Dictionary<string, string> identity,
                                            string workDir, bool requireValidation, bool resumeOnly)
        {
            Package package = ReadPackage(packagePath, true);
            byte[] secret = PasswordKey(password, package.Salt);
            PackagePayload content;
            var session = new Session();
            try
            {
                byte[] decoded = Decrypt(package.Frame, package.HeaderLength, secret, "paper", "Incorrect exam password or failed exam authentication.");
                try { content = Json.Parse<PackagePayload>(Utf8.GetString(decoded)); }
                finally { Array.Clear(decoded, 0, decoded.Length); }
                byte[] sessionKey = Subkey(secret, "session");
                try { session.StateSecret = Mac(sessionKey, package.Id); }
                finally { Array.Clear(sessionKey, 0, sessionKey.Length); }
            }
            finally { Array.Clear(secret, 0, secret.Length); }

            try
            {
                if (package.Validation != requireValidation) throw new InvalidDataException("Exam authentication mode mismatch.");
                if (content == null || String.IsNullOrEmpty(content.PublicKey)) throw new InvalidDataException("The exam is missing authenticated content or the submission public key.");
                if (content.Paper != null) content.Paper.RestoreVersion1Opening();
                CheckExam(content.Paper);
                if (!OpeningMatches(content.Paper, package))
                    throw new InvalidDataException("The public opening information does not match the authenticated exam.");
                using (var rsa = new RSACng()) DecodeRsa(rsa, Convert.FromBase64String(content.PublicKey), false);

                session.Exam = content.Paper;
                session.PublicKey = content.PublicKey;
                session.PackageId = package.Id;
                session.Validation = package.Validation;
                session.WorkingDirectory = Path.GetFullPath(workDir);
                session.StatePath = Path.Combine(session.WorkingDirectory, SecurePaths.StateName(Hex(package.Id)));
                string packageDirectory = Path.GetDirectoryName(Path.GetFullPath(packagePath));
                string attempt = Guid.NewGuid().ToString("N");
                Dictionary<string, string> normalized = null;
                if (!resumeOnly && !File.Exists(session.StatePath) && !File.Exists(session.StatePath + ".bak") &&
                    !File.Exists(session.StatePath + ".seal") && !File.Exists(session.StatePath + SecurePaths.SealedAnswer))
                    normalized = CheckNewStorage(packageDirectory, session, identity, attempt);
                Directory.CreateDirectory(session.WorkingDirectory);
                session.Lock = new FileStream(session.StatePath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

                DateTimeOffset localTime = DateTimeOffset.Now;
                long now = localTime.UtcTicks;
                long uptime = (long)GetTickCount64();
                bool restoredBackup = false;
                string sealPath = session.StatePath + ".seal";
                if (File.Exists(sealPath))
                {
                    session.Stored = ReadState(session, sealPath, true);
                    session.AnswerCommitted = true;
                }
                else if (File.Exists(session.StatePath + SecurePaths.SealedAnswer))
                    throw new InvalidDataException("A sealed submission was found without its seal record. Keep the data directory and contact your teacher to verify the original attachment.");
                else if (File.Exists(session.StatePath) || File.Exists(session.StatePath + ".bak"))
                    session.Stored = RecoverState(session, out restoredBackup);

                if (session.Stored != null)
                {
                    CheckIdentity(session, identity);
                    if (!String.IsNullOrEmpty(session.Data.Submitted))
                    {
                        WriteSession(session, "seal-delivery", delegate { EnsureAnswer(session); });
                        return session;
                    }
                    foreach (Question question in session.Exam.Questions)
                        Programs.SetDiskBaseline(session.Data.Scenes[question.Id], question.Initial);
                    RecoverTiming(session, now, uptime);
                    session.NetworkRecoveryPending = session.Exam.NetworkTime && session.Stored.NetworkUtc != 0;
                    if (restoredBackup) Event(session, "state-recovered", "backup", "", now);
                    Event(session, "lifecycle", "resume", "", localTime);
                    BeginProbe(session, "resume", localTime);
                }
                else
                {
                    if (resumeOnly) throw new FileNotFoundException("No saved attempt for this exam.");
                    if (normalized == null) normalized = CheckNewStorage(packageDirectory, session, identity, attempt);
                    localTime = DateTimeOffset.Now;
                    now = localTime.UtcTicks;
                    uptime = (long)GetTickCount64();
                    session.Stored = new StoredSession { Data = NewAttempt(session.Exam, normalized, attempt, localTime) };
                    Event(session, "lifecycle", "start", "", localTime);
                    BeginProbe(session, "start", localTime);
                }

                session.LastUptime = uptime;
                session.LastLocal = now;
                session.Stored.Uptime = uptime;
                session.Stored.LocalUtc = now;
                session.LastProbeElapsed = session.Stored.Elapsed;
                // Resolve a usable resume comparison before returning an editable session.
                if (session.NetworkRecoveryPending)
                {
                    WaitForProbes(session.PendingProbe.Task);
                    UpdateLocalTiming(session);
                    CompleteProbe(session, "resume-timeout", session.Stored.Elapsed);
                }
                if (session.Stored.Elapsed >= Duration(session)) Finalize(session, true, restoredBackup);
                else SaveState(session, restoredBackup);
                return session;
            }
            catch
            {
                Release(session);
                throw;
            }
        }

        public static void Save(Session session)
        {
            lock (session.Sync)
            {
                CheckOpen(session);
                if (String.IsNullOrEmpty(session.Data.Submitted)) session.NeedsSave = true;
                if (RefreshAndSeal(session)) return;
                SaveState(session, false);
            }
        }

        public static bool Tick(Session session)
        {
            lock (session.Sync)
            {
                CheckOpen(session);
                if (RefreshAndSeal(session)) return true;
                if (CheckpointNeeded(session) || session.Stored.Elapsed - session.LastSavedElapsed >= SaveInterval)
                    SaveState(session, false);
                return false;
            }
        }

        public static string Submit(Session session, bool automatic)
        {
            lock (session.Sync)
            {
                CheckOpen(session);
                try
                {
                    if (String.IsNullOrEmpty(session.Data.Submitted))
                    {
                        RefreshTiming(session);
                        Finalize(session, automatic || session.Stored.Elapsed >= Duration(session));
                    }
                    else CommitAnswer(session);
                }
                catch (SessionWriteException error)
                {
                    error.OperationApplied = !String.IsNullOrEmpty(session.Data.Submitted);
                    error.OperationPersisted = session.AnswerCommitted;
                    throw;
                }
                return session.AnswerPath;
            }
        }

        public static void Close(Session session)
        {
            Close(session, false);
        }

        internal static void Close(Session session, bool retryOnFailure)
        {
            if (session == null) return;
            lock (session.Sync)
            {
                if (session.Lock == null) return;
                try
                {
                    if (!RefreshAndSeal(session))
                    {
                        if (session.PendingProbe != null && (session.Stored.NetworkUtc == 0 || session.NetworkRecoveryPending))
                        {
                            WaitForProbes(session.PendingProbe.Task);
                            UpdateLocalTiming(session);
                        }
                        CompleteProbe(session, "attempt-closed-before-result", session.Stored.Elapsed);
                        if (session.Stored.Elapsed >= Duration(session)) Finalize(session, true);
                        else
                        {
                            Event(session, "lifecycle", "close", "", session.Stored.LocalUtc);
                            try { SaveState(session, false, "close-checkpoint"); }
                            catch
                            {
                                session.Data.Events.RemoveAt(session.Data.Events.Count - 1);
                                throw;
                            }
                        }
                    }
                }
                catch
                {
                    if (!retryOnFailure) Release(session);
                    throw;
                }
                Release(session);
            }
        }

        internal static void ReleaseSession(Session session)
        {
            lock (session.Sync) Release(session);
        }

        internal static TimeSpan Remaining(Session session)
        {
            lock (session.Sync)
            {
                long live = Math.Max(0, (long)GetTickCount64() - session.LastUptime) * TimeSpan.TicksPerMillisecond;
                return !String.IsNullOrEmpty(session.Data.Submitted) ? TimeSpan.Zero :
                    TimeSpan.FromTicks(Math.Max(0, Duration(session) - session.Stored.Elapsed - live));
            }
        }

        public static Answer ReadAnswer(string path, string privateKeyPath)
        {
            byte[] keyBundle = ReadFile(privateKeyPath, MaxKey + 128);
            try
            {
                bool validation;
                byte[] packageId;
                byte[] paperDigest;
                int keyOffset;
                int keyLength;
                CheckChecksum(keyBundle);
                using (var reader = new BinaryReader(new MemoryStream(keyBundle, false)))
                {
                    CheckMagic(reader, KeyMagic, "Teacher key");
                    validation = ReadMode(reader);
                    packageId = ReadExact(reader, DigestLength);
                    paperDigest = ReadExact(reader, DigestLength);
                    keyLength = reader.ReadInt32();
                    if (keyLength <= 0 || keyLength > MaxKey || reader.BaseStream.Length - reader.BaseStream.Position != keyLength + DigestLength)
                        throw new InvalidDataException("Invalid teacher key length.");
                    keyOffset = (int)reader.BaseStream.Position;
                }

                byte[] encryptedAnswer = ReadFile(path, MaximumAnswerFileBytes);
                byte[] wrapped;
                int headerLength;
                using (var reader = new BinaryReader(new MemoryStream(encryptedAnswer, false)))
                {
                    CheckMagic(reader, AnswerMagic, "Submission");
                    if (ReadMode(reader) != validation || !EqualBytes(ReadExact(reader, DigestLength), packageId))
                        throw new InvalidDataException("The submission and teacher key belong to different exams or modes.");
                    wrapped = ReadExact(reader, 3072 / 8);
                    headerLength = (int)reader.BaseStream.Position;
                    ReadExact(reader, IvLength);
                    CheckCipherLength(reader, 0);
                }

                byte[] secret;
                using (var rsa = new RSACng())
                using (var reader = new BinaryReader(new MemoryStream(keyBundle, keyOffset, keyLength, false)))
                {
                    DecodeRsa(rsa, reader, true);
                    secret = rsa.Decrypt(wrapped, RSAEncryptionPadding.OaepSHA256);
                }
                try
                {
                    if (secret.Length != DigestLength) throw new InvalidDataException("Invalid submission key.");
                    byte[] decoded = Decrypt(encryptedAnswer, headerLength, secret, "answer", "Submission authentication failed. The file may be damaged.");
                    Answer answer;
                    try { answer = Json.Parse<Answer>(Utf8.GetString(decoded)); }
                    finally { Array.Clear(decoded, 0, decoded.Length); }
                    if (answer == null) throw new InvalidDataException("Invalid submission structure.");
                    if (answer.Paper != null) answer.Paper.RestoreVersion1Opening();
                    CheckExam(answer.Paper);
                    if (!PaperDigestMatches(answer.Paper, paperDigest))
                        throw new InvalidDataException("The exam archived in the submission does not match the teacher key.");
                    CheckAnswer(answer, answer.Paper, true);
                    return answer;
                }
                finally { Array.Clear(secret, 0, secret.Length); }
            }
            finally { Array.Clear(keyBundle, 0, keyBundle.Length); }
        }

        private static Package ReadPackage(string path, bool includeFrame = false)
        {
            byte[] bundle = ReadFile(path, MaxPayload + MaxFields + 256);
            byte[] id = CheckChecksum(bundle);
            using (var reader = new BinaryReader(new MemoryStream(bundle, false)))
            {
                CheckMagic(reader, PackageMagic, "Exam");
                var package = new Package { Validation = ReadMode(reader), Salt = ReadExact(reader, DigestLength), Id = id };
                int fieldLength = reader.ReadInt32();
                if (fieldLength <= 0 || fieldLength > MaxFields) throw new InvalidDataException("Invalid public information field length.");
                string fieldJson = Utf8.GetString(ReadExact(reader, fieldLength));
                package.HeaderLength = (int)reader.BaseStream.Position;
                ReadExact(reader, IvLength);
                CheckCipherLength(reader, DigestLength);
                if (fieldJson.StartsWith("[", StringComparison.Ordinal))
                {
                    package.Fields = Json.Parse<List<Field>>(fieldJson);
                    package.PreExamInstructions = Exam.Version1DefaultOpening;
                }
                else
                {
                    var opening = Json.Parse<OpeningInfo>(fieldJson);
                    if (opening == null) throw new InvalidDataException("Missing opening information.");
                    package.Fields = opening.Fields;
                    package.PreExamInstructions = opening.PreExamInstructions;
                }
                CheckFields(package.Fields);
                if (includeFrame)
                {
                    package.Frame = new byte[bundle.Length - DigestLength];
                    Buffer.BlockCopy(bundle, 0, package.Frame, 0, package.Frame.Length);
                }
                return package;
            }
        }

        private static byte[] CheckChecksum(byte[] bundle)
        {
            if (bundle.Length < DigestLength) throw new InvalidDataException("Unexpected end of file.");
            int frameLength = bundle.Length - DigestLength;
            byte[] checksum;
            using (var sha = SHA256.Create()) checksum = sha.ComputeHash(bundle, 0, frameLength);
            var stored = new byte[DigestLength];
            Buffer.BlockCopy(bundle, frameLength, stored, 0, stored.Length);
            if (!EqualBytes(checksum, stored)) throw new InvalidDataException("Checksum mismatch. The file may be damaged.");
            return checksum;
        }

        private static void CheckFields(List<Field> fields)
        {
            if (fields == null) throw new InvalidDataException("Missing exam information fields.");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (Field field in fields)
                if (field == null || String.IsNullOrWhiteSpace(field.Id) || field.Id.Length > 100 ||
                    String.IsNullOrWhiteSpace(field.Label) || field.Label.Length > 150 || !ids.Add(field.Id))
                    throw new InvalidDataException("Invalid or duplicate exam information fields.");
        }

        private static void CheckExam(Exam exam)
        {
            if (exam == null || exam.Version != 1 || String.IsNullOrWhiteSpace(exam.Id) ||
                exam.Minutes < 1 || exam.Minutes > 10080 || exam.Questions == null || exam.Questions.Count == 0 || exam.Templates == null)
                throw new InvalidDataException("An exam needs a valid ID, a duration of 1 to 10080 minutes, and at least one question.");
            if (exam.MachineOverrides == null || exam.GlobalFiles == null || exam.GlobalEnv == null || exam.HasGlobalSettings)
                throw new InvalidDataException("A published exam must include a fully resolved initial environment for every question.");
            CheckFields(exam.Fields);
            var questionIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (Question question in exam.Questions)
            {
                if (question == null || String.IsNullOrWhiteSpace(question.Id) || question.Id.Contains("/") ||
                    question.Parts == null || !questionIds.Add(question.Id)) throw new InvalidDataException("Invalid question or duplicate question ID.");
                CheckScene(question.Initial);
                var partIds = new HashSet<string>(StringComparer.Ordinal);
                foreach (Part part in question.Parts)
                    if (part == null || String.IsNullOrWhiteSpace(part.Id) || part.Id.Contains("/") || !partIds.Add(part.Id))
                        throw new InvalidDataException("Invalid part or duplicate part ID.");
            }
        }

        private static void CheckScene(Scene scene)
        {
            Node root;
            if (scene == null || scene.Files == null || scene.Trace == null || scene.Env == null || scene.Machine == null ||
                scene.Templates == null || scene.Editor == null || String.IsNullOrEmpty(scene.Cwd) ||
                !scene.Files.TryGetValue("/", out root) || root == null || !root.Dir)
                throw new InvalidDataException("Invalid filesystem structure.");
            foreach (var item in scene.Files)
                if (item.Key.Length == 0 || item.Key[0] != '/' || item.Value == null || item.Value.Size < 0)
                    throw new InvalidDataException("Invalid virtual file record.");
        }

        private static bool ValidUtc(string value)
        {
            DateTime parsed;
            return DateTime.TryParseExact(value, "o", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out parsed) &&
                parsed.Kind == DateTimeKind.Utc;
        }

        private static bool ValidLocalTime(string value, string utc)
        {
            DateTimeOffset parsed;
            return value == null || (DateTimeOffset.TryParseExact(value, "o", CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed) &&
                Iso(parsed.UtcTicks) == utc);
        }

        private static void CheckAnswer(Answer answer, Exam exam, bool sealedState)
        {
            Guid attempt;
            if (answer == null || answer.Version != 1 || answer.ExamId != exam.Id ||
                !Guid.TryParseExact(answer.Attempt, "N", out attempt) || answer.Attempt != attempt.ToString("N") ||
                answer.Identity == null || answer.Scenes == null || answer.Text == null || answer.Events == null ||
                !ValidUtc(answer.Started) || !ValidUtc(answer.Deadline) ||
                !ValidLocalTime(answer.StartedLocal, answer.Started) || !ValidLocalTime(answer.SubmittedLocal, answer.Submitted) ||
                (sealedState ? !ValidUtc(answer.Submitted) || (answer.Reason != "manual" && answer.Reason != "deadline") : !String.IsNullOrEmpty(answer.Submitted)))
                throw new InvalidDataException("Invalid submission structure.");

            var identity = ValidateIdentity(exam, answer.Identity);
            foreach (var pair in identity)
            {
                string original;
                if (!answer.Identity.TryGetValue(pair.Key, out original) || original != pair.Value)
                    throw new InvalidDataException("Invalid student identity record.");
            }

            if (answer.Current == null || answer.Scenes.Count != exam.Questions.Count || !answer.Scenes.ContainsKey(answer.Current))
                throw new InvalidDataException("Invalid question position or environment count.");
            var slots = new HashSet<string>(StringComparer.Ordinal);
            foreach (Question question in exam.Questions)
            {
                Scene scene;
                if (!answer.Scenes.TryGetValue(question.Id, out scene)) throw new InvalidDataException("Submission is missing a question environment.");
                CheckScene(scene);
                foreach (Part part in question.Parts) slots.Add(question.Id + "/" + part.Id);
            }
            foreach (var pair in answer.Text)
                if (!slots.Contains(pair.Key) || pair.Value == null || pair.Value.Length > 131072)
                    throw new InvalidDataException("Invalid written answer record.");
            foreach (Record record in answer.Events)
                if (record == null || String.IsNullOrEmpty(record.Kind) || String.IsNullOrEmpty(record.Time) || !ValidLocalTime(record.LocalTime, record.Time) ||
                    (!String.IsNullOrEmpty(record.Question) && !answer.Scenes.ContainsKey(record.Question)) ||
                    (!String.IsNullOrEmpty(record.Part) && !slots.Contains(record.Question + "/" + record.Part)))
                    throw new InvalidDataException("Invalid submission event record.");
        }

        private static Dictionary<string, string> ValidateIdentity(Exam exam, Dictionary<string, string> supplied)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (Field field in exam.Fields)
            {
                string value;
                if (!supplied.TryGetValue(field.Id, out value)) value = null;
                value = (value ?? String.Empty).Trim();
                if (value.Length > 240 || value.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0)
                    throw new InvalidDataException("A student information field is too long or contains an invalid character.");
                if (field.Required && value.Length == 0)
                    throw new InvalidDataException("Complete all required student information.");
                result.Add(field.Id, value);
            }
            foreach (string field in supplied.Keys)
                if (!result.ContainsKey(field)) throw new InvalidDataException("An identity field is not defined in this exam.");
            return result;
        }

        private static void CheckIdentity(Session session, Dictionary<string, string> supplied)
        {
            var normalized = ValidateIdentity(session.Exam, supplied);
            foreach (Field field in session.Exam.Fields)
            {
                if (!String.Equals(session.Data.Identity[field.Id], normalized[field.Id], StringComparison.Ordinal))
                    throw new InvalidDataException("The saved attempt in this directory belongs to a different identity.");
            }
        }

        private static Dictionary<string, string> CheckNewStorage(string packageDirectory, Session session, Dictionary<string, string> identity, string attempt)
        {
            var normalized = ValidateIdentity(session.Exam, identity);
            var storage = new StudentEnvironmentReport();
            StudentEnvironment.CheckStorage(storage, packageDirectory, session.WorkingDirectory,
                Path.GetFileName(session.StatePath), SecurePaths.AnswerName(session.Exam.Fields, normalized, attempt));
            if (!storage.Ready) throw new IOException(storage.ToDisplayText());
            return normalized;
        }

        private static Answer NewAttempt(Exam exam, Dictionary<string, string> identity, string attempt, DateTimeOffset localTime)
        {
            var answer = new Answer
            {
                ExamId = exam.Id, Attempt = attempt, Identity = identity,
                Started = Iso(localTime.UtcTicks), StartedLocal = LocalIso(localTime),
                Deadline = Iso(localTime.UtcTicks + TimeSpan.FromMinutes(exam.Minutes).Ticks),
                Current = exam.Questions[0].Id, Paper = exam
            };
            foreach (Question question in exam.Questions)
            {
                Scene scene = Json.Clone(question.Initial);
                Programs.SetDiskBaseline(scene, question.Initial);
                scene.Templates.AddRange(Json.Clone(exam.Templates));
                answer.Scenes.Add(question.Id, scene);
            }
            return answer;
        }

        private static StoredSession RecoverState(Session session, out bool backup)
        {
            try
            {
                StoredSession state = ReadState(session, session.StatePath, false);
                backup = false;
                return state;
            }
            catch (Exception ex)
            {
                if (!(ex is InvalidDataException || ex is FileNotFoundException || ex is EndOfStreamException)) throw;
                if (!File.Exists(session.StatePath + ".bak")) throw;
                backup = true;
                return ReadState(session, session.StatePath + ".bak", false);
            }
        }

        private static StoredSession ReadState(Session session, string path, bool sealedState)
        {
            byte[] frame = ReadFile(path, MaxPayload + 256);
            int headerLength;
            using (var reader = new BinaryReader(new MemoryStream(frame, false)))
            {
                CheckMagic(reader, StateMagic, "Checkpoint");
                if (!EqualBytes(ReadExact(reader, DigestLength), session.PackageId)) throw new InvalidDataException("The checkpoint belongs to a different exam.");
                if (ReadMode(reader) != sealedState) throw new InvalidDataException("Checkpoint type mismatch.");
                headerLength = (int)reader.BaseStream.Position;
            }
            byte[] decoded = Decrypt(frame, headerLength, session.StateSecret, "state", "Checkpoint authentication failed.");
            StoredSession state = Json.Parse<StoredSession>(Utf8.GetString(decoded));
            if (state == null || state.Elapsed < 0 || state.Elapsed > Duration(session) ||
                state.LocalUtc <= 0 || state.LocalUtc > DateTime.MaxValue.Ticks || state.Uptime < 0 ||
                state.Uptime > long.MaxValue / TimeSpan.TicksPerMillisecond ||
                state.NetworkUtc < 0 || state.NetworkUtc > DateTime.MaxValue.Ticks ||
                state.NetworkElapsed < 0 || state.NetworkElapsed > state.Elapsed)
                throw new InvalidDataException("Invalid checkpoint structure.");
            CheckAnswer(state.Data, session.Exam, sealedState);
            state.Data.Paper = session.Exam;
            return state;
        }

        private static byte[] StateFrame(Session session, bool sealedState)
        {
            byte[] header = Join(StateMagic, session.PackageId, ModeBytes(sealedState));
            return Encrypt(Utf8.GetBytes(Json.Dump(session.Stored)), header, session.StateSecret, "state");
        }

        private static bool CheckpointNeeded(Session session)
        {
            return session.NeedsSave || session.Data.Events.Count != session.LastSavedEvents;
        }

        private static void SaveState(Session session, bool keepBackup, string stage = "checkpoint")
        {
            session.NeedsSave = true;
            WriteSession(session, stage, delegate
            {
                WriteAtomic(session.StatePath, StateFrame(session, false), true, keepBackup ? null : session.StatePath + ".bak");
            });
            session.LastSavedElapsed = session.Stored.Elapsed;
            session.LastSavedEvents = session.Data.Events.Count;
            session.NeedsSave = false;
        }

        private static void WriteSession(Session session, string stage, Action write)
        {
            try
            {
                write();
                session.WriteFailed = false;
            }
            catch (Exception error)
            {
                if (!(error is IOException || error is UnauthorizedAccessException || error is InvalidDataException ||
                    error is InvalidOperationException || error is EncoderFallbackException)) throw;
                session.WriteFailed = true;
                throw new SessionWriteException(stage, error) { AnswerSealed = session.AnswerCommitted };
            }
        }

        private static void CheckOpen(Session session)
        {
            if (session.Lock == null) throw new ObjectDisposedException("Session");
        }

        private static void Release(Session session)
        {
            if (session.Lock != null)
            {
                session.Lock.Dispose();
                session.Lock = null;
            }
            if (session.StateSecret != null) Array.Clear(session.StateSecret, 0, session.StateSecret.Length);
        }

        private static string AnswerFileName(Session session, bool legacyCodeUnits = false)
        {
            return SecurePaths.AnswerName(session.Exam.Fields, session.Data.Identity, session.Data.Attempt, legacyCodeUnits);
        }

        private static byte[] AnswerFrame(Session session)
        {
            byte[] secret = RandomBytes(DigestLength);
            try
            {
                byte[] wrapped;
                using (var rsa = new RSACng())
                {
                    DecodeRsa(rsa, Convert.FromBase64String(session.PublicKey), false);
                    wrapped = rsa.Encrypt(secret, RSAEncryptionPadding.OaepSHA256);
                }
                byte[] header = Join(AnswerMagic, ModeBytes(session.Validation), session.PackageId, wrapped);
                return Encrypt(Utf8.GetBytes(Json.Dump(session.Data)), header, secret, "answer");
            }
            finally { Array.Clear(secret, 0, secret.Length); }
        }

        private static void Finalize(Session session, bool automatic, bool keepBackup = false)
        {
            // Keep accepted work recoverable if the machine stops before the seal is written.
            if (CheckpointNeeded(session)) SaveState(session, keepBackup);
            long requestedElapsed = session.Stored.Elapsed;
            long recoveredElapsed = FinishProbes(session);
            automatic = automatic || DeadlineAtRequest(session, requestedElapsed, recoveredElapsed);
            UpdateLocalTiming(session);
            DateTimeOffset localTime = ToLocalTime(session.Stored.LocalUtc);
            Event(session, "lifecycle", "submit", automatic ? "deadline" : "manual", localTime);
            session.Data.Submitted = Iso(localTime.UtcTicks);
            session.Data.SubmittedLocal = LocalIso(localTime);
            session.Data.Reason = automatic ? "deadline" : "manual";
            session.Stored.AnswerFile = AnswerFileName(session);
            CommitAnswer(session);
        }

        private static void CommitAnswer(Session session)
        {
            if (!session.AnswerCommitted)
            {
                if (!session.AnswerStaged)
                {
                    WriteSession(session, "seal-stage", delegate
                    {
                        if (session.PendingAnswerFrame == null)
                        {
                            CheckAnswer(session.Data, session.Exam, true);
                            session.PendingAnswerFrame = AnswerFrame(session);
                            session.Stored.AnswerDigest = Hex(Hash(session.PendingAnswerFrame));
                        }
                        WriteAtomic(session.StatePath + SecurePaths.PendingAnswer, session.PendingAnswerFrame, true, null);
                    });
                    session.AnswerStaged = true;
                    session.PendingAnswerFrame = null;
                }
                // The authenticated seal commits the staged frame. A resume can finish delivery.
                WriteSession(session, "seal-commit", delegate
                {
                    WriteAtomic(session.StatePath + ".seal", StateFrame(session, true), false, null);
                });
                session.AnswerCommitted = true;
            }
            WriteSession(session, "seal-delivery", delegate { EnsureAnswer(session); });
        }

        private static void EnsureAnswer(Session session)
        {
            if (session.AnswerPath != null && File.Exists(session.AnswerPath)) return;
            // Re-deliver old seals under the exact filename recorded by the original client.
            string storedName = session.Stored.AnswerFile;
            if ((storedName != AnswerFileName(session) && storedName != AnswerFileName(session, true)) ||
                String.IsNullOrEmpty(session.Stored.AnswerDigest)) throw new InvalidDataException("Invalid submission seal record.");
            string dir = Path.Combine(session.WorkingDirectory, "submitted");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, session.Stored.AnswerFile);
            if (File.Exists(path)) VerifyAnswerDigest(path, session.Stored.AnswerDigest);
            else
            {
                string archived = session.StatePath + SecurePaths.SealedAnswer;
                string staged = session.StatePath + SecurePaths.PendingAnswer;
                string source = File.Exists(archived) ? archived : staged;
                byte[] frame = VerifyAnswerDigest(source, session.Stored.AnswerDigest);
                if (source == staged) File.Move(staged, archived);
                WriteAtomic(path, frame, false, null);
            }
            session.AnswerPath = path;
        }

        internal static void SaveAnswerCopy(Session session, string destination)
        {
            if (!session.AnswerCommitted || session.AnswerPath == null)
                throw new InvalidOperationException("The submission has not finished sealing and delivery.");
            destination = Path.GetFullPath(destination);
            string archived = session.StatePath + SecurePaths.SealedAnswer;
            byte[] frame;
            try
            {
                frame = VerifyAnswerDigest(session.AnswerPath, session.Stored.AnswerDigest);
                if (String.Equals(destination, session.AnswerPath, StringComparison.OrdinalIgnoreCase)) return;
            }
            catch (Exception error)
            {
                if (!(error is IOException || error is UnauthorizedAccessException || error is InvalidDataException) ||
                    !File.Exists(archived)) throw;
                frame = VerifyAnswerDigest(archived, session.Stored.AnswerDigest);
            }
            // Even a short .examanswer name can be near the Windows path boundary.
            WriteAtomic(destination, frame, true, null, Path.GetRandomFileName().Replace(".", ""));
        }

        private static byte[] VerifyAnswerDigest(string path, string digest)
        {
            byte[] frame = ReadFile(path, MaximumAnswerFileBytes);
            if (!String.Equals(Hex(Hash(frame)), digest, StringComparison.Ordinal))
                throw new InvalidDataException("The submission file differs from its seal record. Keep the existing file for review.");
            return frame;
        }

        private static string Hex(byte[] bytes)
        {
            return BitConverter.ToString(bytes).Replace("-", String.Empty).ToLowerInvariant();
        }

        private static byte[] LengthBytes(int length)
        {
            return new[] { (byte)length, (byte)(length >> 8), (byte)(length >> 16), (byte)(length >> 24) };
        }

        private static bool PaperDigestMatches(Exam exam, byte[] expected)
        {
            if (EqualBytes(PaperDigest(exam), expected) || EqualBytes(PaperDigest(exam, true), expected))
                return true;

            // Some v1 readers serialize the Scene.Editor property first after it is accessed by reflection.
            // Recover the known Cwd-first paper layout without dropping any v1 question or scene fields.
            var questions = new List<Dictionary<string, object>>(exam.Questions.Count);
            foreach (Question question in exam.Questions)
            {
                Scene scene = question.Initial;
                questions.Add(new Dictionary<string, object> {
                    { "Id", question.Id }, { "Prompt", question.Prompt }, { "Bonus", question.Bonus },
                    { "Notes", question.Notes }, { "Parts", question.Parts },
                    { "Initial", new Dictionary<string, object> {
                        { "Cwd", scene.Cwd }, { "Files", scene.Files }, { "Env", scene.Env }, { "Trace", scene.Trace },
                        { "Machine", scene.Machine }, { "Templates", scene.Templates }, { "ExitCode", scene.ExitCode },
                        { "Mode", scene.Mode }, { "Editor", scene.Editor }
                    } }
                });
            }
            return EqualBytes(PaperDigest(exam, false, questions), expected) ||
                EqualBytes(PaperDigest(exam, true, questions), expected);
        }

        private static byte[] PaperDigest(Exam exam, bool legacyReportFirst = false,
            List<Dictionary<string, object>> legacyQuestions = null)
        {
            bool customDisplay = !exam.ShowPoints || exam.PreExamInstructions != Exam.Version1DefaultOpening;
            var record = Json.PaperRecord(exam, customDisplay);
            record["Fields"] = FieldRecords(exam.Fields, legacyReportFirst);
            if (legacyQuestions != null) record["Questions"] = legacyQuestions;
            return Hash(Utf8.GetBytes(Json.Dump(record)));
        }

        private static byte[] EncodeTeacherKey(RSACng rsa, bool validation, byte[] packageId, byte[] paperDigest)
        {
            byte[] key = EncodeRsa(rsa, true);
            try
            {
                byte[] frame = Join(KeyMagic, ModeBytes(validation), packageId, paperDigest, LengthBytes(key.Length), key);
                try { return Join(frame, Hash(frame)); }
                finally { Array.Clear(frame, 0, frame.Length); }
            }
            finally { Array.Clear(key, 0, key.Length); }
        }

        private static byte[] EncodeRsa(RSACng rsa, bool includePrivate)
        {
            RSAParameters key = rsa.ExportParameters(includePrivate);
            try
            {
                byte[][] parts = includePrivate
                    ? new[] { key.Modulus, key.Exponent, key.P, key.Q, key.DP, key.DQ, key.InverseQ, key.D }
                    : new[] { key.Modulus, key.Exponent };
                int length = sizeof(int) * parts.Length;
                foreach (byte[] part in parts) length += part.Length;
                using (var stream = new MemoryStream(length))
                using (var writer = new BinaryWriter(stream))
                {
                    try
                    {
                        foreach (byte[] part in parts)
                        {
                            writer.Write(part.Length);
                            writer.Write(part);
                        }
                        return stream.ToArray();
                    }
                    finally
                    {
                        if (includePrivate) Array.Clear(stream.GetBuffer(), 0, stream.Capacity);
                    }
                }
            }
            finally { if (includePrivate) ClearRsaPrivate(key); }
        }

        private static void DecodeRsa(RSACng rsa, byte[] encoded, bool includePrivate)
        {
            using (var reader = new BinaryReader(new MemoryStream(encoded, false)))
                DecodeRsa(rsa, reader, includePrivate);
        }

        private static void DecodeRsa(RSACng rsa, BinaryReader reader, bool includePrivate)
        {
            var key = new RSAParameters { Modulus = ReadRsaPart(reader), Exponent = ReadRsaPart(reader) };
            try
            {
                if (includePrivate)
                {
                    key.P = ReadRsaPart(reader);
                    key.Q = ReadRsaPart(reader);
                    key.DP = ReadRsaPart(reader);
                    key.DQ = ReadRsaPart(reader);
                    key.InverseQ = ReadRsaPart(reader);
                    key.D = ReadRsaPart(reader);
                }
                if (reader.BaseStream.Position != reader.BaseStream.Length || key.Modulus.Length != 3072 / 8)
                    throw new InvalidDataException("Invalid submission RSA key format.");
                rsa.ImportParameters(key);
            }
            finally { if (includePrivate) ClearRsaPrivate(key); }
        }

        private static void ClearRsaPrivate(RSAParameters key)
        {
            foreach (byte[] part in new[] { key.P, key.Q, key.DP, key.DQ, key.InverseQ, key.D })
                if (part != null) Array.Clear(part, 0, part.Length);
        }

        private static byte[] ReadRsaPart(BinaryReader reader)
        {
            int length = reader.ReadInt32();
            if (length <= 0 || length > 3072 / 8 || length > reader.BaseStream.Length - reader.BaseStream.Position)
                throw new InvalidDataException("Invalid submission RSA key length.");
            return ReadExact(reader, length);
        }

        private static long Duration(Session session)
        {
            return TimeSpan.FromMinutes(session.Exam.Minutes).Ticks;
        }

        internal static bool DeadlineAtRequest(Session session, long requestedElapsed, long recoveredElapsed)
        {
            return requestedElapsed + recoveredElapsed >= Duration(session);
        }

        private static string Iso(long ticks)
        {
            return new DateTime(ticks, DateTimeKind.Utc).ToString("o", CultureInfo.InvariantCulture);
        }

        private static DateTimeOffset ToLocalTime(long utcTicks)
        {
            return new DateTimeOffset(utcTicks, TimeSpan.Zero).ToLocalTime();
        }

        private static string LocalIso(DateTimeOffset localTime)
        {
            return localTime.ToString("o", CultureInfo.InvariantCulture);
        }

        private static void Event(Session session, string kind, string phase, string detail, long localUtc)
        {
            Event(session, kind, phase, detail, ToLocalTime(localUtc));
        }

        private static void Event(Session session, string kind, string phase, string detail, DateTimeOffset localTime)
        {
            session.Data.Events.Add(new Record
            {
                Time = Iso(localTime.UtcTicks), LocalTime = LocalIso(localTime), Kind = kind, Input = phase, Output = detail
            });
        }

        private static string ClockDelta(long ticks)
        {
            return TimeSpan.FromTicks(ticks).TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture);
        }

        private static void RecoverTiming(Session session, long now, long uptime)
        {
            long wall = now - session.Stored.LocalUtc;
            long monotonic = Math.Max(0, uptime - session.Stored.Uptime) * TimeSpan.TicksPerMillisecond;
            if (wall < 0 || Math.Abs(wall - monotonic) > ClockToleranceSeconds * TimeSpan.TicksPerSecond)
                Event(session, "clock-anomaly", "resume", "wall_seconds=" + ClockDelta(wall) + ", uptime_seconds=" + ClockDelta(monotonic), now);
            if (uptime < session.Stored.Uptime)
                Event(session, "clock-evidence", "resume", "system-uptime-restarted", now);
            session.Stored.Elapsed = Math.Min(Duration(session), session.Stored.Elapsed + Math.Max(wall, monotonic));
        }

        private static bool RefreshAndSeal(Session session)
        {
            if (!String.IsNullOrEmpty(session.Data.Submitted))
            {
                CommitAnswer(session);
                return true;
            }
            RefreshTiming(session);
            if (session.Stored.Elapsed < Duration(session)) return false;
            Finalize(session, true);
            return true;
        }

        private static void RefreshTiming(Session session)
        {
            UpdateLocalTiming(session);
            if (session.PendingProbe != null && session.PendingProbe.Task.IsCompleted)
                CollectProbe(session, session.Stored.Elapsed);
            if (session.PendingProbe == null && session.Stored.Elapsed - session.LastProbeElapsed >= ProbeInterval)
            {
                session.LastProbeElapsed = session.Stored.Elapsed;
                BeginProbe(session, "periodic", ToLocalTime(session.Stored.LocalUtc));
            }
        }

        private static void UpdateLocalTiming(Session session)
        {
            long now = DateTime.UtcNow.Ticks;
            long uptime = (long)GetTickCount64();
            long monotonic = Math.Max(0, uptime - session.LastUptime) * TimeSpan.TicksPerMillisecond;
            long wall = now - session.LastLocal;
            if (Math.Abs(wall - monotonic) > ClockToleranceSeconds * TimeSpan.TicksPerSecond)
                Event(session, "clock-anomaly", "active", "wall_seconds=" + ClockDelta(wall) + ", uptime_seconds=" + ClockDelta(monotonic), now);
            session.Stored.Elapsed = Math.Min(Duration(session), session.Stored.Elapsed + monotonic);
            session.LastLocal = session.Stored.LocalUtc = now;
            session.LastUptime = session.Stored.Uptime = uptime;
        }

        private static void BeginProbe(Session session, string phase, DateTimeOffset localTime)
        {
            if (!session.Exam.NetworkTime)
            {
                RecordNetworkSample(session, phase, new NetworkSample { Status = "disabled" }, localTime, session.Stored.Elapsed);
                return;
            }
            session.PendingProbe = new TimeProbe { Phase = phase, LocalTime = localTime, Task = StartNetworkProbe() };
        }

        private static Task<NetworkSample> StartNetworkProbe()
        {
            return Task.Run(() => ProbeNetwork(PreferredTimeEndpoint, BackupTimeEndpoint));
        }

        internal static async Task<NetworkSample> ProbeNetwork(Uri preferredEndpoint, Uri backupEndpoint)
        {
            using (var cancel = new CancellationTokenSource(NetworkBudgetMilliseconds))
            {
                try
                {
                    var preferred = ProbeHttps(preferredEndpoint, true, cancel.Token);
                    await Task.WhenAny(preferred, Task.Delay(BackupDelayMilliseconds, cancel.Token)).ConfigureAwait(false);
                    if (preferred.Status == TaskStatus.RanToCompletion && preferred.Result.Utc != 0) return preferred.Result;

                    var backup = ProbeHttps(backupEndpoint, false, cancel.Token);
                    Task<NetworkSample> first = await Task.WhenAny(preferred, backup).ConfigureAwait(false);
                    NetworkSample firstResult = await first.ConfigureAwait(false);
                    if (firstResult.Utc != 0) return firstResult;
                    NetworkSample secondResult = await (first == preferred ? backup : preferred).ConfigureAwait(false);
                    if (secondResult.Utc != 0) return secondResult;
                    return new NetworkSample
                    {
                        Status = cancel.IsCancellationRequested ? "timeout" : "unavailable",
                        Detail = firstResult.Source + "=" + firstResult.Status + ", " + secondResult.Source + "=" + secondResult.Status
                    };
                }
                finally { cancel.Cancel(); }
            }
        }

        internal static async Task<NetworkSample> ProbeHttps(Uri endpoint, bool useTimestampBody, CancellationToken cancel)
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            var request = (HttpWebRequest)WebRequest.Create(new UriBuilder(endpoint) { Query = "_=" + Guid.NewGuid().ToString("N") }.Uri);
            request.Method = "GET";
            request.AllowAutoRedirect = false;
            request.UseDefaultCredentials = false;
            request.Proxy = null;
            request.CookieContainer = null;
            request.CachePolicy = new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
            request.Headers[HttpRequestHeader.CacheControl] = "no-cache, no-store";
            request.Headers[HttpRequestHeader.Pragma] = "no-cache";
            request.KeepAlive = false;
            request.MaximumResponseHeadersLength = 16;
            var sample = new NetworkSample { Source = endpoint.Host };
            using (cancel.Register(request.Abort))
            {
                try
                {
                    using (var response = (HttpWebResponse)await request.GetResponseAsync().ConfigureAwait(false))
                    {
                        long responseUtc;
                        if (response.StatusCode != HttpStatusCode.OK || response.IsFromCache || CachedTimeResponse(response.Headers))
                            sample.Status = "cached-or-unexpected-response";
                        else if (!TryTimeDate(response.Headers[HttpResponseHeader.Date], out responseUtc))
                            sample.Status = "invalid-date";
                        else if (useTimestampBody)
                        {
                            using (Stream stream = response.GetResponseStream())
                            {
                                var bytes = new byte[MaximumTimeResponseBytes + 1];
                                int total = 0;
                                int count;
                                while (total < bytes.Length && (count = await stream.ReadAsync(bytes, total, bytes.Length - total, cancel).ConfigureAwait(false)) != 0)
                                    total += count;
                                if (total < bytes.Length && TryTimeBody(Utf8.GetString(bytes, 0, total), responseUtc, out responseUtc))
                                    sample.Utc = responseUtc;
                                else sample.Status = "invalid-timestamp";
                            }
                        }
                        else sample.Utc = responseUtc;

                        if (sample.Utc != 0)
                        {
                            sample.LocalTime = DateTimeOffset.Now;
                            sample.Uptime = (long)GetTickCount64();
                            sample.Status = "ok";
                        }
                    }
                }
                catch (WebException ex)
                {
                    if (ex.Response != null) ex.Response.Dispose();
                    sample.Status = "unavailable-" + ex.Status;
                }
                catch (IOException) { sample.Status = "response-read-failed"; }
                catch (DecoderFallbackException) { sample.Status = "invalid-timestamp"; }
                catch (OperationCanceledException) { sample.Status = "timeout"; }
                catch (ObjectDisposedException)
                {
                    if (!cancel.IsCancellationRequested) throw;
                    sample.Status = "timeout";
                }
                if (cancel.IsCancellationRequested)
                    sample.Status = "timeout";
                if (sample.Status != "ok") sample.Utc = 0;
                return sample;
            }
        }

        internal static bool CachedTimeResponse(WebHeaderCollection headers)
        {
            string cache = String.Join(" ", headers["X-Cache"], headers["CF-Cache-Status"], headers["Cache-Status"]);
            return headers["Age"] != null || cache.IndexOf("hit", StringComparison.OrdinalIgnoreCase) >= 0 ||
                cache.IndexOf("stale", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool TryTimeDate(string value, out long ticks)
        {
            DateTime parsed;
            ticks = 0;
            if (!DateTime.TryParseExact(value, "r", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out parsed) || parsed.Year < 2020 || parsed.Year >= 2100)
                return false;
            ticks = parsed.Ticks;
            return true;
        }

        private sealed class TimeReply
        {
            public string Api { get; set; }
            public string[] Ret { get; set; }
            public TimeValue Data { get; set; }
        }

        private sealed class TimeValue
        {
            public string T { get; set; }
        }

        internal static bool TryTimeBody(string body, long responseUtc, out long ticks)
        {
            ticks = 0;
            TimeReply reply;
            try { reply = Json.Parse<TimeReply>(body); }
            catch (ArgumentException) { return false; }
            catch (InvalidOperationException) { return false; }

            long milliseconds;
            if (reply == null || !String.Equals(reply.Api, "mtop.common.getTimestamp", StringComparison.OrdinalIgnoreCase) ||
                reply.Ret == null || reply.Ret.Length == 0 || reply.Ret[0] == null || !reply.Ret[0].StartsWith("SUCCESS::", StringComparison.Ordinal) ||
                reply.Data == null || !Int64.TryParse(reply.Data.T, NumberStyles.None, CultureInfo.InvariantCulture, out milliseconds) ||
                milliseconds < 0 || milliseconds > (DateTime.MaxValue.Ticks - UnixEpochTicks) / TimeSpan.TicksPerMillisecond)
                return false;
            long candidate = UnixEpochTicks + milliseconds * TimeSpan.TicksPerMillisecond;
            // A cache may refresh the HTTP Date while returning an old timestamp body.
            if (Math.Abs(candidate - responseUtc) > 2 * TimeSpan.TicksPerSecond) return false;
            ticks = candidate;
            return true;
        }

        private static string NetworkEvidence(NetworkSample sample)
        {
            if (sample.Utc == 0)
            {
                string failure = sample.Source == null ? sample.Status : sample.Source + " " + sample.Status;
                return sample.Detail == null ? failure : failure + " (" + sample.Detail + ")";
            }
            return sample.Source + " utc=" + Iso(sample.Utc) + ", local_offset_seconds=" + ClockDelta(sample.Utc - sample.LocalTime.UtcTicks);
        }

        private static long CollectProbe(Session session, long localElapsed)
        {
            TimeProbe probe = session.PendingProbe;
            session.PendingProbe = null;
            NetworkSample sample = ProbeResult(probe.Task);
            return RecordNetworkSample(session, probe.Phase, sample, probe.LocalTime, localElapsed);
        }

        internal static long RecordNetworkSample(Session session, string phase, NetworkSample sample, DateTimeOffset requestedAt, long localElapsed)
        {
            bool received = sample.Utc != 0;
            DateTimeOffset localTime = received ? sample.LocalTime : requestedAt;
            long offset = sample.Utc - localTime.UtcTicks;
            session.Data.Events.Add(new Record
            {
                Time = Iso(localTime.UtcTicks), LocalTime = LocalIso(localTime), Kind = "network-time", Input = phase,
                Output = NetworkEvidence(sample), NetworkSource = sample.Source, NetworkStatus = sample.Status,
                NetworkUtc = received ? Iso(sample.Utc) : null,
                NetworkOffsetSeconds = received ? TimeSpan.FromTicks(offset).TotalSeconds : (double?)null
            });
            if (!received) return 0;

            long lag = Math.Max(0, session.LastUptime - sample.Uptime) * TimeSpan.TicksPerMillisecond;
            long sampleElapsed = Math.Max(0, localElapsed - lag);
            if (Math.Abs(offset) > ClockToleranceSeconds * TimeSpan.TicksPerSecond)
                Event(session, "clock-anomaly", phase, "network_offset_seconds=" + ClockDelta(offset), localTime);
            // Probes started together may complete in the opposite order.
            if (sample.Uptime <= session.LastNetworkSampleUptime) return 0;
            long recoveredElapsed = 0;
            if (session.Stored.NetworkUtc != 0)
            {
                long remoteDelta = sample.Utc - session.Stored.NetworkUtc;
                if (remoteDelta <= 0)
                {
                    if (remoteDelta < 0) Event(session, "clock-anomaly", phase, "network-time-moved-backward", localTime);
                    return 0;
                }
                long remoteElapsed = session.Stored.NetworkElapsed + remoteDelta;
                if (session.NetworkRecoveryPending && remoteElapsed > sampleElapsed + ClockToleranceSeconds * TimeSpan.TicksPerSecond)
                {
                    recoveredElapsed = remoteElapsed - sampleElapsed;
                    session.Stored.Elapsed = Math.Min(Duration(session), localElapsed + recoveredElapsed);
                    Event(session, "clock-evidence", phase, "recovered_elapsed_seconds=" + ClockDelta(recoveredElapsed), localTime);
                }
                sampleElapsed = Math.Max(sampleElapsed, remoteElapsed);
            }
            session.NetworkRecoveryPending = false;
            session.LastNetworkSampleUptime = sample.Uptime;
            session.Stored.NetworkUtc = sample.Utc;
            session.Stored.NetworkElapsed = Math.Min(session.Stored.Elapsed, sampleElapsed);
            return recoveredElapsed;
        }

        private static NetworkSample ProbeResult(Task<NetworkSample> probe)
        {
            if (probe.Status == TaskStatus.RanToCompletion) return probe.Result;
            if (probe.IsFaulted) probe.Exception.Handle(ex => true);
            return new NetworkSample { Status = "unavailable" };
        }

        private static bool WaitForProbes(Task probes)
        {
            try { return probes.Wait(NetworkBudgetMilliseconds + 100); }
            catch (AggregateException) { return true; }
        }

        private static long CompleteProbe(Session session, string incompleteStatus, long localElapsed)
        {
            if (session.PendingProbe == null) return 0;
            TimeProbe probe = session.PendingProbe;
            if (probe.Task.IsCompleted) return CollectProbe(session, localElapsed);
            session.PendingProbe = null;
            RecordNetworkSample(session, probe.Phase, new NetworkSample { Status = incompleteStatus }, probe.LocalTime, localElapsed);
            probe.Task.ContinueWith(task => task.Exception.Handle(ex => true), TaskContinuationOptions.OnlyOnFaulted);
            return 0;
        }

        private static long FinishProbes(Session session)
        {
            long requestedElapsed = session.Stored.Elapsed;
            long requestedUptime = session.LastUptime;
            TimeProbe prior = session.PendingProbe;
            BeginProbe(session, "end", ToLocalTime(session.Stored.LocalUtc));
            TimeProbe end = session.PendingProbe;
            if (end == null) return 0;
            Task combined = prior == null ? (Task)end.Task : Task.WhenAll(prior.Task, end.Task);
            WaitForProbes(combined);
            UpdateLocalTiming(session);
            // Keep the uncapped local elapsed time for comparing to samples taken while waiting.
            long localElapsed = requestedElapsed + (session.LastUptime - requestedUptime) * TimeSpan.TicksPerMillisecond;
            session.PendingProbe = prior;
            long recovered = CompleteProbe(session, "submission-timeout", localElapsed);
            session.PendingProbe = end;
            return recovered + CompleteProbe(session, "submission-timeout", localElapsed + recovered);
        }

        private static byte[] RandomBytes(int count)
        {
            var result = new byte[count];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(result);
            return result;
        }

        private static byte[] Hash(byte[] data)
        {
            using (var sha = SHA256.Create()) return sha.ComputeHash(data);
        }

        private static byte[] Mac(byte[] key, byte[] data)
        {
            using (var hmac = new HMACSHA256(key)) return hmac.ComputeHash(data);
        }

        private static byte[] Mac(byte[] key, byte[] data, int count)
        {
            using (var hmac = new HMACSHA256(key)) return hmac.ComputeHash(data, 0, count);
        }

        private static byte[] PasswordKey(string password, byte[] salt)
        {
            if (string.IsNullOrEmpty(password)) throw new ArgumentException("Enter the exam password.");
            using (var derive = new Rfc2898DeriveBytes(password, salt, Iterations, HashAlgorithmName.SHA256))
                return derive.GetBytes(DigestLength);
        }

        private static byte[] Subkey(byte[] key, string purpose)
        {
            return Mac(key, Utf8.GetBytes("LinuxExam/v1/" + purpose));
        }

        private static bool EqualBytes(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            int difference = 0;
            for (int i = 0; i < a.Length; i++) difference |= a[i] ^ b[i];
            return difference == 0;
        }

        private static byte[] Join(params byte[][] arrays)
        {
            int total = 0;
            foreach (byte[] array in arrays) total = checked(total + array.Length);
            var result = new byte[total];
            int offset = 0;
            foreach (byte[] array in arrays)
            {
                Buffer.BlockCopy(array, 0, result, offset, array.Length);
                offset += array.Length;
            }
            return result;
        }

        private static byte[] ReadExact(BinaryReader reader, int count)
        {
            byte[] data = reader.ReadBytes(count);
            if (data.Length != count) throw new InvalidDataException("Unexpected end of file.");
            return data;
        }

        private static void CheckMagic(BinaryReader reader, byte[] magic, string name)
        {
            if (!EqualBytes(ReadExact(reader, magic.Length), magic))
                throw new InvalidDataException(name + "Unsupported format or version.");
        }

        private static bool ReadMode(BinaryReader reader)
        {
            byte mode = reader.ReadByte();
            if (mode > 1) throw new InvalidDataException("Invalid exam mode.");
            return mode == 1;
        }

        private static byte[] ModeBytes(bool validation)
        {
            return new[] { validation ? (byte)1 : (byte)0 };
        }

        private static byte[] ReadFile(string path, int maxSize)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var reader = new BinaryReader(stream))
            {
                if (stream.Length > maxSize) throw new InvalidDataException("File exceeds the size limit.");
                return ReadExact(reader, (int)stream.Length);
            }
        }

        private static byte[] Encrypt(byte[] plaintext, byte[] header, byte[] secret, string purpose)
        {
            if (plaintext.Length > MaxPayload) throw new InvalidDataException("Content exceeds the size limit.");
            byte[] iv = RandomBytes(IvLength);
            byte[] cipher = TransformPayload(plaintext, 0, plaintext.Length, iv, secret, purpose, true);
            byte[] frame;
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(header);
                writer.Write(iv);
                writer.Write(cipher.Length);
                writer.Write(cipher);
                frame = stream.ToArray();
            }
            return Join(frame, FrameTag(secret, purpose, frame, frame.Length));
        }

        private static void CheckCipherLength(BinaryReader reader, int trailingBytes)
        {
            int length = reader.ReadInt32();
            if (length < IvLength || length > MaxPayload + IvLength || length % IvLength != 0 ||
                reader.BaseStream.Length - reader.BaseStream.Position != length + DigestLength + trailingBytes)
                throw new InvalidDataException("Invalid encrypted record length.");
        }

        private static byte[] Decrypt(byte[] frame, int headerLength, byte[] secret, string purpose, string authenticationError)
        {
            using (var reader = new BinaryReader(new MemoryStream(frame, false)))
            {
                reader.BaseStream.Position = headerLength;
                byte[] iv = ReadExact(reader, IvLength);
                CheckCipherLength(reader, 0);
                int cipherOffset = (int)reader.BaseStream.Position;
                int tagOffset = frame.Length - DigestLength;
                reader.BaseStream.Position = tagOffset;
                byte[] tag = ReadExact(reader, DigestLength);
                if (!EqualBytes(tag, FrameTag(secret, purpose, frame, tagOffset)))
                    throw new InvalidDataException(authenticationError);
                return TransformPayload(frame, cipherOffset, tagOffset - cipherOffset, iv, secret, purpose, false);
            }
        }

        private static byte[] FrameTag(byte[] secret, string purpose, byte[] frame, int length)
        {
            byte[] key = Subkey(secret, purpose + "/authentication");
            try { return Mac(key, frame, length); }
            finally { Array.Clear(key, 0, key.Length); }
        }

        private static byte[] TransformPayload(byte[] data, int offset, int length, byte[] iv, byte[] secret, string purpose, bool encrypt)
        {
            byte[] key = Subkey(secret, purpose + "/encryption");
            try
            {
                using (var aes = Aes.Create())
                {
                    aes.Key = key;
                    aes.IV = iv;
                    aes.Mode = CipherMode.CBC;
                    aes.Padding = PaddingMode.PKCS7;
                    using (ICryptoTransform transform = encrypt ? aes.CreateEncryptor() : aes.CreateDecryptor())
                        return transform.TransformFinalBlock(data, offset, length);
                }
            }
            finally { Array.Clear(key, 0, key.Length); }
        }

        private static void WriteAtomic(string path, byte[] content, bool replace, string backup, string tempName = null)
        {
            string temp = Path.Combine(Path.GetDirectoryName(path), tempName ?? SecurePaths.AtomicName());
            bool created = false;
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    created = true;
                    stream.Write(content, 0, content.Length);
                    stream.Flush(true);
                }
                if (replace && File.Exists(path)) File.Replace(temp, path, backup, false);
                else File.Move(temp, path);
            }
            finally
            {
                if (created && File.Exists(temp)) File.Delete(temp);
            }
        }
    }
}
