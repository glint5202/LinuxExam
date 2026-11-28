using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace LinuxExam
{
    internal static class SessionPersistenceChecks
    {
        private const string Password = "session-persistence-test";

        private static void Check(bool condition, string description)
        {
            if (!condition) throw new Exception(description);
        }

        private static SessionWriteException Blocked(Action action, string stage, bool applied)
        {
            try { action(); }
            catch (SessionWriteException error)
            {
                Check(error.Stage == stage && error.OperationApplied == applied,
                    "Expected " + stage + " / applied=" + applied + "; got " + error.Stage + " / applied=" + error.OperationApplied);
                return error;
            }
            throw new Exception("Expected a write failure in " + stage);
        }

        private static FileStream BlockCheckpoint(Session session)
        {
            return new FileStream(session.StatePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        }

        private static int Lifecycle(Session session, string phase)
        {
            return session.Data.Events.Count(item => item.Kind == "lifecycle" && item.Input == phase);
        }

        private static void CheckWorkspace(string root, string package, string key, Dictionary<string, string> identity)
        {
            string work = Path.Combine(root, "workspace");
            string append = "echo once >> /once.txt";
            Session session = Secure.Open(package, Password, identity, work, true);
            using (BlockCheckpoint(session))
            {
                var failed = Blocked(() => Runtime.Command(session, "p1", append), "checkpoint", true);
                Check(!failed.OperationPersisted && failed.Output == "", "Applied command retains its reply and remains uncommitted");
                Blocked(() => Runtime.Command(session, "p1", append), "checkpoint", false);
                Check(session.Data.Scenes["q1"].Files["/once.txt"].Text == "once\n", "A failed preflight did not append");
                Check(session.Data.Events.Count(record => record.Input == append) == 1, "An accepted command was recorded once");
            }
            Check(!Secure.Tick(session) && !session.NeedsSave && !session.WriteFailed, "Tick saved the original command without replay");
            using (BlockCheckpoint(session))
            {
                Blocked(() => Runtime.WriteText(session, "p1", "accepted text"), "checkpoint", true);
                Blocked(() => Runtime.Select(session, "q2"), "checkpoint", false);
            }
            Check(!Secure.Tick(session) && session.Data.Current == "q1", "Tick saved text without selecting another question");
            using (BlockCheckpoint(session))
            {
                Blocked(() => Runtime.Select(session, "q2"), "checkpoint", true);
                Blocked(() => Secure.Close(session, true), "close-checkpoint", false);
                Check(Lifecycle(session, "close") == 0, "A failed close did not leave a duplicate event");
            }
            Secure.Close(session, true);
            session = Secure.Resume(package, Password, identity, work, true);
            Check(session.Data.Current == "q2" && session.Data.Text["q1/p1"] == "accepted text" && Lifecycle(session, "close") == 1 &&
                session.Data.Scenes["q1"].Files["/once.txt"].Text == "once\n", "Resume recovered accepted commands, text and selection");

            Runtime.Command(session, "", "vim /edited.txt");
            string output;
            using (BlockCheckpoint(session))
            {
                var failed = Blocked(() => Runtime.Keys(session, "", "iabc"), "checkpoint", true);
                output = failed.Output;
                Blocked(() => Runtime.Keys(session, "", "abc"), "checkpoint", false);
                Check(output.Contains("abc") && session.Data.Scenes["q2"].Editor["buffer"] == "abc",
                    "Vim retains its live viewport and one set of accepted keys");
            }
            Secure.Tick(session);
            string refused = Runtime.Keys(session, "", "<Esc>:q<Enter>");
            Check(refused.Contains("E37"), "The live view contains the refused quit");
            string failedWrite = Runtime.Keys(session, "", ":w /missing/file<Enter>");
            Check(failedWrite.Contains("/missing"), "The live view contains the failed write");
            string query = Runtime.Keys(session, "", ":set number nu?<Enter>");
            Check(query.EndsWith("  number", StringComparison.Ordinal), "The live view contains the option result");
            const string mixedInput = ":set nonumber number?<Enter>$/abc<Enter>N:nocommand<Enter>/not-found<Enter>:set nu? badoption<Enter>h";
            Runtime.Keys(session, "", mixedInput);
            Runtime.Keys(session, "", "l");
            Runtime.Keys(session, "", "l");
            Runtime.Keys(session, "", ":x<Enter>");
            Runtime.Command(session, "", "vim /edited.txt");
            long? savedOrder = session.Data.Scenes["q2"].Files["/edited.txt"].ModifiedOrder;
            Runtime.Keys(session, "", "ZZ");
            Runtime.Command(session, "", "vim /never-created.txt");
            Runtime.Keys(session, "", ":x<Enter>");
            var keys = session.Data.Events.Where(item => item.Kind == "keys").ToArray();
            Check(keys.Length == 10 && keys.All(item => item.Question == "q2" && item.Time != "" && item.LocalTime != "") &&
                  keys[0].Input == "iabc" && keys[0].VimActions == null && keys[0].Output == "" &&
                  keys[1].Status == 1 && keys[1].VimActions.Single().Action == "exit" &&
                  keys[2].Status == 1 && keys[2].VimActions.Single().Action == "write", "Vim retains short quit and write errors");
            Check(keys[3].Status == 0 && keys[3].VimActions.Single().Action == "option" && keys[3].Output == "  number",
                  "A successful query retains the short answer");
            Check(keys[4].Input == mixedInput && keys[4].Status == 1 &&
                  keys[4].VimActions.Select(item => item.Action).SequenceEqual(new[] { "option", "search", "search", "command", "search", "option", "option" }) &&
                  keys[4].VimActions.Select(item => item.Status).SequenceEqual(new[] { 0, 0, 0, 1, 1, 0, 1 }) &&
                  keys[4].Output == "nonumber\nsearch hit BOTTOM, continuing at TOP\nsearch hit TOP, continuing at BOTTOM\n" +
                      "E492: Not an editor command: nocommand\nE486: Pattern not found: not-found\nnonumber\nE518: Unknown option: badoption",
                  "One batch retains success and error messages in their original order");
            Check(keys.Skip(5).Take(2).All(item => item.Input == "l" && item.Status == 0 && item.VimActions == null && item.Output == ""),
                  "Repeated movement keys do not replay prior feedback or record screenshots");
            var scene = session.Data.Scenes["q2"];
            Check(keys[7].Status == 0 && keys[7].VimActions.Single().Action == "write-exit" &&
                  scene.Files["/edited.txt"].Text == "abc\n", "A dirty :x records the actual write and exit");
            Check(keys.Skip(8).All(item => item.Status == 0 && item.VimActions.Single().Action == "exit" && item.Output == "Exited Vim.") &&
                  scene.Files["/edited.txt"].ModifiedOrder == savedOrder && !scene.Files.ContainsKey("/never-created.txt"),
                  "Clean exits neither create nor rewrite a file");

            Directory.CreateDirectory(session.StatePath + ".pending-answer");
            Blocked(() => Secure.Submit(session, false), "seal-stage", true);
            Check(Lifecycle(session, "submit") == 1 && session.Data.Reason == "manual", "The first submission request owns the seal");
            Directory.Delete(session.StatePath + ".pending-answer");
            Directory.CreateDirectory(session.StatePath + ".seal");
            Blocked(() => Secure.Submit(session, true), "seal-commit", true);
            var frame = File.ReadAllBytes(session.StatePath + ".pending-answer");
            Blocked(() => Runtime.Command(session, "", append), "seal-commit", false);
            Check(frame.SequenceEqual(File.ReadAllBytes(session.StatePath + ".pending-answer")) &&
                  Lifecycle(session, "submit") == 1 && session.Data.Reason == "manual", "A blocked seal reuses the same frame and submission");

            Directory.Delete(session.StatePath + ".seal");
            string submitted = Path.Combine(work, "submitted");
            File.WriteAllText(submitted, "block delivery");
            var delivery = Blocked(() => Secure.Close(session, true), "seal-delivery", false);
            Check(delivery.AnswerSealed && session.Lock != null, "A blocked window close retained its session and the durable seal");
            var seal = File.ReadAllBytes(session.StatePath + ".seal");
            Secure.ReleaseSession(session);
            File.Delete(submitted);
            session = Secure.Resume(package, Password, identity, work, true);
            string answer = Secure.Submit(session, true);
            Check(frame.SequenceEqual(File.ReadAllBytes(answer)) && seal.SequenceEqual(File.ReadAllBytes(session.StatePath + ".seal")) &&
                  Lifecycle(session, "submit") == 1 && session.Data.Reason == "manual", "Resume delivered the existing seal unchanged");
            var sealedKeys = Secure.ReadAnswer(answer, key).Events.Where(item => item.Kind == "keys").ToArray();
            Check(Json.Dump(sealedKeys) == Json.Dump(keys), "Sealed records contain all Vim keys and their outcomes");
            CheckAnswerCopies(session, frame, root);
            Secure.Close(session);
        }

        private static void CheckAnswerCopies(Session session, byte[] frame, string root)
        {
            string copy = Path.Combine(root, "another.examanswer");
            string delivered = session.AnswerPath;
            string archived = session.StatePath + SecurePaths.SealedAnswer;
            File.Delete(delivered);
            Secure.SaveAnswerCopy(session, copy);
            Check(File.ReadAllBytes(copy).SequenceEqual(frame) && !File.Exists(delivered),
                  "Save As recovers the sealed bytes after the delivered attachment is moved");
            Secure.SaveAnswerCopy(session, delivered);
            Check(File.ReadAllBytes(delivered).SequenceEqual(frame), "The original filename can be restored");
            File.WriteAllText(delivered, "damaged delivered copy");
            Secure.SaveAnswerCopy(session, copy);
            Check(File.ReadAllBytes(copy).SequenceEqual(frame) && File.ReadAllText(delivered) == "damaged delivered copy",
                  "Save As verifies the delivered copy and preserves it when saving elsewhere");
            File.WriteAllText(archived, "damaged archive");
            File.WriteAllText(copy, "prior destination");
            bool rejected = false;
            try { Secure.SaveAnswerCopy(session, copy); }
            catch (InvalidDataException) { rejected = true; }
            Check(rejected && File.ReadAllText(copy) == "prior destination", "Two damaged sources cannot overwrite the destination");
            File.WriteAllBytes(archived, frame);
            Secure.SaveAnswerCopy(session, delivered);
        }

        private static void CheckDeadline(string root, string package, string key, Dictionary<string, string> identity)
        {
            string work = Path.Combine(root, "deadline");
            Session session = Secure.Open(package, Password, identity, work, true);
            Runtime.Command(session, "", "vim /max.txt");
            string overflow = Runtime.Keys(session, "", "Aextra");
            var limit = session.Data.Events.Last();
            Check(overflow.Contains("limit") && limit.VimActions.Single().Action == "edit" && limit.Status == 1 &&
                session.Data.Scenes["q1"].Editor["buffer"].Length == 159999, "Vim edit limits retain visible and recorded feedback");
            Runtime.Keys(session, "", "<Esc>:q!<Enter>");
            using (BlockCheckpoint(session))
            {
                Blocked(() => Runtime.Command(session, "", "echo deadline >> /expiration.txt"), "checkpoint", true);
                session.Stored.Elapsed = TimeSpan.FromMinutes(session.Exam.Minutes).Ticks;
                Blocked(() => Secure.Tick(session), "checkpoint", false);
                Check(session.Remaining == TimeSpan.Zero && session.Data.Submitted == null, "Deadline still runs while a checkpoint is blocked");
            }
            Check(Secure.Tick(session) && session.Data.Reason == "deadline" && Lifecycle(session, "submit") == 1,
                "Deadline sealed once after the accepted operation reached disk");
            var answer = Secure.ReadAnswer(session.AnswerPath, key);
            Check(answer.Scenes["q1"].Files["/expiration.txt"].Text == "deadline\n", "Deadline seal includes the accepted command");
            Secure.Close(session);
        }

        private static Dictionary<string, object> InvokeCli(string executable, string requestPath, int exitCode, object[] actions)
        {
            File.WriteAllText(requestPath, Json.Dump(new { Password = Password, Actions = actions }), new UTF8Encoding(false));
            var start = new ProcessStartInfo(executable, "session --request \"" + requestPath + "\"")
            {
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, CreateNoWindow = true
            };
            using (var child = Process.Start(start))
            {
                var standard = child.StandardOutput.ReadToEndAsync();
                var error = child.StandardError.ReadToEndAsync();
                Check(child.WaitForExit(20000), "CLI exited after session request");
                Check(child.ExitCode == exitCode, "Expected CLI exit " + exitCode + " but got " + child.ExitCode + ": " + error.Result);
                return Json.Parse<Dictionary<string, object>>(exitCode == 0 ? standard.Result : error.Result);
            }
        }

        private static void CheckCli(string root, string executable, string package, string key, Dictionary<string, string> identity)
        {
            string work = Path.Combine(Path.GetDirectoryName(executable), "data");
            string request = Path.Combine(root, "request.json");
            var session = Secure.Open(package, Password, identity, work, true);
            string attempt = session.Data.Attempt;
            string staged = session.StatePath + ".pending-answer";
            Secure.Close(session);
            Directory.CreateDirectory(staged);
            const string accepted = "echo accepted >> /cli.txt";
            const string skipped = "echo skipped >> /cli.txt";
            var error = InvokeCli(executable, request, 1, new object[]
            {
                new { Op = "command", Value = accepted }, new { Op = "submit" }, new { Op = "command", Value = skipped }
            });
            var persistence = (Dictionary<string, object>)error["persistence"];
            Check((string)persistence["stage"] == "seal-stage" && (string)persistence["attempt"] == attempt &&
                (int)persistence["actionIndex"] == 2 && (int)persistence["completedActions"] == 1 &&
                (bool)persistence["operationApplied"] && !(bool)persistence["operationPersisted"] &&
                !(bool)persistence["answerSealed"] && (bool)persistence["retried"],
                "CLI distinguishes the accepted but unsealed submit request from completed actions");
            Directory.Delete(staged);
            var resumed = InvokeCli(executable, request, 0, new object[] { new { Op = "history" }, new { Op = "submit" } });
            var result = (Dictionary<string, object>)resumed["result"];
            var answer = Secure.ReadAnswer((string)result["answerPath"], key);
            Check(answer.Attempt == attempt && answer.Scenes["q1"].Files["/cli.txt"].Text == "accepted\n" &&
                answer.Events.Count(item => item.Input == accepted) == 1 &&
                !answer.Events.Any(item => item.Input == skipped) &&
                answer.Events.Count(item => item.Kind == "lifecycle" && item.Input == "submit") == 1,
                "Resumed CLI seal includes only the already-committed command, once");
        }

        public static void Main(string[] args)
        {
            var nameFields = new[] { new Field { Id = "name", Filename = true } };
            var studentName = new Dictionary<string, string> { { "name", "\U00020BB7明" } };
            Check(SecurePaths.AnswerName(nameFields, studentName, "id") == "\U00020BB7明_id.examanswer" &&
                  SecurePaths.AnswerName(nameFields, studentName, "id", true) == "明_id.examanswer",
                  "New filenames preserve supplementary ideographs and old seals keep their original name");
            studentName["name"] = new string('a', 69) + "\U00020BB7";
            Check(SecurePaths.AnswerName(nameFields, studentName, "id") == new string('a', 69) + "_id.examanswer",
                  "Filename prefix length is bounded without splitting a supplementary character");
            string root = args[0];
            string publication = Path.Combine(root, "package");
            var exam = new Exam { Id = "session-persistence", Title = "Session persistence", Minutes = 10, NetworkTime = false };
            exam.Questions.Add(new Question { Id = "q1", Prompt = "First" });
            exam.Questions[0].Parts.Add(new Part { Id = "p1", Prompt = "Text" });
            exam.Questions[0].Initial.Files["/max.txt"] = new Node { Text = new string('a', 159999) };
            exam.Questions.Add(new Question { Id = "q2", Prompt = "Second" });
            exam.Questions[1].Parts.Add(new Part { Id = "p1", Prompt = "Vim" });
            Secure.Publish(exam, Password, publication, true);
            string package = Path.Combine(publication, "exam.package");
            string key = Path.Combine(publication, "teacher.key");
            var identity = new Dictionary<string, string>();
            CheckWorkspace(root, package, key, identity);
            CheckDeadline(root, package, key, identity);
            CheckCli(root, args[1], package, key, identity);
            Console.WriteLine("Session persistence and compact Vim events passed.");
        }
    }
}
