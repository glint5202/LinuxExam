using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace LinuxExam
{
    internal static class SecurityChecks
    {
        private const string Password = "师生Submission安全检查-test-password";
        private const string Prompt = "Encrypted instructor-only question prompt.";
        private const string AnswerText = "Encrypted student-only response.";

        private static void Check(bool condition, string description)
        {
            if (!condition) throw new Exception(description);
        }

        private static void Reject<T>(Action action) where T : Exception
        {
            try { action(); }
            catch (T) { return; }
            throw new Exception("Expected " + typeof(T).Name);
        }

        private static byte[] Tamper(string path, bool fixChecksum)
        {
            byte[] data = File.ReadAllBytes(path);
            data[fixChecksum ? 8 : data.Length - 1] ^= 1;
            if (fixChecksum)
            {
                using (var sha = SHA256.Create())
                {
                    byte[] checksum = sha.ComputeHash(data, 0, data.Length - 32);
                    Buffer.BlockCopy(checksum, 0, data, data.Length - 32, 32);
                }
            }
            return data;
        }

        private static long Seconds(int count)
        {
            return count * TimeSpan.TicksPerSecond;
        }

        private static void CheckOriginalPaperDigest(Exam exam, string keyPath, bool customDisplay)
        {
            var fields = exam.Fields.Select(field => new Dictionary<string, object> {
                { "Id", field.Id }, { "Label", field.Label }, { "Required", field.Required },
                { "Filename", field.Filename }, { "Match", field.Match }, { "Report", field.Report }
            }).ToList();
            object original;
            if (customDisplay)
                original = new {
                    exam.Version, exam.Id, exam.Title, exam.Instructions, exam.Email, exam.Minutes,
                    Fields = fields, exam.Questions, exam.Templates, exam.NetworkTime, exam.ShowPoints, exam.PreExamInstructions
                };
            else
                original = new {
                    exam.Version, exam.Id, exam.Title, exam.Instructions, exam.Email, exam.Minutes,
                    Fields = fields, exam.Questions, exam.Templates, exam.NetworkTime
                };
            using (var sha = SHA256.Create())
            {
                byte[] expected = sha.ComputeHash(Encoding.UTF8.GetBytes(Json.Dump(original)));
                // The existing v1 key header has an 8-byte magic, a mode byte and a 32-byte package ID.
                byte[] recorded = File.ReadAllBytes(keyPath).Skip(41).Take(32).ToArray();
                Check(recorded.SequenceEqual(expected), "Paper digest must preserve the v1 field set and order");
            }
        }

        private static void CheckChangedPaperRejected(string package, string key, string work,
            Dictionary<string, string> identity, Action<Exam> change)
        {
            var session = Secure.Open(package, Password, identity, work, false);
            try
            {
                var paper = Json.Clone(session.Data.Paper);
                change(paper);
                session.Data.Paper = paper;
                string answer = Secure.Submit(session, false);
                try { Secure.ReadAnswer(answer, key); }
                catch (InvalidDataException error)
                {
                    Check(error.Message == "The exam archived in the submission does not match the teacher key.", "Changed paper must fail at its digest check");
                    return;
                }
                throw new Exception("A valid answer frame with a changed paper passed the paper digest check");
            }
            finally { Secure.Close(session); }
        }

        private static Session TimingFixture(long anchorUtc, int elapsedSeconds)
        {
            return new Session
            {
                Exam = new Exam { Minutes = 1, NetworkTime = true },
                LastUptime = 250000,
                NetworkRecoveryPending = true,
                Stored = new StoredSession
                {
                    Data = new Answer(), Elapsed = Seconds(elapsedSeconds), NetworkUtc = anchorUtc, NetworkElapsed = Seconds(10)
                }
            };
        }

        private static long ApplySample(Session session, string phase, long utc, int projectedSeconds, long uptime)
        {
            var local = new DateTimeOffset(utc, TimeSpan.Zero).ToOffset(TimeSpan.FromHours(8));
            var sample = new NetworkSample { Status = "ok", Source = "fixture", Utc = utc, LocalTime = local, Uptime = uptime };
            return Secure.RecordNetworkSample(session, phase, sample, local, Seconds(projectedSeconds));
        }

        private static void CheckDeferredClockRecovery()
        {
            long anchor = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;
            var periodic = TimingFixture(anchor, 20);
            var local = new DateTimeOffset(anchor, TimeSpan.Zero).ToOffset(TimeSpan.FromHours(8));
            Secure.RecordNetworkSample(periodic, "resume", new NetworkSample { Status = "timeout" }, local, Seconds(20));
            Record failed = periodic.Data.Events.Single();
            Check(failed.NetworkStatus == "timeout" && failed.NetworkSource == null && failed.NetworkUtc == null &&
                failed.NetworkOffsetSeconds == null && failed.LocalTime.EndsWith("+08:00", StringComparison.Ordinal),
                "Timeout retains local wall time and numeric timezone offset");
            ApplySample(periodic, "periodic", anchor, 20, 249000);
            ApplySample(periodic, "periodic", anchor - Seconds(1), 20, 249500);
            Check(periodic.NetworkRecoveryPending && periodic.Stored.NetworkUtc == anchor && periodic.Stored.Elapsed == Seconds(20),
                "Unavailable and older observations preserve the saved network comparison");
            Check(ApplySample(periodic, "periodic", anchor + Seconds(25), 20, 250000) == Seconds(15) &&
                !periodic.NetworkRecoveryPending && periodic.Stored.Elapsed == Seconds(35) && periodic.Stored.NetworkElapsed == Seconds(35),
                "First fresh periodic observation adds previously unobserved elapsed time");
            Check(ApplySample(periodic, "periodic", anchor + Seconds(35), 35, 250001) == 0 && periodic.Stored.Elapsed == Seconds(35),
                "Once reconciled, routine timing does not repeat a recovery correction");

            var afterDeadline = TimingFixture(anchor, 51);
            long recovered = ApplySample(afterDeadline, "end", anchor + Seconds(52), 51, 250000);
            Check(recovered == Seconds(11) && Secure.DeadlineAtRequest(afterDeadline, Seconds(49), recovered),
                "First successful end observation can establish that the submission was already due");

            var duringWait = TimingFixture(anchor, 50);
            recovered = ApplySample(duringWait, "end", anchor + Seconds(50), 50, 250000);
            Check(recovered == Seconds(10) && duringWait.Stored.Elapsed == Seconds(60) &&
                !Secure.DeadlineAtRequest(duringWait, Seconds(48), recovered),
                "A cutoff reached only while waiting remains a manually requested submission");

            var cappedWait = TimingFixture(anchor, 60);
            recovered = ApplySample(cappedWait, "end", anchor + Seconds(56), 61, 250000);
            Check(recovered == 0 && !Secure.DeadlineAtRequest(cappedWait, Seconds(59), recovered),
                "Comparison uses uncapped local time during the probe wait and preserves the existing tolerance");
        }

        private static void CheckTimeResponses()
        {
            var headers = new WebHeaderCollection();
            Check(!Secure.CachedTimeResponse(headers), "An unmarked time response may be used");
            headers["Age"] = "0";
            Check(Secure.CachedTimeResponse(headers), "Zero-age cache responses are rejected");
            headers.Remove("Age");
            headers["X-Cache"] = "TCP_HIT";
            Check(Secure.CachedTimeResponse(headers), "CDN cache hits are rejected");
            headers.Remove("X-Cache");
            headers["Cache-Status"] = "edge; fwd=stale";
            Check(Secure.CachedTimeResponse(headers), "Stale cache responses are rejected");

            long date = new DateTime(2026, 11, 27, 10, 48, 6, DateTimeKind.Utc).Ticks;
            long timestamp;
            const string valid = "{\"api\":\"mtop.common.getTimestamp\",\"ret\":[\"SUCCESS::OK\"],\"data\":{\"t\":\"1795776486720\"}}";
            Check(Secure.TryTimeBody(valid, date, out timestamp) && timestamp == date + 720 * TimeSpan.TicksPerMillisecond,
                "The response uses the service's millisecond Unix timestamp");
            Check(!Secure.TryTimeBody(valid, date + Seconds(30), out timestamp), "An old timestamp body with a refreshed Date is rejected");
            Check(!Secure.TryTimeBody(valid.Replace("SUCCESS::OK", "AUTH_REQUIRED"), date, out timestamp), "Service errors are rejected");
            Check(!Secure.TryTimeBody(valid.Replace("1795776486720", "9223372036854775807"), date, out timestamp), "Invalid timestamp range is rejected");
            Check(!Secure.TryTimeBody("{not json", date, out timestamp), "Malformed response data is rejected");

            // Keep a TCP listener open without replying to the TLS handshake.
            var stalled = new TcpListener(IPAddress.Loopback, 0);
            stalled.Start();
            try
            {
                int port = ((IPEndPoint)stalled.LocalEndpoint).Port;
                using (var cancel = new CancellationTokenSource(300))
                {
                    var pending = Secure.ProbeHttps(new Uri("https://127.0.0.1:" + port), false, cancel.Token);
                    Check(pending.Wait(1500) && pending.Result.Status == "timeout" && pending.Result.Utc == 0,
                        "A stalled HTTPS handshake is cancelled within the bounded wait");
                }
            }
            finally { stalled.Stop(); }
        }

        private static void CheckLocalTime(string local, string utc)
        {
            var parsed = DateTimeOffset.ParseExact(local, "o", CultureInfo.InvariantCulture);
            Check(local == parsed.ToString("o", CultureInfo.InvariantCulture) && DateTimeOffset.Parse(utc) == parsed,
                "A numeric timezone offset and UTC refer to the same instant");
        }

        private static NetworkSample CheckRealEndpoint(Uri endpoint, bool useTimestampBody)
        {
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            using (var cancel = new CancellationTokenSource(2000))
            {
                var probe = Secure.ProbeHttps(endpoint, useTimestampBody, cancel.Token);
                Check(probe.Wait(2200), "Direct HTTPS probe respected the deadline");
                NetworkSample sample = probe.Result;
                Check(sample.Status == "ok" && sample.Source == endpoint.Host, "Direct HTTPS time source failed: " + endpoint.Host + " " + sample.Status);
                var utc = new DateTimeOffset(sample.Utc, TimeSpan.Zero);
                Check((utc - sample.LocalTime).Duration() < TimeSpan.FromSeconds(5), "Direct HTTPS probe is not current on the test host");
                Console.WriteLine("Direct HTTPS {0} utc={1:o} local={2:o} elapsed_ms={3}", sample.Source, utc, sample.LocalTime, elapsed.ElapsedMilliseconds);
                return sample;
            }
        }

        private static void CheckRealFailover()
        {
            var stalled = new TcpListener(IPAddress.Loopback, 0);
            stalled.Start();
            try
            {
                int port = ((IPEndPoint)stalled.LocalEndpoint).Port;
                var elapsed = System.Diagnostics.Stopwatch.StartNew();
                var probe = Secure.ProbeNetwork(new Uri("https://127.0.0.1:" + port), Secure.BackupTimeEndpoint);
                Check(probe.Wait(2200) && probe.Result.Status == "ok" && probe.Result.Source == Secure.BackupTimeEndpoint.Host &&
                    (new DateTimeOffset(probe.Result.Utc, TimeSpan.Zero) - probe.Result.LocalTime).Duration() < TimeSpan.FromSeconds(5),
                    "A stalled primary probe falls back to live Tencent Cloud HTTPS time");
                Console.WriteLine("HTTPS failover {0} elapsed_ms={1}", probe.Result.Source, elapsed.ElapsedMilliseconds);
            }
            finally { stalled.Stop(); }
        }

        public static void Main(string[] args)
        {
            string root = args[0];
            if (args.Length == 2 && args[1] == "interrupted-child")
            {
                var childSession = Secure.Open(Path.Combine(root, "real", "exam.package"), Password,
                    new Dictionary<string, string> { { "id", "crash-fixture" } }, Path.Combine(root, "abrupt"), false);
                Runtime.Command(childSession, "p1", "echo checkpoint > saved.txt");
                // Only this synthetic child process exits, without running the close handler.
                Environment.Exit(19);
            }
            CheckDeferredClockRecovery();
            CheckTimeResponses();
            string formal = Path.Combine(root, "real");
            string validate = Path.Combine(root, "training");
            string work = Path.Combine(root, "work");
            var exam = new Exam { Id = "sample", Minutes = 1, NetworkTime = false };
            exam.Fields.Add(new Field { Id = "id", Label = "Student ID", Required = true, Match = true, Filename = true });
            var question = new Question { Id = "q1", Prompt = Prompt };
            question.Parts.Add(new Part { Id = "p1", Prompt = "shell or short answer" });
            question.Parts.Add(new Part { Id = "p2", Prompt = "explain the last command" });
            exam.Questions.Add(question);
            var identity = new Dictionary<string, string> { { "id", "../../含空格 : 数据*" } };
            var validationExam = Json.Clone(exam);
            validationExam.PreExamInstructions = "自定义Before you start";
            validationExam.ShowPoints = false;
            Secure.Publish(exam, Password, formal, false);
            Secure.Publish(validationExam, Password, validate, true);
            string package = Path.Combine(formal, "exam.package");
            string key = Path.Combine(formal, "teacher.key");
            string validationPackage = Path.Combine(validate, "exam.package");
            string validationKey = Path.Combine(validate, "teacher.key");
            CheckOriginalPaperDigest(exam, key, true);
            var legacy = Json.Clone(exam);
            legacy.PreExamInstructions = Exam.Version1DefaultOpening;
            var legacyDirectory = Path.Combine(root, "legacy-opening");
            Secure.Publish(legacy, Password, legacyDirectory, false);
            CheckOriginalPaperDigest(legacy, Path.Combine(legacyDirectory, "teacher.key"), false);
            CheckOriginalPaperDigest(validationExam, validationKey, true);

            Check(Secure.Fields(package).Single().Label == "Student ID", "Public fields preview");
            Check(!Secure.IsValidation(package) && Secure.IsValidation(validationPackage), "Public mode preview");
            Check(Secure.SelfCheck(package) == Secure.SelfCheck(validationPackage), "Student self-check wording is identical across package modes");
            List<Field> openingFields;
            bool openingValidation;
            string openingInstructions;
            Secure.ReadOpening(validationPackage, out openingFields, out openingValidation, out openingInstructions);
            Check(openingValidation && openingFields.Single().Id == "id" && openingInstructions == validationExam.PreExamInstructions,
                "Custom opening preview remains readable before decryption");
            Check(!Encoding.UTF8.GetString(File.ReadAllBytes(package)).Contains(Prompt), "Package leaks question");
            Reject<InvalidDataException>(() => Secure.Open(package, "wrong", identity, work, false));
            Reject<InvalidDataException>(() => Secure.Open(package, Password, identity, work, true));
            Reject<FileNotFoundException>(() => Secure.Resume(package, Password, identity, work, false));
            Check(!Directory.EnumerateFiles(work, "*.state").Any(), "A failed resume created a new attempt");
            string alteredPackage = Path.Combine(root, "tampered.package");
            File.WriteAllBytes(alteredPackage, Tamper(package, true));
            Check(Secure.IsValidation(alteredPackage), "Public checksum can be recomputed");
            Reject<InvalidDataException>(() => Secure.Open(alteredPackage, Password, identity, work, true));
            File.WriteAllBytes(alteredPackage, Tamper(package, false));
            Reject<InvalidDataException>(() => Secure.SelfCheck(alteredPackage));

            Session session = Secure.Open(package, Password, identity, work, false);
            string attempt = session.Data.Attempt;
            string state = session.StatePath;
            Reject<IOException>(() => Secure.Open(package, Password, identity, work, false));
            Runtime.WriteText(session, "p1", AnswerText);
            Runtime.Command(session, "p1", "touch /permissions; chmod 777 /permissions");
            using (var checkpointReader = new FileStream(state, FileMode.Open, FileAccess.Read, FileShare.Read))
                Reject<IOException>(() => Secure.Close(session, true));
            Runtime.Focus(session, true);
            Secure.Save(session);
            Secure.Close(session);
            Check(session.Data.Events.Count(r => r.Kind == "lifecycle" && r.Input == "close") == 1,
                "Closing after a temporary checkpoint write failure is recoverable");
            Check(!Encoding.UTF8.GetString(File.ReadAllBytes(state)).Contains(AnswerText), "State leaks response");
            Check(!Encoding.UTF8.GetString(File.ReadAllBytes(state)).Contains(identity["id"]), "State leaks identity");

            var wrongIdentity = new Dictionary<string, string> { { "id", "different" } };
            Reject<InvalidDataException>(() => Secure.Open(package, Password, wrongIdentity, work, false));
            File.WriteAllBytes(state, Tamper(state, false));
            Reject<InvalidDataException>(() => Secure.Resume(package, Password, wrongIdentity, work, false));
            Reject<InvalidDataException>(() => Secure.Resume(package, Password, new Dictionary<string, string>(), work, false));
            session = Secure.Resume(package, Password, identity, work, false);
            Check(session.Data.Attempt == attempt && session.Data.Text["q1/p1"] == AnswerText, "Authenticated backup recovery");
            Check(session.Data.Scenes["q1"].Files["/permissions"].Mode == "0777", "permission bits survive recovery");
            Check(session.Data.Events.Any(r => r.Kind == "state-recovered"), "Backup recovery evidence");
            Check(!Secure.Tick(session) && session.Remaining <= TimeSpan.FromMinutes(1), "Resumed timer remains live");
            session.LastProbeElapsed = session.Stored.Elapsed - TimeSpan.FromMinutes(1).Ticks;
            Check(!Secure.Tick(session), "The disabled periodic network check preserves active timing");
            string path = Secure.Submit(session, false);
            Check(Secure.Tick(session) && Secure.Submit(session, false) == path, "Finalization is idempotent");
            Check(Path.GetDirectoryName(path) == Path.Combine(work, "submitted") && Path.GetExtension(path) == ".examanswer", "Output directory and extension");
            Check(Path.GetFileName(path).StartsWith("含空格_数据_", StringComparison.Ordinal), "Sanitized configured filename fields");
            Check(!Encoding.UTF8.GetString(File.ReadAllBytes(path)).Contains(AnswerText), "Answer leaks response");
            Answer decoded = Secure.ReadAnswer(path, key);
            Check(decoded.Scenes["q1"].Files["/permissions"].Mode == "0777" &&
                Shell.Run(decoded.Scenes["q1"], "ls -l /permissions").StartsWith("-rwxrwxrwx"), "sealed file mode matches student listing");
            Check(decoded.Text["q1/p1"] == AnswerText && decoded.Paper.Questions.Single().Prompt == Prompt, "Teacher decrypts answer and paper");
            CheckChangedPaperRejected(package, key, Path.Combine(root, "changed-field"), identity,
                p => p.Questions[0].Prompt += " changed");
            CheckChangedPaperRejected(package, key, Path.Combine(root, "changed-array"), identity,
                p => p.Questions[0].Parts.Reverse());
            string otherFormal = Path.Combine(root, "other-formal");
            Secure.Publish(exam, Password, otherFormal, false);
            Check(!File.ReadAllBytes(package).SequenceEqual(File.ReadAllBytes(Path.Combine(otherFormal, "exam.package"))),
                "Publishing the same paper and password creates a distinct exam package");
            Reject<InvalidDataException>(() => Secure.ReadAnswer(path, Path.Combine(otherFormal, "teacher.key")));
            Record command = decoded.Events.Single(r => r.Kind == "command");
            Check(command.Question == "q1" && command.Part == "p1" && command.Status == 0 &&
                command.Input == "touch /permissions; chmod 777 /permissions" && command.Time.EndsWith("Z", StringComparison.Ordinal),
                "Committed command carries the original routing, input, result and UTC timestamp");
            CheckLocalTime(command.LocalTime, command.Time);
            CheckLocalTime(decoded.StartedLocal, decoded.Started);
            CheckLocalTime(decoded.SubmittedLocal, decoded.Submitted);
            foreach (string phase in new[] { "start", "resume", "periodic", "end" })
            {
                Record disabled = decoded.Events.Single(r => r.Kind == "network-time" && r.Input == phase);
                Check(disabled.Output == "disabled" && disabled.NetworkStatus == "disabled" && disabled.NetworkSource == null &&
                    disabled.NetworkUtc == null && disabled.NetworkOffsetSeconds == null, "Network opt-out records local evidence for " + phase);
                CheckLocalTime(disabled.LocalTime, disabled.Time);
            }
            Reject<InvalidDataException>(() => Secure.ReadAnswer(path, validationKey));
            string alteredAnswer = Path.Combine(root, "tampered.examanswer");
            File.WriteAllBytes(alteredAnswer, Tamper(path, false));
            Reject<InvalidDataException>(() => Secure.ReadAnswer(alteredAnswer, key));
            byte[] shortenedAnswer = File.ReadAllBytes(path);
            Array.Resize(ref shortenedAnswer, shortenedAnswer.Length - 1);
            File.WriteAllBytes(alteredAnswer, shortenedAnswer);
            Reject<InvalidDataException>(() => Secure.ReadAnswer(alteredAnswer, key));
            Secure.Close(session);

            File.Copy(state + ".bak", state, true);
            byte[] immutableAnswer = File.ReadAllBytes(path);
            File.Delete(path);
            File.Move(state + ".sealed-answer", state + ".pending-answer");
            session = Secure.Resume(package, Password, identity, work, false);
            Check(Secure.Tick(session) && File.Exists(state + ".sealed-answer") && File.ReadAllBytes(path).SequenceEqual(immutableAnswer),
                "Delivery interrupted after seal recovers the same attachment and prevents state rollback");
            Secure.Close(session);
            File.Move(state + ".seal", state + ".seal.saved");
            Reject<InvalidDataException>(() => Secure.Open(package, Password, identity, work, false));
            Check(File.ReadAllBytes(path).SequenceEqual(immutableAnswer), "A missing seal leaves the archived attachment intact");
            File.Move(state + ".seal.saved", state + ".seal");

            string expiry = Path.Combine(root, "expiry");
            session = Secure.Open(validationPackage, Password, identity, expiry, true);
            session.Stored.Elapsed = TimeSpan.FromSeconds(59).Ticks;
            Secure.Close(session);
            Reject<InvalidDataException>(() => Secure.Open(validationPackage, Password, wrongIdentity, expiry, true));
            Reject<InvalidDataException>(() => Secure.Resume(validationPackage, Password, new Dictionary<string, string>(), expiry, true));
            Thread.Sleep(1250);
            session = Secure.Resume(validationPackage, Password, identity, expiry, true);
            Check(Secure.Tick(session) && session.Data.Reason == "deadline" && File.Exists(session.AnswerPath), "Elapsed closed time causes automatic submission");
            Answer validationAnswer = Secure.ReadAnswer(session.AnswerPath, validationKey);
            Check(validationAnswer.ExamId == exam.Id && !validationAnswer.Paper.ShowPoints &&
                validationAnswer.Paper.PreExamInstructions == validationExam.PreExamInstructions, "Validation key can open its own answer and custom paper");
            Reject<InvalidDataException>(() => Secure.ReadAnswer(session.AnswerPath, key));
            Secure.Close(session);
            Reject<InvalidDataException>(() => Secure.Resume(validationPackage, Password, wrongIdentity, expiry, true));
            Reject<InvalidDataException>(() => Secure.Open(validationPackage, Password, new Dictionary<string, string>(), expiry, true));
            var childInfo = new System.Diagnostics.ProcessStartInfo {
                FileName = System.Reflection.Assembly.GetExecutingAssembly().Location,
                Arguments = "\"" + root + "\" interrupted-child", UseShellExecute = false, CreateNoWindow = true
            };
            using (var child = System.Diagnostics.Process.Start(childInfo))
            {
                if (!child.WaitForExit(30000)) { child.Kill(); throw new TimeoutException("Crash fixture did not finish"); }
                Check(child.ExitCode == 19, "Unexpected crash fixture exit");
            }
            var interruptedIdentity = new Dictionary<string, string> { { "id", "crash-fixture" } };
            var recovered = Secure.Resume(package, Password, interruptedIdentity, Path.Combine(root, "abrupt"), false);
            Check(recovered.Data.Scenes["q1"].Files["/saved.txt"].Text.Trim() == "checkpoint", "Committed command survived abrupt exit");
            recovered.LastLocal = DateTime.UtcNow.AddMinutes(2).Ticks;
            Secure.Tick(recovered);
            Check(recovered.Data.Events.Any(item => item.Kind == "clock-anomaly"), "Clock rollback noted");
            recovered.LastUptime -= 70000;
            Check(Secure.Tick(recovered) && recovered.Data.Reason == "deadline", "Elapsed uptime across simulated sleep seals answer");
            Secure.Close(recovered);
            Console.WriteLine("security checks passed");

            if (args.Length > 1 && args[1] == "network")
            {
                var primary = CheckRealEndpoint(Secure.PreferredTimeEndpoint, true);
                var backup = CheckRealEndpoint(Secure.BackupTimeEndpoint, false);
                Thread.Sleep(1100);
                Check(CheckRealEndpoint(Secure.PreferredTimeEndpoint, true).Utc > primary.Utc, "Primary time advances across unique requests");
                Check(CheckRealEndpoint(Secure.BackupTimeEndpoint, false).Utc > backup.Utc, "Backup HTTP Date advances across unique requests");
                CheckRealFailover();
                exam.NetworkTime = true;
                exam.Minutes = 3;
                string online = Path.Combine(root, "online");
                Secure.Publish(exam, Password, online, true);
                string onlinePackage = Path.Combine(online, "exam.package");
                session = Secure.Open(onlinePackage, Password, identity, online, true);
                Secure.Close(session);
                session = Secure.Resume(onlinePackage, Password, identity, online, true);
                var wait = System.Diagnostics.Stopwatch.StartNew();
                while (!session.Data.Events.Any(record => record.Kind == "network-time" && record.Input == "periodic") &&
                    wait.Elapsed < TimeSpan.FromSeconds(75))
                {
                    Thread.Sleep(200);
                    Secure.Tick(session);
                }
                string submission = Secure.Submit(session, false);
                var onlineAnswer = Secure.ReadAnswer(submission, Path.Combine(online, "teacher.key"));
                var timeRecords = onlineAnswer.Events.Where(record => record.Kind == "network-time").ToArray();
                Check(new[] { "start", "resume", "periodic", "end" }.All(phase => timeRecords.Any(record => record.Input == phase)),
                    "The submitted attachment records all four time checks regardless of connectivity");
                DateTimeOffset sealedAt = DateTimeOffset.Parse(onlineAnswer.Submitted);
                Check(timeRecords.All(record => DateTimeOffset.Parse(record.Time) <= sealedAt),
                    "Network evidence collected at submission predates the sealing timestamp");
                foreach (Record record in timeRecords)
                {
                    CheckLocalTime(record.LocalTime, record.Time);
                    Check(record.NetworkStatus == "ok" && !String.IsNullOrEmpty(record.NetworkSource) &&
                        record.NetworkOffsetSeconds.HasValue && Math.Abs(record.NetworkOffsetSeconds.Value) < 5,
                        "The live network probe records the selected time source, status and offset");
                    Check(Math.Abs((DateTimeOffset.Parse(record.NetworkUtc) - DateTimeOffset.Parse(record.Time)).TotalSeconds -
                        record.NetworkOffsetSeconds.Value) < 0.000001, "The persisted offset corresponds to both recorded timestamps");
                    Console.WriteLine("Network {0} {1} local={2}", record.Input, record.Output, record.LocalTime);
                }
                Secure.Close(session);
            }
        }
    }
}
