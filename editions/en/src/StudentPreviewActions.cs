using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;

namespace LinuxExam
{
    internal static class StudentPreviewActions
    {
        internal static readonly ReadOnlyDictionary<string, string> ExamActions = new ReadOnlyDictionary<string, string>(
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "paper", "Read prompts and visible point values" }, { "select", "Select a question using Question" },
                { "command", "Run the simulated terminal command in Value" }, { "keys", "Send Value to an interactive program, e.g. <Esc>" },
                { "view", "Read the current interactive display" }, { "complete", "Complete Value; Cursor is a UTF-16 offset" },
                { "history", "Read the current question's command history" },
                { "text", "Save a written answer using Part and Value" }, { "answers", "Read saved answers for the current question" },
                { "status", "Check deadline, seconds remaining and submission status" }, { "submit", "Seal the submission and return the encrypted attachment path" }
            });

        private static readonly HashSet<string> TeacherDiagnostics = new HashSet<string>(StringComparer.Ordinal)
        {
            "scene", "focus", "blur", "checkpoint"
        };

        internal static object Run(string package, string work, Request request, bool allowTeacherDiagnostics = false)
        {
            var actions = request.Actions ?? new List<ActionItem>();
            foreach (var action in actions)
            {
                if (action == null || String.IsNullOrWhiteSpace(action.Op))
                    throw new ArgumentException("Each action in Actions requires Op.");
                if (TeacherDiagnostics.Contains(action.Op))
                {
                    if (!allowTeacherDiagnostics)
                        throw new ArgumentException("Available only in teacher preview: " + action.Op);
                }
                else if (!ExamActions.ContainsKey(action.Op))
                    throw new ArgumentException("Unknown student action: " + action.Op);
            }
            using (Secure.HoldStudentAccess(Path.GetDirectoryName(Path.GetFullPath(package))))
                return RunSession(package, work, request, actions);
        }

        private static object RunSession(string package, string work, Request request, List<ActionItem> actions)
        {
            if (!Secure.IsValidation(package))
                throw new InvalidOperationException("The student CLI is available only in a preview.");
            if (String.IsNullOrWhiteSpace(request.Password))
                throw new ArgumentException("Missing parameter: Password");

            var session = Secure.Open(package, request.Password, request.Identity ?? new Dictionary<string, string>(), work, true);
            var replies = new List<object>();
            int completed = 0;
            ActionItem currentAction = null;
            bool selecting = false;
            bool selectionApplied = false;
            try
            {
                foreach (var action in actions)
                {
                    currentAction = action;
                    selectionApplied = false;
                    Checkpoint(session);
                    if (!String.IsNullOrEmpty(action.Question) && action.Question != session.Data.Current)
                    {
                        selecting = true;
                        ApplyAction(session, () => { Runtime.Select(session, action.Question); return null; });
                        selecting = false;
                        selectionApplied = true;
                    }
                    string questionId = session.Data.Current;
                    switch (action.Op)
                    {
                        case "select":
                            break;
                        case "command":
                            replies.Add(ApplyAction(session, () => Runtime.Command(session, action.Part ?? String.Empty, action.Value)));
                            break;
                        case "keys":
                            replies.Add(ApplyAction(session, () => Runtime.Keys(session, action.Part ?? String.Empty, action.Value)));
                            break;
                        case "text":
                            var firstPart = session.Exam.Questions.First(q => q.Id == questionId).Parts.FirstOrDefault();
                            if (action.Part == null && firstPart == null) throw new ArgumentException("The current question has no part for a written answer.");
                            ApplyAction(session, () => { Runtime.WriteText(session, action.Part ?? firstPart.Id, action.Value); return null; });
                            break;
                        case "answers":
                            replies.Add(session.Exam.Questions.First(q => q.Id == questionId).Parts.ToDictionary(part => part.Id, part =>
                            {
                                string written;
                                return session.Data.Text.TryGetValue(questionId + "/" + part.Id, out written) ? written : String.Empty;
                            }));
                            break;
                        case "complete":
                            string line = action.Value ?? String.Empty;
                            int cursor = action.Cursor ?? line.Length;
                            if (cursor < 0 || cursor > line.Length) throw new ArgumentException("Cursor exceeds the command line length.");
                            replies.Add(Shell.Complete(session.Data.Scenes[questionId], line, cursor));
                            break;
                        case "history":
                            replies.Add(Runtime.CommandHistory(session, questionId).Select(record => record.Input).ToArray());
                            break;
                        case "focus":
                        case "blur":
                            ApplyAction(session, () => { Runtime.Focus(session, action.Op == "focus"); return null; });
                            break;
                        case "checkpoint":
                            try { Secure.Save(session); }
                            catch (SessionWriteException error) { RetryPersistence(session, error); }
                            break;
                        case "scene":
                            replies.Add(Json.Clone(session.Data.Scenes[questionId]));
                            break;
                        case "view":
                            replies.Add(Shell.View(session.Data.Scenes[questionId]));
                            break;
                        case "paper":
                            replies.Add(PresentedPaper(session.Exam));
                            break;
                        case "submit":
                            replies.Add(ApplyAction(session, () => Secure.Submit(session, session.Remaining <= TimeSpan.Zero), true));
                            break;
                        case "status":
                            replies.Add(new
                            {
                                session.Data.Current, session.Data.Deadline, session.Data.Submitted, session.Data.Reason, session.AnswerPath,
                                RemainingSeconds = (long)Math.Ceiling(session.Remaining.TotalSeconds)
                            });
                            break;
                        default:
                            throw new ArgumentException("Unknown student action: " + action.Op);
                    }
                    completed++;
                }
                currentAction = null;
                CloseSession(session);
            }
            catch (SessionWriteException error)
            {
                error.Attempt = session.Data.Attempt;
                error.CompletedActions = completed;
                if (currentAction != null)
                {
                    error.ActionIndex = completed + 1;
                    error.Action = currentAction.Op;
                    error.SelectionApplied = selectionApplied || (selecting && error.OperationApplied);
                    error.SelectionPersisted = selectionApplied || (selecting && error.OperationPersisted);
                    if (selecting && currentAction.Op != "select")
                        error.OperationApplied = error.OperationPersisted = false;
                }
                throw;
            }
            catch
            {
                CloseSession(session);
                throw;
            }
            finally { Secure.ReleaseSession(session); }
            return new
            {
                attempt = session.Data.Attempt,
                deadline = session.Data.Deadline,
                submitted = session.Data.Submitted,
                reason = session.Data.Reason,
                answerPath = session.AnswerPath,
                replies
            };
        }

        private static void Checkpoint(Session session)
        {
            try { Secure.Tick(session); }
            catch (SessionWriteException error) { RetryPersistence(session, error); }
        }

        private static object ApplyAction(Session session, Func<object> operation, bool submit = false)
        {
            try { return operation(); }
            catch (SessionWriteException error)
            {
                if (!error.OperationApplied) throw;
                RetryPersistence(session, error, submit);
                return submit ? session.AnswerPath : error.Output;
            }
        }

        private static void RetryPersistence(Session session, SessionWriteException failure, bool submit = false)
        {
            // Never rerun an action that has already changed the session.
            try { Secure.Tick(session); }
            catch (SessionWriteException retry)
            {
                retry.OperationApplied = failure.OperationApplied;
                retry.OperationPersisted = failure.OperationApplied && (submit ? session.AnswerCommitted : !session.NeedsSave);
                retry.Output = failure.Output;
                retry.Retried = true;
                throw;
            }
        }

        private static void CloseSession(Session session)
        {
            try { Secure.Close(session, true); }
            catch (SessionWriteException)
            {
                try { Secure.Close(session, true); }
                catch (SessionWriteException retry)
                {
                    retry.Retried = true;
                    throw;
                }
            }
        }

        private static object PresentedPaper(Exam exam)
        {
            return new
            {
                exam.Title,
                exam.Instructions,
                exam.Minutes,
                exam.ShowPoints,
                Questions = exam.Questions.Select((question, index) => new
                {
                    Number = index + 1,
                    question.Id,
                    question.Prompt,
                    question.Bonus,
                    Parts = question.Parts.Select((part, partIndex) =>
                    {
                        var visible = new Dictionary<string, object>
                        {
                            { "Number", partIndex + 1 }, { "Id", part.Id }, { "Prompt", part.Prompt }
                        };
                        if (exam.ShowPoints) visible.Add("Points", part.Points);
                        return visible;
                    }).ToList()
                }).ToList()
            };
        }
    }
}
