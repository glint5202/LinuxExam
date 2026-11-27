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
                throw new InvalidOperationException("作答时间已结束。");
        }

        static void PartCheck(Session s, string p)
        {
            if (!s.Exam.Questions.First(q => q.Id == s.Data.Current).Parts.Any(x => x.Id == p))
                throw new ArgumentException("小问不存在。");
        }

        static void Event(Session s, string kind, string part, string input, string output, string cwd, int status)
        {
            DateTimeOffset localTime = DateTimeOffset.Now;
            s.Data.Events.Add(new Record {
                Time = localTime.UtcDateTime.ToString("o", CultureInfo.InvariantCulture), LocalTime = localTime.ToString("o", CultureInfo.InvariantCulture),
                Kind = kind, Question = s.Data.Current, Part = part, Input = input, Output = output, Cwd = cwd, Status = status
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
            Active(s);
            // The shared terminal belongs to the whole question. CLI scripts may identify a part explicitly.
            if (part != String.Empty)
                PartCheck(s, part);
            if (input == null || input.Length > 65536)
                throw new ArgumentException("输入长度超出范围。");
            Scene scene = s.Data.Scenes[s.Data.Current];
            string cwd = scene.Cwd;
            if (!keys && !String.IsNullOrEmpty(scene.Mode))
                throw new InvalidOperationException("请先退出当前交互命令。");
            string output = keys ? Shell.Keys(scene, input) : Shell.Run(scene, input);
            Event(s, keys ? "keys" : "command", part, input, output, cwd, scene.ExitCode);
            Secure.Save(s);
            return output;
        }

        public static void WriteText(Session s, string partId, string text)
        {
            Active(s);
            PartCheck(s, partId);
            if (text == null || text.Length > 131072)
                throw new ArgumentException("简答过长。");
            s.Data.Text[s.Data.Current + "/" + partId] = text;
            Secure.Save(s);
        }

        public static void Select(Session s, string questionId)
        {
            Active(s);
            if (!s.Data.Scenes.ContainsKey(questionId))
                throw new ArgumentException("题目不存在。");
            s.Data.Current = questionId;
            Secure.Save(s);
        }

        public static void Focus(Session s, bool gained)
        {
            if (Secure.Tick(s))
                return;
            Event(s, gained ? "focus" : "blur", "", "", "", s.Data.Scenes[s.Data.Current].Cwd, 0);
            Secure.Save(s);
        }
    }
}
