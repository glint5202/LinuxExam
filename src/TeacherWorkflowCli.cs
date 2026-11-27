using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace LinuxExam
{
    public sealed class GradeChange
    {
        public string Attempt { get; set; }
        public string Question { get; set; }
        public string Part { get; set; }
        public decimal? Score { get; set; }
        public string Comment { get; set; }
        public bool Clear { get; set; }
    }

    internal static class TeacherWorkflowCli
    {
        internal static bool Handles(string command)
        {
            switch (command)
            {
                case "password-generate":
                case "publish":
                case "import":
                case "evidence":
                case "grade-list":
                case "grade":
                case "grade-batch":
                case "grade-clear":
                case "grades-open":
                case "grades-save":
                case "export":
                case "export-review":
                    return true;
                default:
                    return false;
            }
        }

        internal static object Run(string command, Request request)
        {
            if (command == "password-generate") return new { password = Teacher.GeneratePassword() };
            if (command == "publish") return Publish(request);
            if (command == "grades-open")
            {
                var path = Path.GetFullPath(Need(request.Grades, "Grades"));
                var grades = Teacher.OpenGrades(path);
                return new { path, grades, count = grades.Count };
            }
            if (command == "grades-save")
            {
                var path = Path.GetFullPath(Need(request.Out, "Out"));
                int count = Teacher.SaveGradesCopy(path, request.Grades == null ? null : Need(request.Grades, "Grades"));
                return new { saved = true, path, count };
            }

            var directory = Path.GetFullPath(Need(request.Directory, "Directory"));
            var key = String.IsNullOrWhiteSpace(request.Key) ? Teacher.FindGradingKey(directory) : Path.GetFullPath(request.Key);
            if (key == null)
                throw new ArgumentException("请指定 Key，或将本场考试的 teacher.key 放在收卷目录下。");
            var imported = Teacher.Import(directory, key);

            switch (command)
            {
                case "import":
                    return ImportSummary(request, imported, key);
                case "evidence":
                    return Evidence(request, FindAnswer(imported.Answers, request.Attempt), key);
                case "grade-list":
                    return ListGrades(request, imported);
                case "grade":
                case "grade-clear":
                    return SaveGrades(request, imported, new[]
                    {
                        new GradeChange { Part = request.Part, Score = request.Score, Comment = request.Comment, Clear = command == "grade-clear" }
                    });
                case "grade-batch":
                    if (request.Scores == null || request.Scores.Count == 0)
                        throw new ArgumentException("Scores 至少应包含一条评分或清除操作。");
                    return SaveGrades(request, imported, request.Scores);
                case "export":
                case "export-review":
                    return Export(command, request, imported, key);
                default:
                    throw new ArgumentException("未知教师端命令。");
            }
        }

        internal static Dictionary<string, object> ImportSummary(Request request, ImportResult imported, string key)
        {
            object attempts;
            if (request.IncludeIdentity)
                attempts = imported.Answers.Select(answer => new
                {
                    answer.Attempt,
                    answer.ExamId,
                    answer.Reason,
                    Identity = answer.Paper.Fields.Select(field => new
                    {
                        field.Id,
                        field.Label,
                        Value = answer.Identity.ContainsKey(field.Id) ? answer.Identity[field.Id] : null
                    }).ToList()
                }).ToList();
            else
                attempts = imported.Answers.Select(answer => new { answer.Attempt, answer.ExamId, answer.Reason }).ToList();
            return new Dictionary<string, object> { { "attempts", attempts }, { "messages", imported.Messages }, { "key", key } };
        }

        private static object Publish(Request request)
        {
            var generated = String.IsNullOrEmpty(request.Password);
            var password = generated ? Teacher.GeneratePassword() : request.Password;
            var exam = Json.Load<Exam>(Need(request.Source, "Source"));
            if (request.Validation) throw new ArgumentException("测试请使用 preview-start 创建受管临时学生端。publish 用于发布正式考试。");
            var zip = Teacher.Publish(exam, password, Need(request.Out, "Out"));
            var directory = Path.GetDirectoryName(zip);
            var result = new Dictionary<string, object>
            {
                { "zip", zip },
                { "key", Path.Combine(directory, "teacher.key") },
                { "source", Path.Combine(directory, "teacher-source.json") }
            };
            if (generated) result.Add("password", password);
            return result;
        }

        private static object Evidence(Request request, Answer answer, string key)
        {
            if (request.Question == null)
            {
                if (request.Part != null || request.IncludeNotes)
                    throw new ArgumentException("指定 Part 或 IncludeNotes 时需要同时指定 Question。");
                return answer;
            }

            var question = FindQuestion(answer, request.Question);
            var parts = request.Part == null ? question.Parts : new List<Part> { FindPart(question, request.Part) };
            var partKeys = new HashSet<string>(parts.Select(part => question.Id + "/" + part.Id), StringComparer.Ordinal);
            var result = new Dictionary<string, object>
            {
                { "changes", Teacher.Evidence(answer, question.Id) },
                { "text", answer.Text.Where(answerPart => partKeys.Contains(answerPart.Key)).ToDictionary(x => x.Key, x => x.Value) },
                { "prompt", question.Prompt },
                { "parts", parts.Select(part => new { part.Id, part.Prompt, part.Points }).ToList() }
            };
            if (request.IncludeNotes)
            {
                var rubric = LoadRubric(request.Source, key);
                if (!Teacher.ReviewRubricMatches(rubric, new[] { answer }))
                    throw new InvalidDataException("教师评分要点的考试编号或题目编号与待阅卷答卷不一致。");
                result.Add("notes", rubric.Questions.First(item => item.Id == question.Id).Notes);
            }
            return result;
        }

        private static object ListGrades(Request request, ImportResult imported)
        {
            if (request.Part != null && request.Question == null)
                throw new ArgumentException("指定 Part 时需要同时指定 Question。");
            var grades = ReadGrades(request.Grades);
            IEnumerable<Answer> answers = request.Attempt == null
                ? (IEnumerable<Answer>)imported.Answers : new[] { FindAnswer(imported.Answers, request.Attempt) };
            var attempts = answers.Select(answer => new
            {
                answer.Attempt,
                answer.ExamId,
                parts = (from question in request.Question == null ? answer.Paper.Questions :
                             new List<Question> { FindQuestion(answer, request.Question) }
                         from part in request.Part == null ? question.Parts : new List<Part> { FindPart(question, request.Part) }
                         let grade = Teacher.ReadGrade(grades, answer.Attempt, question, part)
                         select new
                         {
                             question = question.Id,
                             part = part.Id,
                             points = part.Points,
                             bonus = question.Bonus,
                             score = grade == null ? (decimal?)null : grade.Score,
                             comment = grade == null ? null : grade.Comment
                         }).ToList()
            }).ToList();
            return new { attempts, messages = imported.Messages };
        }

        private static object SaveGrades(Request request, ImportResult imported, IEnumerable<GradeChange> scores)
        {
            var path = Path.GetFullPath(Need(request.Grades, "Grades"));
            var answers = imported.Answers.ToDictionary(answer => answer.Attempt, StringComparer.Ordinal);
            var updates = new Dictionary<string, Grade>(StringComparer.Ordinal);
            foreach (var change in scores)
            {
                if (change == null) throw new ArgumentException("Scores 必须由评分操作对象组成。");
                Answer answer;
                var attempt = Need(change.Attempt ?? request.Attempt, "Attempt");
                if (!answers.TryGetValue(attempt, out answer)) throw new ArgumentException("作答编号不存在 " + attempt);
                var question = FindQuestion(answer, change.Question ?? request.Question);
                var part = FindPart(question, change.Part);
                var gradeKey = Teacher.GradeKey(attempt, question.Id, part.Id);
                if (updates.ContainsKey(gradeKey)) throw new ArgumentException("同一次评分不能重复指定同一小问 " + gradeKey);
                if (change.Clear)
                {
                    if (change.Score.HasValue || !String.IsNullOrEmpty(change.Comment))
                        throw new ArgumentException("清除评分时请省略 Score 和 Comment。");
                    updates.Add(gradeKey, null);
                }
                else
                {
                    if (!change.Score.HasValue || change.Score < 0 || change.Score > part.Points)
                        throw new ArgumentException("分数应在 0 至 " + part.Points + " 之间 · " + gradeKey);
                    updates.Add(gradeKey, new Grade { Score = change.Score.Value, Comment = change.Comment });
                }
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path));
            int changed = 0;
            using (var gradeLock = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                var grades = Teacher.LoadGrades(path);
                foreach (var update in updates)
                {
                    if (update.Value == null)
                    {
                        if (grades.Remove(update.Key)) changed++;
                    }
                    else
                    {
                        grades[update.Key] = update.Value;
                        changed++;
                    }
                }
                if (changed > 0) Teacher.SaveGrades(path, grades);
            }
            return new { saved = true, changed };
        }

        private static object Export(string command, Request request, ImportResult imported, string key)
        {
            if (imported.Answers.Count == 0)
                throw new InvalidDataException(String.Join("\n", imported.Messages.Concat(new[] { "没有可导出的答卷。" })));
            var output = Path.GetFullPath(Need(request.Out, "Out"));
            if (command == "export-review")
            {
                var rubric = request.IncludeNotes || request.Source != null ? LoadRubric(request.Source, key) : null;
                var files = Teacher.ExportReview(imported.Answers, output, rubric);
                return new { count = files.Count, files, messages = imported.Messages };
            }

            var grades = ReadGrades(request.Grades);
            if (request.NewRun) output = Teacher.GradingRunDirectory(output);
            Teacher.Export(imported.Answers, output, grades);
            return new { count = imported.Answers.Count, directory = output, messages = imported.Messages };
        }

        private static Exam LoadRubric(string source, string key)
        {
            if (source == null)
            {
                source = Path.Combine(Path.GetDirectoryName(key), "teacher-source.json");
                if (!File.Exists(source))
                    throw new ArgumentException("请通过 Source 指定本场考试的教师用试卷，或将 teacher-source.json 与教师私钥放在同一目录。");
            }
            var rubric = Json.Load<Exam>(Need(source, "Source"));
            if (rubric == null) throw new InvalidDataException("教师用试卷内容为空。");
            return rubric;
        }

        private static Dictionary<string, Grade> ReadGrades(string path)
        {
            return path == null ? new Dictionary<string, Grade>() : Teacher.LoadGrades(Need(path, "Grades"));
        }

        private static Answer FindAnswer(IEnumerable<Answer> answers, string attempt)
        {
            var id = Need(attempt, "Attempt");
            var answer = answers.FirstOrDefault(item => item.Attempt == id);
            if (answer == null) throw new ArgumentException("作答编号不存在 " + id);
            return answer;
        }

        private static Question FindQuestion(Answer answer, string question)
        {
            var id = Need(question, "Question");
            var result = answer.Paper.Questions.FirstOrDefault(item => item.Id == id);
            if (result == null) throw new ArgumentException("题目不存在 " + id);
            return result;
        }

        private static Part FindPart(Question question, string part)
        {
            var id = Need(part, "Part");
            var result = question.Parts.FirstOrDefault(item => item.Id == id);
            if (result == null) throw new ArgumentException("小问不存在 " + question.Id + "/" + id);
            return result;
        }

        private static string Need(string value, string field)
        {
            if (String.IsNullOrWhiteSpace(value)) throw new ArgumentException("缺少参数 " + field);
            return value;
        }
    }
}
