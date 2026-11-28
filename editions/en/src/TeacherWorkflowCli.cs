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
                var path = ExistingGradesPath(request.Grades);
                var grades = Teacher.OpenGrades(path);
                return new { path, grades, count = grades.Count };
            }
            if (command == "grades-save")
            {
                var path = Path.GetFullPath(Need(request.Out, "Out"));
                int count = Teacher.SaveGradesCopy(path, request.Grades == null ? null : ExistingGradesPath(request.Grades));
                return new { saved = true, path, count };
            }

            var writesGrades = command == "grade" || command == "grade-clear" || command == "grade-batch";
            var gradesPath = writesGrades ? ExistingGradesPath(request.Grades) : null;
            var baseline = writesGrades ? Teacher.OpenGrades(gradesPath) : null;
            var readsGrades = command == "grade-list" || command == "export";
            var gradesForReport = readsGrades ? ReadGrades(request.Grades) : null;
            var directory = Path.GetFullPath(Need(request.Directory, "Directory"));
            var key = String.IsNullOrWhiteSpace(request.Key) ? Teacher.FindGradingKey(directory) : Path.GetFullPath(request.Key);
            if (key == null)
                throw new ArgumentException("Specify Key or place the exam's teacher.key in the submission directory.");
            var imported = Teacher.Import(directory, key);

            switch (command)
            {
                case "import":
                    return ImportSummary(request, imported, key);
                case "evidence":
                    return Evidence(request, FindAnswer(imported.Answers, request.Attempt), key);
                case "grade-list":
                    return ListGrades(request, imported, gradesForReport);
                case "grade":
                case "grade-clear":
                    return SaveGrades(request, imported, gradesPath, baseline, new[]
                    {
                        new GradeChange { Part = request.Part, Score = request.Score, Comment = request.Comment, Clear = command == "grade-clear" }
                    });
                case "grade-batch":
                    if (request.Scores == null || request.Scores.Count == 0)
                        throw new ArgumentException("Scores must contain at least one grade or clear action.");
                    return SaveGrades(request, imported, gradesPath, baseline, request.Scores);
                case "export":
                case "export-review":
                    return Export(command, request, imported, key, gradesForReport);
                default:
                    throw new ArgumentException("Unknown teacher command.");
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
            if (request.Validation) throw new ArgumentException("Use preview-start for a managed student preview. Use publish for a formal exam.");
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
                    throw new ArgumentException("Specify Question when using Part or IncludeNotes.");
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
                    throw new InvalidDataException("The marking notes refer to a different exam or different question IDs.");
                result.Add("notes", rubric.Questions.First(item => item.Id == question.Id).Notes);
            }
            return result;
        }

        private static object ListGrades(Request request, ImportResult imported, Dictionary<string, Grade> grades)
        {
            if (request.Part != null && request.Question == null)
                throw new ArgumentException("Specify Question when using Part.");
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

        private static object SaveGrades(Request request, ImportResult imported, string path,
            Dictionary<string, Grade> baseline, IEnumerable<GradeChange> scores)
        {
            var answers = imported.Answers.ToDictionary(answer => answer.Attempt, StringComparer.Ordinal);
            var updates = new Dictionary<string, Grade>(StringComparer.Ordinal);
            foreach (var change in scores)
            {
                if (change == null) throw new ArgumentException("Scores must contain grading action objects.");
                Answer answer;
                var attempt = Need(change.Attempt ?? request.Attempt, "Attempt");
                if (!answers.TryGetValue(attempt, out answer)) throw new ArgumentException("Attempt ID not found: " + attempt);
                var question = FindQuestion(answer, change.Question ?? request.Question);
                var part = FindPart(question, change.Part);
                var gradeKey = Teacher.GradeKey(attempt, question.Id, part.Id);
                if (updates.ContainsKey(gradeKey)) throw new ArgumentException("A grading request cannot specify a part twice: " + gradeKey);
                if (change.Clear)
                {
                    if (change.Score.HasValue || !String.IsNullOrEmpty(change.Comment))
                        throw new ArgumentException("Omit Score and Comment when clearing a grade.");
                    updates.Add(gradeKey, null);
                }
                else
                {
                    if (change.Score < 0 || change.Score > part.Points)
                        throw new ArgumentException("Score must be between 0 and " + part.Points + ": " + gradeKey);
                    if (!change.Score.HasValue && String.IsNullOrWhiteSpace(change.Comment))
                        throw new ArgumentException("Provide Score or enter Comment: " + gradeKey);
                    updates.Add(gradeKey, new Grade { Score = change.Score, Comment = change.Comment });
                }
            }

            int changed;
            Teacher.MergeGrades(path, baseline, updates, false, out changed);
            return new { saved = true, changed };
        }

        private static object Export(string command, Request request, ImportResult imported, string key, Dictionary<string, Grade> grades)
        {
            if (imported.Answers.Count == 0)
                throw new InvalidDataException(String.Join("\n", imported.Messages.Concat(new[] { "No submissions to export." })));
            var output = Path.GetFullPath(Need(request.Out, "Out"));
            if (command == "export-review")
            {
                var rubric = request.IncludeNotes || request.Source != null ? LoadRubric(request.Source, key) : null;
                var files = Teacher.ExportReview(imported.Answers, output, rubric);
                return new { count = files.Count, files, messages = imported.Messages };
            }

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
                    throw new ArgumentException("Specify the teacher copy for this exam with Source or place teacher-source.json next to the teacher key.");
            }
            var rubric = Json.Load<Exam>(Need(source, "Source"));
            if (rubric == null) throw new InvalidDataException("Teacher copy is empty.");
            return rubric;
        }

        private static Dictionary<string, Grade> ReadGrades(string path)
        {
            return path == null ? new Dictionary<string, Grade>() : Teacher.OpenGrades(ExistingGradesPath(path));
        }

        private static string ExistingGradesPath(string path)
        {
            path = Path.GetFullPath(Need(path, "Grades"));
            if (!File.Exists(path))
                throw new FileNotFoundException("Grading file specified in Grades does not exist. Create one with grades-save: " + path, path);
            return path;
        }

        private static Answer FindAnswer(IEnumerable<Answer> answers, string attempt)
        {
            var id = Need(attempt, "Attempt");
            var answer = answers.FirstOrDefault(item => item.Attempt == id);
            if (answer == null) throw new ArgumentException("Attempt ID not found: " + id);
            return answer;
        }

        private static Question FindQuestion(Answer answer, string question)
        {
            var id = Need(question, "Question");
            var result = answer.Paper.Questions.FirstOrDefault(item => item.Id == id);
            if (result == null) throw new ArgumentException("Question not found: " + id);
            return result;
        }

        private static Part FindPart(Question question, string part)
        {
            var id = Need(part, "Part");
            var result = question.Parts.FirstOrDefault(item => item.Id == id);
            if (result == null) throw new ArgumentException("Part not found: " + question.Id + "/" + id);
            return result;
        }

        private static string Need(string value, string field)
        {
            if (String.IsNullOrWhiteSpace(value)) throw new ArgumentException("Missing argument: " + field);
            return value;
        }
    }
}
