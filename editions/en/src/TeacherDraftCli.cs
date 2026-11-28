using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace LinuxExam
{
    public static partial class Teacher
    {
        private static string NewDraftId()
        {
            return "linux-" + Guid.NewGuid().ToString("N").Substring(0, 8);
        }

        internal static Exam NewDraft()
        {
            var exam = new Exam { Id = NewDraftId() };
            exam.Fields.Add(new Field { Id = "name", Label = "Name", Required = true, Filename = true, Match = true, Report = true });
            exam.Fields.Add(new Field { Id = "id", Label = "Student ID", Required = true, Filename = true, Match = true, Report = true });
            var question = StarterQuestion("Q1");
            question.Prompt = "";
            question.Notes = "";
            question.Parts[0].Prompt = "";
            exam.Questions.Add(question);
            return exam;
        }

        internal static Exam DuplicateDraft(Exam exam)
        {
            var copy = Json.Clone(exam);
            copy.Id = NewDraftId();
            copy.Title += " (copy)";
            return copy;
        }

        internal static string NextQuestionId(Exam exam)
        {
            var suffix = exam.Questions.Count + 1;
            string id;
            do { id = "Q" + (suffix++).ToString(CultureInfo.InvariantCulture); }
            while (exam.Questions.Any(q => String.Equals(q.Id, id, StringComparison.OrdinalIgnoreCase)));
            return id;
        }

        internal static Question StarterQuestion(string id)
        {
            return new Question { Id = id, Parts = new List<Part> { new Part { Id = "1", Points = 10 } } };
        }

        internal static void CheckEditableDraft(Exam exam)
        {
            if (exam == null || exam.Version != 1 || exam.Questions == null || exam.Fields == null || exam.Templates == null)
                throw new InvalidDataException("Expected a version 1 exam object with Fields, Questions and Templates lists.");
            if (exam.Minutes < 1 || exam.Minutes > 10080)
                throw new InvalidDataException("Duration must be between 1 and 10080 minutes.");
            if (exam.Fields.Any(x => x == null) || exam.Templates.Any(x => x == null) ||
                exam.Questions.Any(x => x == null || x.Parts == null || x.Parts.Any(p => p == null) || x.Initial == null))
                throw new InvalidDataException("Null entry in identity fields, questions, environments, parts or templates.");
        }

        internal static ProgramTemplate StarterTemplate()
        {
            var template = new ProgramTemplate { Name = "tool" };
            template.Rules.Add(new ProgramRule());
            return template;
        }

        internal static ProgramTemplate QuickTemplate(string name, string output, string path, string content)
        {
            var template = StarterTemplate();
            template.Name = (name ?? "").Trim();
            if (template.Name.Length == 0) throw new ArgumentException("Enter a command name.");

            path = (path ?? "").Trim();
            content = (content ?? "").Replace("\r\n", "\n");
            if (path.Length == 0 && content.Length != 0)
                throw new ArgumentException("Enter a virtual output path when specifying file content.");

            var rule = template.Rules[0];
            rule.Output = String.IsNullOrEmpty(output) ? null : output.Replace("\r\n", "\n");
            template.Help = "Usage: " + template.Name;
            if (path.Length != 0)
            {
                var fileName = path.Substring(path.LastIndexOf('/') + 1);
                if (fileName == "" || fileName == "." || fileName == "..")
                    throw new ArgumentException("Enter a virtual output filename, e.g. results.tsv.");
                template.Arguments.Add(new ProgramArgument { Id = "output", Kind = "option", Default = path, Flags = { "-o", "--output" } });
                rule.Effects.Add(new ProgramEffect { Kind = "write-file", Path = "{{output}}", Content = content });
                template.Help += " [-o file | --output file]";
            }
            return template;
        }
    }

    internal static class TeacherDraftCli
    {
        internal static readonly string[] Commands =
        {
            "draft-new", "draft-get", "draft-copy", "draft-set",
            "field-list", "field-get", "field-put", "field-remove", "field-move",
            "question-list", "question-get", "question-put", "question-remove", "question-copy", "question-move",
            "part-list", "part-get", "part-put", "part-remove", "part-copy", "part-move",
            "scene-get", "scene-put", "set-machine", "set-global-scene",
            "template-list", "template-get", "template-put", "template-remove", "template-copy", "template-move", "template-new", "template-quick"
        };

        private sealed class QuickOptions
        {
            public string Output { get; set; }
            public string FilePath { get; set; }
            public string FileContent { get; set; }
        }

        internal static bool TryRun(string command, Request request, out object result)
        {
            result = null;
            if (!Commands.Contains(command)) return false;
            if (command == "draft-new")
            {
                result = ReturnDocument(Teacher.NewDraft(), request.Out);
                return true;
            }

            var source = Path.GetFullPath(Need(request.Source, "Source"));
            bool editsDraft = command != "draft-copy" && !command.EndsWith("-get", StringComparison.Ordinal) &&
                !command.EndsWith("-list", StringComparison.Ordinal);
            if (editsDraft && request.Out != null && SamePath(source, request.Out))
            {
                // Serialize read-modify-write for concurrent CLI edits to one draft.
                using (new FileStream(source + ".draft-lock", FileMode.CreateNew, FileAccess.Write,
                    FileShare.None, 4096, FileOptions.DeleteOnClose))
                    result = RunWithDraft(command, request, source);
            }
            else result = RunWithDraft(command, request, source);
            return true;
        }

        private static object RunWithDraft(string command, Request request, string source)
        {
            var exam = Json.Load<Exam>(source);
            Teacher.CheckEditableDraft(exam);
            if (command == "draft-get")
                return request.Out == null || SamePath(source, request.Out) ? exam : ReturnDocument(exam, request.Out);
            if (command == "draft-copy") return Extract(Teacher.DuplicateDraft(exam), request);
            if (command == "draft-set")
            {
                SetOptions(exam, LoadInput<Dictionary<string, object>>(request.Input));
                return Save(exam, request.Out);
            }
            if (command == "set-machine" || command == "set-global-scene")
            {
                if (command == "set-machine") SetMachine(exam, request);
                else SetGlobalScene(exam, request);
                return Save(exam, request.Out);
            }
            if (command.StartsWith("field-", StringComparison.Ordinal))
                return EditFields(command.Substring(6), exam, request);
            if (command.StartsWith("question-", StringComparison.Ordinal))
                return EditQuestions(command.Substring(9), exam, request);
            if (command.StartsWith("part-", StringComparison.Ordinal))
                return EditParts(command.Substring(5), exam, request);
            if (command.StartsWith("scene-", StringComparison.Ordinal))
                return EditScene(command.Substring(6), exam, request);
            return EditTemplates(command.Substring(9), exam, request);
        }

        private static void SetMachine(Exam exam, Request request)
        {
            if ((request.Reset ? 1 : 0) + (request.CopyGlobal ? 1 : 0) + (request.Machine == null ? 0 : 1) != 1)
                throw new ArgumentException("Choose one of Machine, Reset=true or CopyGlobal=true.");
            Machine machine = null;
            if (request.CopyGlobal)
            {
                if (request.Question == null || exam.GlobalMachine == null)
                    throw new ArgumentException("To copy a global machine, specify Question and configure the global machine first.");
                machine = Json.Clone(exam.GlobalMachine);
            }
            if (request.Machine != null)
            {
                machine = LoadInput<Machine>(request.Machine, "Machine");
                Programs.ValidateMachine(machine, "Machine resources");
            }
            if (request.Question == null)
            {
                exam.GlobalMachine = machine;
                return;
            }

            var question = exam.Questions[FindQuestion(exam, request.Question)];
            if (request.Reset)
                exam.MachineOverrides.RemoveAll(id => String.Equals(id, question.Id, StringComparison.OrdinalIgnoreCase));
            else
            {
                question.Initial.Machine = machine;
                if (exam.UsesGlobalMachine(question)) exam.MachineOverrides.Add(question.Id);
            }
        }

        private static void SetGlobalScene(Exam exam, Request request)
        {
            if (request.Files == null && request.Env == null) throw new ArgumentException("Specify Files or Env, or both.");
            if (request.Files != null) exam.GlobalFiles = LoadInput<Dictionary<string, Node>>(request.Files, "Files");
            if (request.Env != null) exam.GlobalEnv = LoadInput<Dictionary<string, string>>(request.Env, "Env");
            Teacher.ValidateGlobalFiles(exam.GlobalFiles);
            Teacher.ValidateGlobalEnv(exam.GlobalEnv);
        }

        private static void SetOptions(Exam exam, Dictionary<string, object> options)
        {
            foreach (var option in options)
            {
                switch (option.Key)
                {
                    case "Id": exam.Id = Option<string>(option); break;
                    case "Title": exam.Title = Option<string>(option); break;
                    case "Email": exam.Email = Option<string>(option); break;
                    case "Minutes": exam.Minutes = Option<int>(option); break;
                    case "NetworkTime": exam.NetworkTime = Option<bool>(option); break;
                    case "ShowPoints": exam.ShowPoints = Option<bool>(option); break;
                    case "PreExamInstructions": exam.PreExamInstructions = Option<string>(option); break;
                    case "Instructions": exam.Instructions = Option<string>(option); break;
                    default: throw new ArgumentException("Unknown exam option: " + option.Key);
                }
            }
            if (exam.Minutes < 1 || exam.Minutes > 10080)
                throw new ArgumentException("Duration must be between 1 and 10080 minutes.");
        }

        private static T Option<T>(KeyValuePair<string, object> option)
        {
            if (!(option.Value is T)) throw new ArgumentException("Check the JSON value type for " + option.Key + ".");
            return (T)option.Value;
        }

        private static object EditFields(string operation, Exam exam, Request request)
        {
            var fields = exam.Fields;
            if (operation == "list") return fields;
            if (operation == "put")
                Put(fields, request.Name, LoadInput<Field>(request.Input), field => field.Id, StringComparer.OrdinalIgnoreCase);
            else
            {
                var index = Find(fields, request.Name, "Name", field => field.Id, StringComparer.OrdinalIgnoreCase);
                if (operation == "get") return Extract(fields[index], request);
                if (operation == "remove") fields.RemoveAt(index);
                else Move(fields, index, request.Index);
            }
            return Save(exam, request.Out);
        }

        private static object EditQuestions(string operation, Exam exam, Request request)
        {
            var questions = exam.Questions;
            if (operation == "list") return questions;
            if (operation == "put")
            {
                var value = request.Input == null
                    ? Teacher.StarterQuestion(Teacher.NextQuestionId(exam)) : LoadInput<Question>(request.Input);
                if (request.Input == null && request.Question != null)
                    throw new ArgumentException("Input is required to replace a question.");
                var previous = Put(questions, request.Question, value, question => question.Id, StringComparer.OrdinalIgnoreCase);
                if (previous != null) RenameMachineOverride(exam, previous.Id, value.Id);
            }
            else
            {
                var index = FindQuestion(exam, request.Question);
                var question = questions[index];
                if (operation == "get") return Extract(question, request);
                if (operation == "remove")
                {
                    questions.RemoveAt(index);
                    RenameMachineOverride(exam, question.Id, null);
                }
                else if (operation == "move") Move(questions, index, request.Index);
                else
                {
                    var copy = Json.Clone(question);
                    copy.Id = request.NewId ?? Teacher.NextQuestionId(exam);
                    Insert(questions, index + 1, copy, item => item.Id, StringComparer.OrdinalIgnoreCase);
                    if (exam.MachineOverrides != null && exam.MachineOverrides.Contains(question.Id, StringComparer.OrdinalIgnoreCase))
                        exam.MachineOverrides.Add(copy.Id);
                }
            }
            return Save(exam, request.Out);
        }

        private static void RenameMachineOverride(Exam exam, string oldId, string newId)
        {
            var overrides = exam.MachineOverrides;
            if (overrides == null) return;
            int index = overrides.FindIndex(id => StringComparer.OrdinalIgnoreCase.Equals(id, oldId));
            if (index < 0) return;
            if (newId == null) overrides.RemoveAt(index);
            else overrides[index] = newId;
        }

        private static object EditParts(string operation, Exam exam, Request request)
        {
            var parts = exam.Questions[FindQuestion(exam, request.Question)].Parts;
            if (operation == "list") return parts;
            if (operation == "put")
            {
                var value = LoadInput<Part>(request.Input);
                if (value.Points < 0) throw new ArgumentException("Part points must be nonnegative.");
                Put(parts, request.Part, value, part => part.Id, StringComparer.OrdinalIgnoreCase);
            }
            else
            {
                var index = Find(parts, request.Part, "Part", part => part.Id, StringComparer.OrdinalIgnoreCase);
                if (operation == "get") return Extract(parts[index], request);
                if (operation == "remove") parts.RemoveAt(index);
                else if (operation == "move") Move(parts, index, request.Index);
                else
                {
                    var copy = Json.Clone(parts[index]);
                    copy.Id = Need(request.NewId, "NewId");
                    Insert(parts, index + 1, copy, part => part.Id, StringComparer.OrdinalIgnoreCase);
                }
            }
            return Save(exam, request.Out);
        }

        private static object EditScene(string operation, Exam exam, Request request)
        {
            var question = exam.Questions[FindQuestion(exam, request.Question)];
            if (operation == "get") return Extract(question.Initial, request);
            question.Initial = LoadInput<Scene>(request.Input);
            return Save(exam, request.Out);
        }

        private static object EditTemplates(string operation, Exam exam, Request request)
        {
            var templates = request.Question == null ? exam.Templates
                : exam.Questions[FindQuestion(exam, request.Question)].Initial.Templates;
            if (templates == null) throw new ArgumentException("Missing Templates list in the question environment.");
            if (operation == "list") return templates;
            if (operation == "put")
            {
                if (request.Template != null && request.Input != null)
                    throw new ArgumentException("Choose either Template or Input.");
                var value = LoadInput<ProgramTemplate>(request.Template ?? request.Input, request.Input == null ? "Template" : "Input");
                Put(templates, request.Name, value, template => template.Name, StringComparer.Ordinal);
            }
            else if (operation == "new" || operation == "quick")
            {
                var value = Teacher.StarterTemplate();
                if (operation == "quick")
                {
                    var options = request.Input == null ? new QuickOptions() : LoadInput<QuickOptions>(request.Input);
                    value = Teacher.QuickTemplate(Need(request.Name, "Name"), options.Output, options.FilePath, options.FileContent);
                }
                else value.Name = request.Name ?? value.Name;
                Insert(templates, templates.Count, value, template => template.Name, StringComparer.Ordinal);
            }
            else
            {
                var index = Find(templates, request.Name, "Name", template => template.Name, StringComparer.Ordinal);
                var selected = templates[index];
                if (operation == "get") return Extract(selected, request);
                if (operation == "remove") templates.RemoveAt(index);
                else if (operation == "move") Move(templates, index, request.Index);
                else
                {
                    var copy = Json.Clone(selected);
                    copy.Name = request.NewId ?? selected.Name + "-copy";
                    copy.Aliases.Clear();
                    Insert(templates, index + 1, copy, item => item.Name, StringComparer.Ordinal);
                }
            }
            Programs.Validate(exam);
            return Save(exam, request.Out);
        }

        private static int FindQuestion(Exam exam, string id)
        {
            return Find(exam.Questions, id, "Question", question => question.Id, StringComparer.OrdinalIgnoreCase);
        }

        private static int Find<T>(List<T> list, string id, string label, Func<T, string> key, StringComparer comparer)
        {
            Need(id, label);
            var index = list.FindIndex(item => comparer.Equals(key(item), id));
            if (index < 0) throw new ArgumentException(label + " not found: " + id);
            if (list.FindIndex(index + 1, item => comparer.Equals(key(item), id)) >= 0)
                throw new ArgumentException(label + " duplicate: " + id);
            return index;
        }

        private static T Put<T>(List<T> list, string selector, T value, Func<T, string> key, StringComparer comparer) where T : class
        {
            var id = Need(key(value), "Item ID");
            var index = selector == null ? list.FindIndex(item => comparer.Equals(key(item), id))
                : Find(list, selector, "Item to replace", key, comparer);
            if (index < 0)
            {
                list.Add(value);
                return null;
            }
            if (list.Where((item, i) => i != index).Any(item => comparer.Equals(key(item), id)))
                throw new ArgumentException("Duplicate ID: " + id);
            var previous = list[index];
            list[index] = value;
            return previous;
        }

        private static void Insert<T>(List<T> list, int index, T value, Func<T, string> key, StringComparer comparer)
        {
            var id = Need(key(value), "New item ID");
            if (list.Any(item => comparer.Equals(key(item), id))) throw new ArgumentException("Duplicate ID: " + id);
            list.Insert(index, value);
        }

        private static void Move<T>(List<T> list, int from, int? index)
        {
            if (!index.HasValue || index.Value < 1 || index.Value > list.Count)
                throw new ArgumentException("Index must be between 1 and " + list.Count + ".");
            var item = list[from];
            list.RemoveAt(from);
            list.Insert(index.Value - 1, item);
        }

        private static string Need(string value, string label)
        {
            if (String.IsNullOrWhiteSpace(value)) throw new ArgumentException("Missing argument: " + label);
            return value;
        }

        private static T LoadInput<T>(string path, string label = "Input") where T : class
        {
            var value = Json.Load<T>(Need(path, label));
            if (value == null) throw new ArgumentException(label + " must be a JSON object file.");
            return value;
        }

        private static object Extract(object value, Request request)
        {
            if (request.Out != null && SamePath(request.Source, request.Out))
                throw new ArgumentException("Use a different path for Out and Source.");
            return ReturnDocument(value, request.Out);
        }

        private static bool SamePath(string left, string right)
        {
            return StringComparer.OrdinalIgnoreCase.Equals(Path.GetFullPath(left), Path.GetFullPath(Need(right, "Out")));
        }

        private static object ReturnDocument(object value, string output)
        {
            if (output != null) Teacher.AtomicText(Need(output, "Out"), Json.Dump(value));
            return value;
        }

        private static object Save(Exam exam, string output)
        {
            Teacher.CheckEditableDraft(exam);
            Teacher.AtomicText(Need(output, "Out"), Json.Dump(exam));
            return new { saved = true };
        }
    }
}
