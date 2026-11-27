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
                { "paper", "读取题面和可见分值" }, { "select", "用 Question 选择大题" },
                { "command", "执行 Value 中的模拟终端命令" }, { "keys", "向交互程序发送 Value，如 <Esc>" },
                { "view", "读取交互程序当前画面" }, { "complete", "补全 Value，Cursor 可指定 UTF-16 偏移" },
                { "history", "读取当前题的命令历史" },
                { "text", "用 Part 和 Value 保存一项简答" }, { "answers", "读取当前大题各小问的已存答案" },
                { "status", "查看截止时间、剩余秒数和交卷状态" }, { "submit", "封存答卷，返回加密附件路径" }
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
                    throw new ArgumentException("Actions 中的操作必须指定 Op。");
                if (TeacherDiagnostics.Contains(action.Op))
                {
                    if (!allowTeacherDiagnostics)
                        throw new ArgumentException("此操作仅供教师预演使用：" + action.Op);
                }
                else if (!ExamActions.ContainsKey(action.Op))
                    throw new ArgumentException("未知学生端操作 " + action.Op);
            }
            using (Secure.HoldStudentAccess(Path.GetDirectoryName(Path.GetFullPath(package))))
                return RunSession(package, work, request, actions);
        }

        private static object RunSession(string package, string work, Request request, List<ActionItem> actions)
        {
            if (!Secure.IsValidation(package))
                throw new InvalidOperationException("命令行仅供临时学生端使用。");
            if (String.IsNullOrWhiteSpace(request.Password))
                throw new ArgumentException("缺少参数 Password");

            var session = Secure.Open(package, request.Password, request.Identity ?? new Dictionary<string, string>(), work, true);
            var replies = new List<object>();
            try
            {
                foreach (var action in actions)
                {
                    Secure.Tick(session);
                    if (!String.IsNullOrEmpty(action.Question) && action.Question != session.Data.Current)
                        Runtime.Select(session, action.Question);
                    string questionId = session.Data.Current;
                    switch (action.Op)
                    {
                        case "select":
                            break;
                        case "command":
                            replies.Add(Runtime.Command(session, action.Part ?? String.Empty, action.Value));
                            break;
                        case "keys":
                            replies.Add(Runtime.Keys(session, action.Part ?? String.Empty, action.Value));
                            break;
                        case "text":
                            var firstPart = session.Exam.Questions.First(q => q.Id == questionId).Parts.FirstOrDefault();
                            if (action.Part == null && firstPart == null) throw new ArgumentException("当前题目没有文字作答小问。");
                            Runtime.WriteText(session, action.Part ?? firstPart.Id, action.Value);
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
                            if (cursor < 0 || cursor > line.Length) throw new ArgumentException("Cursor 超出命令行长度。");
                            replies.Add(Shell.Complete(session.Data.Scenes[questionId], line, cursor));
                            break;
                        case "history":
                            replies.Add(Runtime.CommandHistory(session, questionId).Select(record => record.Input).ToArray());
                            break;
                        case "focus":
                        case "blur":
                            Runtime.Focus(session, action.Op == "focus");
                            break;
                        case "checkpoint":
                            Secure.Save(session);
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
                            replies.Add(Secure.Submit(session, session.Remaining <= TimeSpan.Zero));
                            break;
                        case "status":
                            replies.Add(new
                            {
                                session.Data.Current, session.Data.Deadline, session.Data.Submitted, session.Data.Reason, session.AnswerPath,
                                RemainingSeconds = (long)Math.Ceiling(session.Remaining.TotalSeconds)
                            });
                            break;
                        default:
                            throw new ArgumentException("未知学生端操作 " + action.Op);
                    }
                }
            }
            finally { Secure.Close(session); }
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
