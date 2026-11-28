using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace LinuxExam
{
    public static class Runtime
    {
        static void Active(Session s)
        {
            if (Secure.Tick(s) || !String.IsNullOrEmpty(s.Data.Submitted))
                throw new InvalidOperationException("Time is up.");
        }

        static void PartCheck(Session s, string p)
        {
            if (!s.Exam.Questions.First(q => q.Id == s.Data.Current).Parts.Any(x => x.Id == p))
                throw new ArgumentException("Part not found.");
        }

        static void Event(Session s, string kind, string part, string input, string output, string cwd, int status,
                          List<VimActionResult> vimActions = null)
        {
            DateTimeOffset localTime = DateTimeOffset.Now;
            s.Data.Events.Add(new Record {
                Time = localTime.UtcDateTime.ToString("o", CultureInfo.InvariantCulture), LocalTime = localTime.ToString("o", CultureInfo.InvariantCulture),
                Kind = kind, Question = s.Data.Current, Part = part, Input = input, Output = output, Cwd = cwd, Status = status,
                VimActions = vimActions
            });
        }

        public static string Command(Session s, string partId, string input)
        {
            return Execute(s, partId, input, false);
        }

        public static string Keys(Session s, string partId, string input)
        {
            return Execute(s, partId, input, true);
        }

        internal static IEnumerable<Record> CommandHistory(Session s, string questionId)
        {
            return s.Data.Events.Where(record => record.Question == questionId && record.Kind == "command");
        }

        static string Execute(Session s, string part, string input, bool keys)
        {
            lock (s.Sync)
            {
                Active(s);
                // The shared terminal belongs to the whole question. CLI scripts may identify a part explicitly.
                if (part != String.Empty)
                    PartCheck(s, part);
                if (input == null || input.Length > 65536)
                    throw new ArgumentException("Input length is out of range.");
                Scene scene = s.Data.Scenes[s.Data.Current];
                string cwd = scene.Cwd;
                if (!keys && !String.IsNullOrEmpty(scene.Mode))
                    throw new InvalidOperationException("Exit the current interactive program first.");
                var vim = keys && scene.Mode == "vim" ? new List<VimActionResult>() : null;
                string output = keys ? Shell.Keys(scene, input, vim) : Shell.Run(scene, input);
                string recordedOutput = vim == null ? output : String.Join("\n", vim.Select(action => action.Message));
                int status = vim == null ? scene.ExitCode : vim.Any(action => action.Status != 0) ? 1 : 0;
                Event(s, keys ? "keys" : "command", part, input, recordedOutput, cwd, status,
                    vim != null && vim.Count != 0 ? vim : null);
                PersistOperation(s, output);
                return output;
            }
        }

        public static void WriteText(Session s, string partId, string text)
        {
            lock (s.Sync)
            {
                Active(s);
                PartCheck(s, partId);
                if (text == null || text.Length > 131072)
                    throw new ArgumentException("Written answer is too long.");
                s.Data.Text[s.Data.Current + "/" + partId] = text;
                PersistOperation(s);
            }
        }

        public static void Select(Session s, string questionId)
        {
            lock (s.Sync)
            {
                Active(s);
                if (!s.Data.Scenes.ContainsKey(questionId))
                    throw new ArgumentException("Question not found.");
                s.Data.Current = questionId;
                PersistOperation(s);
            }
        }

        public static void Focus(Session s, bool gained)
        {
            lock (s.Sync)
            {
                if (Secure.Tick(s))
                    return;
                Event(s, gained ? "focus" : "blur", "", "", "", s.Data.Scenes[s.Data.Current].Cwd, 0);
                PersistOperation(s);
            }
        }

        internal static void PersistOperation(Session s, string output = null)
        {
            try { Secure.Save(s); }
            catch (SessionWriteException error)
            {
                error.OperationApplied = true;
                error.OperationPersisted = !s.NeedsSave;
                error.Output = output;
                throw;
            }
        }
    }
}
