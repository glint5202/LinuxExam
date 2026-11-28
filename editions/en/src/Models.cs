using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Web.Script.Serialization;

namespace LinuxExam
{
    public class Exam
    {
        public int Version { get; set; }
        public string Id { get; set; }
        public string Title { get; set; }
        public string Instructions { get; set; }
        public string Email { get; set; }
        public int Minutes { get; set; }
        public List<Field> Fields { get; set; }
        public List<Question> Questions { get; set; }
        public List<ProgramTemplate> Templates { get; set; }
        public bool NetworkTime { get; set; }
        public bool ShowPoints { get; set; }
        private string openingInstructions = DefaultPreExamInstructions;
        private bool openingSpecified;
        public string PreExamInstructions { get { return openingInstructions; } set { openingInstructions = value; openingSpecified = true; } }

        // An omitted authenticated v1 opening has the original wire-format default.
        internal const string Version1DefaultOpening = "确认试卷包后填写身份信息。开始考试后，倒计时持续运行，退出程序后可恢复原答卷。";
        internal void RestoreVersion1Opening() { if (!openingSpecified) openingInstructions = Version1DefaultOpening; }
        public Machine GlobalMachine { get; set; }
        public List<string> MachineOverrides { get; set; }
        public Dictionary<string, Node> GlobalFiles { get; set; }
        public Dictionary<string, string> GlobalEnv { get; set; }

        public const string DefaultPreExamInstructions = "Check the exam package and enter your details. Once the exam starts, the timer keeps running. Reopen the program to resume the same attempt.";

        public Exam()
        {
            NetworkTime = true;
            ShowPoints = true;
            Version = 1;
            Title = "Linux Practical Exam";
            Minutes = 40;
            Email = "";
            Instructions = "";
            Fields = new List<Field>();
            Questions = new List<Question>();
            Templates = new List<ProgramTemplate>();
            MachineOverrides = new List<string>();
            GlobalFiles = new Dictionary<string, Node>(StringComparer.Ordinal);
            GlobalEnv = new Dictionary<string, string>(StringComparer.Ordinal);
        }

        internal bool UsesGlobalMachine(Question question)
        {
            return GlobalMachine != null && !MachineOverrides.Contains(question.Id, StringComparer.OrdinalIgnoreCase);
        }

        internal Dictionary<string, Node> EffectiveFiles(Question question)
        {
            return MergeFiles(GlobalFiles, question.Initial.Files);
        }

        private static Dictionary<string, Node> MergeFiles(Dictionary<string, Node> global, Dictionary<string, Node> local)
        {
            if (global.Count == 0 || local == null) return local;
            var files = new Dictionary<string, Node>(StringComparer.Ordinal);
            foreach (var pair in global)
            {
                bool shadowed = false;
                for (int slash = pair.Key.LastIndexOf('/'); slash > 0; slash = pair.Key.LastIndexOf('/', slash - 1))
                {
                    Node ancestor;
                    if (!local.TryGetValue(pair.Key.Substring(0, slash), out ancestor) || ancestor == null || ancestor.Dir) continue;
                    shadowed = true;
                    break;
                }
                if (!shadowed) files.Add(pair.Key, pair.Value);
            }
            foreach (var pair in local) files[pair.Key] = pair.Value;
            return files;
        }

        internal Scene CreateEffectiveScene(Question question)
        {
            var scene = Json.Clone(question.Initial);
            ApplyGlobalSettings(question, scene);
            return scene;
        }

        private void ApplyGlobalSettings(Question question, Scene scene)
        {
            if (UsesGlobalMachine(question)) scene.Machine = Json.Clone(GlobalMachine);
            if (GlobalFiles.Count != 0) scene.Files = MergeFiles(Json.Clone(GlobalFiles), scene.Files);
            if (GlobalEnv.Count != 0)
            {
                var env = new Dictionary<string, string>(GlobalEnv, StringComparer.Ordinal);
                foreach (var pair in scene.Env) env[pair.Key] = pair.Value;
                scene.Env = env;
            }
        }

        internal Exam MaterializeScenes()
        {
            var paper = Json.Clone(this);
            foreach (var question in paper.Questions) ApplyGlobalSettings(question, question.Initial);
            paper.GlobalMachine = null;
            paper.MachineOverrides.Clear();
            paper.GlobalFiles.Clear();
            paper.GlobalEnv.Clear();
            return paper;
        }

        internal bool HasGlobalSettings
        {
            get { return GlobalMachine != null || MachineOverrides.Count != 0 || GlobalFiles.Count != 0 || GlobalEnv.Count != 0; }
        }
    }

    public class Field
    {
        public string Id { get; set; }
        public string Label { get; set; }
        public bool Required { get; set; }
        public bool Filename { get; set; }
        public bool Match { get; set; }
        public bool Report { get; set; }
    }

    public class Question
    {
        public string Id { get; set; }
        public string Prompt { get; set; }
        public bool Bonus { get; set; }
        public string Notes { get; set; }
        public List<Part> Parts { get; set; }
        public Scene Initial { get; set; }

        public Question()
        {
            Parts = new List<Part>();
            Initial = new Scene();
        }
    }

    public class Part
    {
        public string Id { get; set; }
        public string Prompt { get; set; }
        public decimal Points { get; set; }
    }

    public class Node
    {
        private bool legacyExecutable;
        private string mode;
        private int modeBits;

        public bool Dir { get; set; }
        public string Text { get; set; }
        public long Size { get; set; }
        public bool Executable
        {
            get { return mode == null ? legacyExecutable : AllowsOwner(1); }
            set { legacyExecutable = value; }
        }
        public Dictionary<string, Node> Members { get; set; }
        public long? ModifiedOrder { get; set; }
        public string Mode
        {
            get { return mode; }
            set
            {
                int parsed = 0;
                if (value != null && !TryParseMode(value, out parsed))
                    throw new ArgumentException("Mode must be a three- or four-digit octal string.");
                mode = value;
                modeBits = parsed;
            }
        }

        internal int EffectiveMode
        {
            get { return mode != null ? modeBits : (Dir || legacyExecutable ? 0x1ed : 0x1a4); }
        }

        internal bool AllowsOwner(int access) { return ((EffectiveMode >> 6) & access) == access; }

        internal void SetMode(int bits) { Mode = ModeText(bits); }

        internal Node WithModification(long order)
        {
            var copy = (Node)MemberwiseClone();
            copy.ModifiedOrder = order;
            return copy;
        }

        internal Node RenumberModifications(Dictionary<long, long> orders)
        {
            var copy = (Node)MemberwiseClone();
            if (ModifiedOrder.HasValue) copy.ModifiedOrder = orders[ModifiedOrder.Value];
            if (Members != null)
                copy.Members = Members.ToDictionary(member => member.Key, member => member.Value.RenumberModifications(orders), StringComparer.Ordinal);
            return copy;
        }

        internal static string ModeText(int bits) { return Convert.ToString(bits, 8).PadLeft(4, '0'); }

        internal static bool TryParseMode(string value, out int bits)
        {
            bits = 0;
            if (value == null || value.Length < 3 || value.Length > 4) return false;
            foreach (char digit in value)
            {
                if (digit < '0' || digit > '7') return false;
                bits = (bits << 3) + digit - '0';
            }
            return true;
        }

        public Node()
        {
            Text = "";
        }
    }

    public class Scene
    {
        public string Cwd { get; set; }
        public Dictionary<string, Node> Files { get; set; }
        public Dictionary<string, string> Env { get; set; }
        public List<string> Trace { get; set; }
        public Machine Machine { get; set; }
        public List<ProgramTemplate> Templates { get; set; }
        public int ExitCode { get; set; }
        public string Mode { get; set; }
        public Dictionary<string, string> Editor { get; set; }

        internal Dictionary<string, decimal> DiskBaseline;
        private long? lastModificationOrder;

        private static IEnumerable<Node> WithArchiveMembers(Node node)
        {
            yield return node;
            if (node.Members != null)
                foreach (Node member in node.Members.Values.SelectMany(WithArchiveMembers)) yield return member;
        }

        internal void PrepareModificationOrder()
        {
            var nodes = Files.Values.SelectMany(WithArchiveMembers);
            if (!lastModificationOrder.HasValue)
                lastModificationOrder = nodes.Select(node => node.ModifiedOrder.GetValueOrDefault()).DefaultIfEmpty().Max();
            // Leave room for all writes in a batch, including copies of archived modification orders.
            if (lastModificationOrder.Value < long.MaxValue / 2) return;
            var oldOrders = nodes.Where(node => node.ModifiedOrder.HasValue)
                .Select(node => node.ModifiedOrder.Value).Distinct().OrderBy(order => order);
            var newOrders = oldOrders.Select((order, index) => new { order, rank = (long)index + 1 })
                .ToDictionary(entry => entry.order, entry => entry.rank);
            foreach (var file in Files.ToArray()) Files[file.Key] = file.Value.RenumberModifications(newOrders);
            lastModificationOrder = newOrders.Count;
        }

        internal long NextModificationOrder()
        {
            PrepareModificationOrder();
            lastModificationOrder++;
            return lastModificationOrder.Value;
        }

        internal Scene StageFiles()
        {
            // File helpers replace nodes on metadata changes so an abandoned stage leaves the live nodes intact.
            return new Scene {
                Cwd = Cwd,
                Files = new Dictionary<string, Node>(Files, StringComparer.Ordinal),
                Machine = Machine,
                DiskBaseline = DiskBaseline,
                lastModificationOrder = lastModificationOrder
            };
        }

        internal void CommitFiles(Scene stage)
        {
            Files = stage.Files;
            DiskBaseline = stage.DiskBaseline;
            lastModificationOrder = stage.lastModificationOrder;
        }

        public Scene()
        {
            Cwd = "/";
            Files = new Dictionary<string, Node>();
            Files["/"] = new Node
            {
                Dir = true
            };
            Env = new Dictionary<string, string>();
            Trace = new List<string>();
            Machine = new Machine();
            Templates = new List<ProgramTemplate>();
            Mode = "";
            Editor = new Dictionary<string, string>();
        }
    }

    public class Answer
    {
        public int Version { get; set; }
        public string ExamId { get; set; }
        public string Attempt { get; set; }
        public Dictionary<string, string> Identity { get; set; }
        public string Started { get; set; }
        public string StartedLocal { get; set; }
        public string Deadline { get; set; }
        public string Submitted { get; set; }
        public string SubmittedLocal { get; set; }
        public string Reason { get; set; }
        public string Current { get; set; }
        public Dictionary<string, Scene> Scenes { get; set; }
        public Dictionary<string, string> Text { get; set; }
        public List<Record> Events { get; set; }
        public Exam Paper { get; set; }

        public Answer()
        {
            Version = 1;
            Identity = new Dictionary<string, string>();
            Scenes = new Dictionary<string, Scene>();
            Text = new Dictionary<string, string>();
            Events = new List<Record>();
        }
    }

    public class Record
    {
        public string Time { get; set; }
        public string LocalTime { get; set; }
        public string NetworkUtc { get; set; }
        public string NetworkSource { get; set; }
        public string NetworkStatus { get; set; }
        public double? NetworkOffsetSeconds { get; set; }
        public string Kind { get; set; }
        public string Question { get; set; }
        public string Part { get; set; }
        public string Cwd { get; set; }
        public string Input { get; set; }
        public string Output { get; set; }
        public int Status { get; set; }
        public List<VimActionResult> VimActions { get; set; }
    }

    public class VimActionResult
    {
        public string Action { get; set; }
        public int Status { get; set; }
        public string Message { get; set; }
    }

    public static class Json
    {
        // Keep the released paper's original fields and order for both package modes.
        internal static IDictionary<string, object> PaperRecord(Exam exam, bool includeDisplay)
        {
            var record = new Dictionary<string, object> {
                { "Version", exam.Version }, { "Id", exam.Id }, { "Title", exam.Title },
                { "Instructions", exam.Instructions }, { "Email", exam.Email }, { "Minutes", exam.Minutes },
                { "Fields", exam.Fields }, { "Questions", exam.Questions }, { "Templates", exam.Templates },
                { "NetworkTime", exam.NetworkTime }
            };
            if (includeDisplay)
            {
                record.Add("ShowPoints", exam.ShowPoints);
                record.Add("PreExamInstructions", exam.PreExamInstructions);
            }
            return record;
        }

        private sealed class ExamConverter : JavaScriptConverter
        {
            public override IEnumerable<Type> SupportedTypes { get { return new[] { typeof(Exam) }; } }

            public override IDictionary<string, object> Serialize(object value, JavaScriptSerializer serializer)
            {
                var exam = (Exam)value;
                var record = PaperRecord(exam, true);
                if (exam.GlobalMachine != null) record.Add("GlobalMachine", exam.GlobalMachine);
                if (exam.MachineOverrides == null || exam.MachineOverrides.Count != 0) record.Add("MachineOverrides", exam.MachineOverrides);
                if (exam.GlobalFiles == null || exam.GlobalFiles.Count != 0) record.Add("GlobalFiles", exam.GlobalFiles);
                if (exam.GlobalEnv == null || exam.GlobalEnv.Count != 0) record.Add("GlobalEnv", exam.GlobalEnv);
                return record;
            }

            public override object Deserialize(IDictionary<string, object> record, Type type, JavaScriptSerializer serializer)
            {
                return S().ConvertToType<Exam>(record);
            }
        }

        // Teacher keys contain a digest of the serialized paper. Preserve the
        // original Node field order and omit Mode for legacy file records.
        private sealed class NodeConverter : JavaScriptConverter
        {
            public override IEnumerable<Type> SupportedTypes { get { return new[] { typeof(Node) }; } }

            public override IDictionary<string, object> Serialize(object value, JavaScriptSerializer serializer)
            {
                var node = (Node)value;
                var record = new Dictionary<string, object> {
                    { "Dir", node.Dir }, { "Text", node.Text }, { "Size", node.Size },
                    { "Executable", node.Executable }, { "Members", node.Members }
                };
                if (node.Mode != null) record.Add("Mode", node.Mode);
                if (node.ModifiedOrder.HasValue) record.Add("ModifiedOrder", node.ModifiedOrder.Value);
                return record;
            }

            public override object Deserialize(IDictionary<string, object> record, Type type, JavaScriptSerializer serializer)
            {
                return S().ConvertToType<Node>(record);
            }
        }

        private sealed class ProgramTemplateConverter : JavaScriptConverter
        {
            public override IEnumerable<Type> SupportedTypes { get { return new[] { typeof(ProgramTemplate) }; } }

            public override IDictionary<string, object> Serialize(object value, JavaScriptSerializer serializer)
            {
                var template = (ProgramTemplate)value;
                var record = new Dictionary<string, object> {
                    { "SchemaVersion", template.SchemaVersion }, { "Name", template.Name }, { "Aliases", template.Aliases },
                    { "Arguments", template.Arguments }, { "Rules", template.Rules }, { "Help", template.Help },
                    { "Version", template.Version }, { "UsageError", template.UsageError },
                    { "NoMatchError", template.NoMatchError }, { "NoMatchExitCode", template.NoMatchExitCode }
                };
                // Keep existing teacher-key paper digests valid for templates using the legacy interpolation rules.
                if (template.EnablePlaceholderFilters) record.Add("EnablePlaceholderFilters", true);
                return record;
            }

            public override object Deserialize(IDictionary<string, object> record, Type type, JavaScriptSerializer serializer)
            {
                return S().ConvertToType<ProgramTemplate>(record);
            }
        }

        private static readonly JavaScriptConverter[] Converters = { new NodeConverter(), new ExamConverter(), new ProgramTemplateConverter() };

        static JavaScriptSerializer S()
        {
            return new JavaScriptSerializer
            {
                MaxJsonLength = 33554432,
                RecursionLimit = 96
            };
        }

        public static string Dump(object v)
        {
            var serializer = S();
            serializer.RegisterConverters(Converters);
            return serializer.Serialize(v);
        }

        public static T Parse<T>(string s)
        {
            return S().Deserialize<T>(s);
        }

        public static T Clone<T>(T v)
        {
            return Parse<T>(Dump(v));
        }

        public static T Load<T>(string path)
        {
            return Parse<T>(File.ReadAllText(path));
        }
    }
}
