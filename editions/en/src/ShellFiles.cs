using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace LinuxExam
{
    public static partial class Shell
    {
        private static string Home(Scene scene)
        {
            string home;
            if (scene.Env.TryGetValue("HOME", out home)) return home;
            if (scene.Files.ContainsKey("/home/student")) return "/home/student";
            return "/";
        }

        public static string Path(Scene scene, string path)
        {
            return NormalizePath(scene.Cwd, path);
        }

        internal static string ResolvePath(Scene scene, string path)
        {
            return ResolvePath(scene, scene.Cwd, path);
        }

        internal static bool TryResolvePath(Scene scene, string path, out string absolute)
        {
            try { absolute = ResolvePath(scene, path); return true; }
            catch (ShellError) { absolute = null; return false; }
        }

        private static string ResolvePath(Scene scene, string cwd, string path)
        {
            string absolute = NormalizePath(cwd, path, directory => RequireDirectoryAccess(scene, directory, 1));
            Node node;
            if (path.EndsWith("/", StringComparison.Ordinal) && TryLookup(scene, absolute, out node) && !node.Dir)
                throw new ShellError(absolute + ": not a directory.", missingPath: true);
            return absolute;
        }

        private static string NormalizePath(string cwd, string path, Action<string> search = null)
        {
            if (String.IsNullOrEmpty(path)) throw new ShellError("Empty filename.");
            if (path.Length > 4096 || path.IndexOf('\0') >= 0) throw new ShellError("Invalid or excessively long filename.");
            var parts = new List<string>();
            string absolute = path.StartsWith("/") ? path : cwd + "/" + path;
            foreach (string part in absolute.Split('/'))
            {
                if (part == "") continue;
                if (part == "." || part == "..")
                {
                    if (search != null) search("/" + String.Join("/", parts));
                    if (part == ".") continue;
                }
                if (part == "..")
                {
                    if (parts.Count > 0) parts.RemoveAt(parts.Count - 1);
                }
                else parts.Add(part);
            }
            return "/" + String.Join("/", parts);
        }

        private static string Parent(string path)
        {
            int slash = path.LastIndexOf('/');
            return slash > 0 ? path.Substring(0, slash) : "/";
        }

        private static string Base(string path)
        {
            return path.Substring(path.LastIndexOf('/') + 1);
        }

        private static bool Below(string parent, string candidate)
        {
            return candidate.Length > parent.Length &&
                candidate.StartsWith(parent == "/" ? "/" : parent + "/", StringComparison.Ordinal);
        }

        private static string Combine(string directory, string name)
        {
            return directory == "/" ? "/" + name : directory + "/" + name;
        }

        private static Node RequireNode(Scene scene, string path)
        {
            RequireTraversal(scene, path);
            Node node;
            if (!scene.Files.TryGetValue(path, out node)) throw new ShellError(path + ": no such file or directory.", missingPath: true);
            return node;
        }

        private static Node RequireDir(Scene scene, string path)
        {
            Node node = RequireNode(scene, path);
            if (!node.Dir) throw new ShellError(path + ": not a directory.", missingPath: true);
            return node;
        }

        private static string BlockedAncestor(IDictionary<string, Node> files, string path)
        {
            string blocked = null;
            while (path != "/")
            {
                path = Parent(path);
                Node node;
                if (!files.TryGetValue(path, out node) || !node.Dir || !node.AllowsOwner(1)) blocked = path;
            }
            return blocked;
        }

        private static void RequireTraversal(Scene scene, string path)
        {
            string blocked = BlockedAncestor(scene.Files, path);
            if (blocked == null) return;
            Node node;
            if (!scene.Files.TryGetValue(blocked, out node)) throw new ShellError(blocked + ": no such file or directory.", missingPath: true);
            if (!node.Dir) throw new ShellError(blocked + ": not a directory.", missingPath: true);
            throw Denied(blocked);
        }

        internal static bool TryLookup(Scene scene, string path, out Node node)
        {
            node = null;
            return BlockedAncestor(scene.Files, path) == null && scene.Files.TryGetValue(path, out node);
        }

        internal static bool HasAccess(IDictionary<string, Node> files, string absolutePath, int mask)
        {
            Node node;
            return BlockedAncestor(files, absolutePath) == null && files.TryGetValue(absolutePath, out node) && node.AllowsOwner(mask);
        }

        private static ShellError Denied(string path) { return new ShellError(path + ": permission denied."); }

        internal static Node RequireAccess(Scene scene, string path, int mask)
        {
            return RequireMode(RequireNode(scene, path), path, mask);
        }

        private static Node RequireDirectoryAccess(Scene scene, string path, int mask)
        {
            return RequireMode(RequireDir(scene, path), path, mask);
        }

        private static Node RequireMode(Node node, string path, int mask)
        {
            if (!node.AllowsOwner(mask)) throw Denied(path);
            return node;
        }

        internal static Node RequireWritableFile(Scene scene, string path)
        {
            RequireTraversal(scene, path);
            Node existing;
            if (scene.Files.TryGetValue(path, out existing))
            {
                if (existing.Dir) throw new ShellError(path + ": is a directory.");
                return RequireMode(existing, path, 2);
            }
            RequireDirectoryAccess(scene, Parent(path), 3);
            return null;
        }

        private static bool IsVirtualNull(Scene scene, string path)
        {
            if (path != "/dev/null" || scene.Files.ContainsKey(path)) return false;
            if (scene.Files.ContainsKey("/dev")) RequireDirectoryAccess(scene, "/dev", 1);
            else RequireDirectoryAccess(scene, "/", 1);
            return true;
        }

        public static string ReadFile(Scene scene, string absolute)
        {
            if (IsVirtualNull(scene, absolute)) return "";
            return ReadFileText(RequireReadableFile(scene, absolute), absolute);
        }

        private static Node RequireReadableFile(Scene scene, string absolute)
        {
            Node node = RequireAccess(scene, absolute, 4);
            if (node.Dir) throw new ShellError(absolute + ": is a directory.");
            return node;
        }

        private static string ReadFileText(Node node, string absolute)
        {
            if (node.Members != null) throw new ShellError(absolute + ": archive file. Use tar to list or extract it.");
            return node.Text ?? "";
        }

        public static void WriteFile(Scene scene, string absolute, string text, bool append = false)
        {
            if (IsVirtualNull(scene, absolute)) return;
            Node existing = RequireWritableFile(scene, absolute);
            if (append && existing != null)
            {
                if (text.Length == 0) return;
                if (existing.Members != null) throw new ShellError(absolute + ": cannot append text to an archive. Rebuild it with tar.");
            }
            string prefix = append && existing != null ? existing.Text ?? "" : "";
            if (text.Length > MaxText - prefix.Length) throw new LimitError("File exceeds the simulator's per-file text limit.");
            string content = prefix + text;
            long bytes = Encoding.UTF8.GetByteCount(content);
            if (append && existing != null)
            {
                long added = bytes - Encoding.UTF8.GetByteCount(prefix);
                long original = NodeSize(existing);
                if (added > long.MaxValue - original) throw new ShellError("File size is out of range.");
                bytes = original + added;
            }
            StoreNode(scene, absolute, new Node
            {
                Text = content,
                Size = bytes,
                Executable = existing != null && existing.Executable,
                Mode = existing == null ? null : existing.Mode
            });
        }

        internal static void StoreNode(Scene scene, string path, Node node, bool preserveModification = false)
        {
            Programs.EnsureDiskBaseline(scene);
            long order = scene.NextModificationOrder();
            if (!scene.Files.ContainsKey(path)) MarkModified(scene, Parent(path), order);
            if (!preserveModification) node.ModifiedOrder = order;
            scene.Files[path] = node;
        }

        private static void MarkModified(Scene scene, string path, long order)
        {
            scene.Files[path] = scene.Files[path].WithModification(order);
        }

        private static void Touch(Scene scene, string path, bool noCreate)
        {
            if (noCreate && !scene.Files.ContainsKey(path)) return;
            RequireTraversal(scene, path);
            if (scene.Files.ContainsKey(path)) MarkModified(scene, path, scene.NextModificationOrder());
            else WriteFile(scene, path, "");
        }

        private static void MakeDir(Scene scene, string path, bool parents)
        {
            Node existing;
            if (scene.Files.TryGetValue(path, out existing))
            {
                RequireTraversal(scene, path);
                if (existing.Dir && parents) return;
                throw new ShellError(path + ": file or directory already exists.");
            }
            string parent = Parent(path);
            if (!scene.Files.ContainsKey(parent) && parents) MakeDir(scene, parent, true);
            RequireDirectoryAccess(scene, parent, 3);
            StoreNode(scene, path, new Node { Dir = true });
        }

        private static Node CloneNode(Node source)
        {
            return new Node
            {
                Dir = source.Dir,
                Text = source.Text,
                Size = source.Size,
                Executable = source.Executable,
                Mode = source.Mode,
                ModifiedOrder = source.ModifiedOrder,
                Members = source.Members == null ? null : source.Members.ToDictionary(pair => pair.Key, pair => CloneNode(pair.Value))
            };
        }

        private const int ExecuteBits = 0x049; // 0111
        private const int SetIdBits = 0xc00; // 06000
        private const int StickyBit = 0x200; // 01000
        private const int AllModeBits = 0xfff; // 07777
        private const int DefaultUmask = 0x012; // 0022
        private const int DefaultCopyBits = 0x1ff & ~DefaultUmask;

        private static void ChangeMode(Scene scene, List<string> args)
        {
            bool recursive = false, options = true;
            string spec = null;
            var operands = new List<string>();
            foreach (string arg in args)
            {
                if (options && arg == "--") options = false;
                else if (options && (arg == "-R" || arg == "--recursive")) recursive = true;
                else if (spec == null) spec = arg;
                else if (options && arg.Length > 1 && arg[0] == '-') throw new ShellError("chmod: unsupported option: " + arg);
                else operands.Add(arg);
            }
            RequireArgs(operands, 1, "chmod [-R] mode file...");
            var change = ParseModeChange(spec);
            var errors = new List<string>();
            foreach (string operand in operands)
            {
                try
                {
                    string path = ResolvePath(scene, operand);
                    Node node = RequireNode(scene, path);
                    if (!recursive || !node.Dir)
                    {
                        node.SetMode(change(node));
                        continue;
                    }

                    var changes = new List<KeyValuePair<Node, int>>();
                    foreach (var entry in scene.Files.Where(pair => pair.Key == path || Below(path, pair.Key)))
                    {
                        int bits = change(entry.Value);
                        if (entry.Value.Dir && !entry.Value.AllowsOwner(5) && ((bits >> 6) & 5) != 5)
                            throw Denied(entry.Key);
                        changes.Add(new KeyValuePair<Node, int>(entry.Value, bits));
                    }
                    foreach (var entry in changes) entry.Key.SetMode(entry.Value);
                }
                catch (ShellError ex) { errors.Add(ex.Message); }
            }
            if (errors.Count != 0) throw new ShellError(String.Join("\n", errors));
        }

        private static Func<Node, int> ParseModeChange(string spec)
        {
            int number;
            if (TryChmodNumber(spec, out number))
                return node => node.Dir && spec.Length < 5 ? number | (node.EffectiveMode & SetIdBits) : number;

            var changes = new List<Func<int, bool, int>>();
            foreach (string clause in spec.Split(','))
            {
                Match symbolic = Regex.Match(clause, @"\A([ugoa]*)([+=-](?:[rwxXst]*|[ugo]))+\z");
                if (symbolic.Success)
                {
                    string who = symbolic.Groups[1].Value;
                    foreach (Capture action in symbolic.Groups[2].Captures)
                    {
                        char operation = action.Value[0];
                        string permissions = action.Value.Substring(1);
                        changes.Add((bits, directory) => ApplySymbolicMode(bits, directory, who, operation, permissions));
                    }
                }
                else if (clause.Length > 1 && "+-=".Contains(clause[0]) && TryChmodNumber(clause.Substring(1), out number))
                {
                    int bitsToApply = number;
                    char operation = clause[0];
                    changes.Add((bits, directory) => ApplyModeOperation(bits, operation, bitsToApply, AllModeBits));
                }
                else throw new ShellError("chmod: unsupported mode: " + spec);
            }
            return node => changes.Aggregate(node.EffectiveMode, (bits, change) => change(bits, node.Dir));
        }

        private static bool TryChmodNumber(string value, out int bits)
        {
            bits = 0;
            if (value.Length == 0) return false;
            foreach (char digit in value)
            {
                if (digit < '0' || digit > '7') return false;
                bits = (bits << 3) + digit - '0';
                if (bits > AllModeBits) return false;
            }
            return true;
        }

        private static int ApplySymbolicMode(int bits, bool directory, string who, char operation, string permissions)
        {
            bool all = who.Length == 0 || who.Contains('a');
            int affected = 0;
            if (all || who.Contains('u')) affected |= 0x9c0; // 04700
            if (all || who.Contains('g')) affected |= 0x438; // 02070
            if (all || who.Contains('o')) affected |= 0x207; // 01007

            int value;
            if (permissions == "u") value = ((bits >> 6) & 7) * ExecuteBits;
            else if (permissions == "g") value = ((bits >> 3) & 7) * ExecuteBits;
            else if (permissions == "o") value = (bits & 7) * ExecuteBits;
            else
            {
                value = 0;
                if (permissions.Contains('r')) value |= 4 * ExecuteBits;
                if (permissions.Contains('w')) value |= 2 * ExecuteBits;
                if (permissions.Contains('x') || (permissions.Contains('X') && (directory || (bits & ExecuteBits) != 0)))
                    value |= ExecuteBits;
                if (permissions.Contains('s')) value |= SetIdBits;
                if (permissions.Contains('t')) value |= StickyBit;
            }
            value &= affected;
            if (directory) affected &= ~(SetIdBits & ~value);
            if (who.Length == 0) value &= ~DefaultUmask;
            return ApplyModeOperation(bits, operation, value, affected);
        }

        private static int ApplyModeOperation(int bits, char operation, int value, int affected)
        {
            switch (operation)
            {
                case '+': return bits | value;
                case '-': return bits & ~value;
                default: return (bits & ~affected) | value;
            }
        }

        private static string PermissionListing(Node node)
        {
            var display = new StringBuilder(node.Dir ? "d" : "-");
            int bits = node.EffectiveMode;
            for (int group = 2; group >= 0; group--)
            {
                int access = (bits >> (3 * group)) & 7;
                bool execute = (access & 1) != 0;
                bool special = (bits & (StickyBit << group)) != 0;
                display.Append((access & 4) != 0 ? 'r' : '-');
                display.Append((access & 2) != 0 ? 'w' : '-');
                display.Append(special ? (group == 0 ? (execute ? 't' : 'T') : (execute ? 's' : 'S')) : (execute ? 'x' : '-'));
            }
            return display.ToString();
        }

        private static List<string> ExpandGlob(Scene scene, string value, string pattern)
        {
            var paths = new List<string> { "" };
            string[] parts = pattern.Split('/');
            foreach (string part in parts)
            {
                var next = new List<string>();
                bool wildcard = false;
                var regex = new StringBuilder("^");
                for (int i = 0; i < part.Length; i++)
                {
                    char c = part[i];
                    if (c == '\\' && i + 1 < part.Length) regex.Append(Regex.Escape(part[++i].ToString()));
                    else if (c == '*') { regex.Append(".*"); wildcard = true; }
                    else if (c == '?') { regex.Append('.'); wildcard = true; }
                    else if (c == '[')
                    {
                        int close = part.IndexOf(']', i + 1);
                        if (close > i + 1)
                        {
                            string content = part.Substring(i + 1, close - i - 1);
                            if (Regex.IsMatch(content, @"^!?[a-zA-Z0-9_-]+$"))
                            {
                                regex.Append('[');
                                if (content[0] == '!') regex.Append('^').Append(content.Substring(1));
                                else regex.Append(content);
                                regex.Append(']');
                                i = close;
                                wildcard = true;
                            }
                            else regex.Append("\\[");
                        }
                        else regex.Append("\\[");
                    }
                    else regex.Append(Regex.Escape(c.ToString()));
                }
                Regex match = null;
                if (wildcard)
                {
                    try { match = new Regex(regex.Append('$').ToString(), RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100)); }
                    catch (ArgumentException) { return new List<string>(); }
                }
                foreach (string path in paths)
                {
                    if (!wildcard)
                    {
                        string literal = Regex.Replace(part, @"\\([*?\[\]\\])", "$1");
                        next.Add((path == "" && !value.StartsWith("/") ? "" : path + "/") + literal);
                        continue;
                    }
                    string current;
                    try { current = path == "" ? (value.StartsWith("/") ? "/" : scene.Cwd) : ResolvePath(scene, path); }
                    catch (ShellError) { continue; }
                    Node directory;
                    if (!TryLookup(scene, current, out directory) || !directory.Dir || !directory.AllowsOwner(4)) continue;
                    foreach (string child in scene.Files.Keys.Where(key => key != "/" && Parent(key) == current))
                    {
                        string name = Base(child);
                        if (name.StartsWith(".") && !part.StartsWith(".")) continue;
                        bool matches;
                        try { matches = match.IsMatch(name); }
                        catch (RegexMatchTimeoutException) { throw new ShellError("Wildcard matching timed out."); }
                        if (!matches) continue;
                        next.Add((path == "" && !value.StartsWith("/") ? "" : path + "/") + name);
                    }
                }
                // The initial empty component of an absolute pattern denotes the root.
                paths = next;
                if (part == "" && paths.Count == 1 && paths[0] == "/") paths[0] = "";
                if (paths.Count > 1024) throw new LimitError("Too many paths matched the wildcard.");
            }
            return paths.Where(path => path != "" && IsGlobMatch(scene, path))
                .Distinct(StringComparer.Ordinal).OrderBy(path => path, StringComparer.Ordinal).ToList();
        }

        private static bool IsGlobMatch(Scene scene, string path)
        {
            try
            {
                string resolved = ResolvePath(scene, path);
                return HasAccess(scene.Files, resolved, 0);
            }
            catch (ShellError) { return false; }
        }

        private sealed class Options
        {
            public readonly HashSet<char> Flags = new HashSet<char>();
            public readonly List<string> Args = new List<string>();
            public char ListSort;
            public bool Has(char flag) { return Flags.Contains(flag); }
        }

        private static Options ParseOptions(IEnumerable<string> args, string supported, params string[] supportedLongOptions)
        {
            var options = new Options();
            bool optionsEnd = false;
            foreach (string arg in args)
            {
                if (!optionsEnd && arg == "--") optionsEnd = true;
                else if (!optionsEnd && arg.Length > 1 && arg[0] == '-')
                {
                    if (supportedLongOptions.Contains(arg, StringComparer.Ordinal)) continue;
                    foreach (char option in arg.Substring(1))
                    {
                        if (!supported.Contains(option))
                            throw new ShellError("Unsupported option: " + arg);
                        options.Flags.Add(option);
                        if (option == 't' || option == 'S') options.ListSort = option;
                    }
                }
                else options.Args.Add(arg);
            }
            return options;
        }

        private static void RequireArgs(List<string> args, int count, string usage)
        {
            if (args.Count < count) throw new ShellError("Usage: " + usage);
        }

        private static string ListDirectory(Scene scene, List<string> args)
        {
            var parsed = ParseOptions(args, "laAhdtrS1", "--color", "--color=auto", "--color=always", "--color=never");
            var output = new StringBuilder();
            if (parsed.Args.Count == 0) parsed.Args.Add(".");
            IEnumerable<KeyValuePair<string, Node>> operands = parsed.Args.Select(operand =>
                new KeyValuePair<string, Node>(operand, RequireNode(scene, ResolvePath(scene, operand))));
            if (parsed.ListSort == 't')
            {
                operands = SortListing(operands, parsed);
                if (!parsed.Has('d')) operands = operands.OrderBy(entry => entry.Value.Dir);
            }
            foreach (var entry in operands)
            {
                string operand = entry.Key;
                Node root = entry.Value;
                if (!root.Dir || parsed.Has('d'))
                {
                    AddOutput(output, FileListing(operand, root, parsed));
                    continue;
                }
                string path = Path(scene, operand);
                RequireMode(root, path, parsed.Has('l') || parsed.Has('S') || parsed.Has('t') ? 5 : 4);
                if (parsed.Args.Count > 1)
                {
                    if (output.Length > 0) AddOutput(output, "\n");
                    AddOutput(output, operand + ":\n");
                }
                IEnumerable<KeyValuePair<string, Node>> children = scene.Files.Where(pair => pair.Key != "/" && Parent(pair.Key) == path)
                    .Select(pair => new KeyValuePair<string, Node>(Base(pair.Key), pair.Value))
                    .Where(pair => parsed.Has('a') || parsed.Has('A') || !pair.Key.StartsWith(".", StringComparison.Ordinal));
                if (parsed.Has('a') && parsed.ListSort == 't')
                {
                    children = children.Concat(new[] {
                        new KeyValuePair<string, Node>(".", root),
                        new KeyValuePair<string, Node>("..", scene.Files[Parent(path)])
                    });
                }
                else if (parsed.Has('a'))
                {
                    AddOutput(output, FileListing(".", root, parsed));
                    AddOutput(output, FileListing("..", scene.Files[Parent(path)], parsed));
                }
                foreach (var child in SortListing(children, parsed)) AddOutput(output, FileListing(child.Key, child.Value, parsed));
            }
            return output.ToString();
        }

        private static IEnumerable<KeyValuePair<string, Node>> SortListing(IEnumerable<KeyValuePair<string, Node>> entries, Options options)
        {
            switch (options.ListSort)
            {
                case 't':
                    entries = entries.OrderByDescending(entry => entry.Value.ModifiedOrder).ThenBy(entry => entry.Key, StringComparer.Ordinal);
                    break;
                case 'S':
                    entries = entries.OrderByDescending(entry => NodeSize(entry.Value)).ThenBy(entry => entry.Key, StringComparer.Ordinal);
                    break;
                default:
                    entries = entries.OrderBy(entry => entry.Key, StringComparer.Ordinal);
                    break;
            }
            return options.Has('r') ? entries.Reverse() : entries;
        }

        private static string FileListing(string name, Node node, Options options)
        {
            if (!options.Has('l')) return name + "\n";
            string permissions = PermissionListing(node);
            long bytes = NodeSize(node);
            string size = options.Has('h') ? HumanSize(bytes) : bytes.ToString(CultureInfo.InvariantCulture);
            return String.Format(CultureInfo.InvariantCulture, "{0} 1 student student {1,9} {2}\n", permissions, size, name);
        }

        private static string HumanSize(long size)
        {
            string[] units = { "", "K", "M", "G", "T", "P", "E" };
            double value = size;
            int unit = 0;
            while (value >= 1024 && unit < units.Length - 1) { value /= 1024; unit++; }
            return value.ToString("0.#", CultureInfo.InvariantCulture) + units[unit];
        }

        internal static long NodeSize(Node node)
        {
            return node.Dir ? 0 : node.Size > 0 ? node.Size : Encoding.UTF8.GetByteCount(node.Text ?? "");
        }

        private static long SumSizes(IEnumerable<Node> nodes)
        {
            long total = 0;
            foreach (Node node in nodes)
            {
                long bytes = NodeSize(node);
                if (bytes > Int64.MaxValue - total) throw new ShellError("Total file size is out of range.");
                total += bytes;
            }
            return total;
        }

        private static long DiskSize(Scene scene, string path)
        {
            return SumSizes(scene.Files.Where(x => x.Key == path || Below(path, x.Key)).Select(pair => pair.Value));
        }

        private static string DiskUsage(Scene scene, List<string> args)
        {
            args = args.Select(arg => arg == "--max-depth=1" ? "-d1" : arg).ToList();
            int depth = Int32.MaxValue;
            for (int i = 0; i < args.Count; i++)
            {
                if (args[i] == "--") break;
                if (args[i] == "-d")
                {
                    if (i + 1 >= args.Count || !Int32.TryParse(args[i + 1], out depth) || depth < 0)
                        throw new ShellError("du -d requires a nonnegative integer.");
                    args.RemoveRange(i, 2);
                    i--;
                }
                else if (args[i].StartsWith("-d") || args[i].StartsWith("--max-depth="))
                {
                    int start = args[i][1] == 'd' ? 2 : 12;
                    if (!Int32.TryParse(args[i].Substring(start), out depth) || depth < 0)
                        throw new ShellError("du -d requires a nonnegative integer.");
                    args.RemoveAt(i--);
                }
            }
            var parsed = ParseOptions(args, "shakm");
            if (parsed.Args.Count == 0) parsed.Args.Add(".");
            var output = new StringBuilder();
            foreach (string operand in parsed.Args)
            {
                string path = ResolvePath(scene, operand);
                Node node = RequireNode(scene, path);
                if (node.Dir)
                    foreach (var directory in scene.Files.Where(pair => pair.Value.Dir && (pair.Key == path || Below(path, pair.Key))))
                        RequireMode(directory.Value, directory.Key, 5);
                if (node.Dir && !parsed.Has('s'))
                {
                    foreach (var child in scene.Files.Where(pair => Below(path, pair.Key))
                        .Where(pair => pair.Value.Dir || parsed.Has('a')).OrderByDescending(pair => pair.Key, StringComparer.Ordinal))
                    {
                        string relative = child.Key.Substring(path == "/" ? 1 : path.Length + 1);
                        if (relative.Count(c => c == '/') + 1 <= depth)
                            AddOutput(output, UsageLine(DiskSize(scene, child.Key), operand.TrimEnd('/') + "/" + relative, parsed));
                    }
                }
                AddOutput(output, UsageLine(DiskSize(scene, path), operand, parsed));
            }
            return output.ToString();
        }

        private static string UsageLine(long size, string path, Options options)
        {
            long unit = options.Has('m') ? 1048576 : 1024;
            return (options.Has('h') ? HumanSize(size) : (size / unit + (size % unit == 0 ? 0 : 1)).ToString(CultureInfo.InvariantCulture)) + "\t" + path + "\n";
        }

        private static void Remove(Scene scene, List<string> args)
        {
            var parsed = ParseOptions(args, "frRi");
            if (parsed.Args.Count == 0 && parsed.Has('f')) return;
            RequireArgs(parsed.Args, 1, "rm [-r] [-f] file");
            foreach (string operand in parsed.Args)
            {
                string path = ResolvePath(scene, operand);
                if (parsed.Has('f') && !scene.Files.ContainsKey(path))
                {
                    string blocked = BlockedAncestor(scene.Files, path);
                    if (blocked != null && scene.Files.ContainsKey(blocked)) RequireTraversal(scene, path);
                    continue;
                }
                Node node = RequireNode(scene, path);
                string leaf = Base(operand.TrimEnd('/'));
                if (path == "/" || leaf == "." || leaf == "..") throw new ShellError("rm: cannot remove /, . or ..");
                if (node.Dir && !parsed.Has('r') && !parsed.Has('R')) throw new ShellError(path + ": is a directory.");
                if (parsed.Has('i') && !parsed.Has('f')) throw new ShellError("Interactive confirmation is unavailable in simulated rm.");
                RequireDirectoryAccess(scene, Parent(path), 3);
                var entries = scene.Files.Where(pair => pair.Key == path || Below(path, pair.Key)).ToArray();
                var containingChildren = new HashSet<string>(entries.Select(pair => Parent(pair.Key)), StringComparer.Ordinal);
                foreach (var entry in entries)
                    if (entry.Value.Dir) RequireMode(entry.Value, entry.Key, containingChildren.Contains(entry.Key) ? 7 : 5);
                RemovePath(scene, path, entries.Select(entry => entry.Key));
            }
        }

        private static void RemovePath(Scene scene, string path, IEnumerable<string> entries)
        {
            Programs.EnsureDiskBaseline(scene);
            long order = scene.NextModificationOrder();
            foreach (string entry in entries) scene.Files.Remove(entry);
            MarkModified(scene, Parent(path), order);
        }

        private static void Transfer(Context ctx, List<string> args, bool move)
        {
            Scene scene = ctx.Scene;
            var parsed = ParseOptions(args, move ? "fn" : "arRfpn");
            bool preserve = move || parsed.Has('p') || parsed.Has('a');
            RequireArgs(parsed.Args, 2, (move ? "mv" : "cp") + " source destination");
            string dest = ResolvePath(scene, parsed.Args.Last());
            RequireTraversal(scene, dest);
            bool multiple = parsed.Args.Count > 2;
            Node directory;
            bool into = scene.Files.TryGetValue(dest, out directory) && directory.Dir;
            if (multiple && !into) throw new ShellError(dest + ": multiple sources require a destination directory.");
            foreach (string operand in parsed.Args.Take(parsed.Args.Count - 1))
            {
                string source = ResolvePath(scene, operand);
                Node node = RequireNode(scene, source);
                string target = into ? Combine(dest, Base(source)) : dest;
                if (source == "/" || source == target || Below(source, target) || Below(target, source))
                    throw new ShellError("Source and destination overlap: " + source + " -> " + target);
                if (move && parsed.Has('n') && scene.Files.ContainsKey(target)) continue;
                if (node.Dir && !move && !parsed.Has('r') && !parsed.Has('R') && !parsed.Has('a'))
                    throw new ShellError(source + ": copying a directory requires -r.");
                if (move)
                {
                    RequireDirectoryAccess(scene, Parent(source), 3);
                    RequireDirectoryAccess(scene, Parent(target), 3);
                }
                scene.PrepareModificationOrder();
                var entries = scene.Files.Where(pair => pair.Key == source || Below(source, pair.Key))
                    .OrderBy(pair => pair.Key, StringComparer.Ordinal).ToArray();
                var pending = new Dictionary<string, Node>();
                var changedDirectories = new HashSet<string>(StringComparer.Ordinal);
                foreach (var entry in entries)
                {
                    string path = target + entry.Key.Substring(source.Length);
                    Node existing;
                    bool replace = false;
                    if (scene.Files.TryGetValue(path, out existing))
                    {
                        RequireTraversal(scene, path);
                        if (parsed.Has('n') && (!entry.Value.Dir || existing.Dir)) continue;
                        if (existing.Dir != entry.Value.Dir || (move && existing.Dir && scene.Files.Keys.Any(key => Below(path, key))))
                            throw new ShellError(path + ": cannot overwrite destination.");
                    }
                    if (!move)
                    {
                        RequireMode(entry.Value, entry.Key, entry.Value.Dir ? 5 : 4);
                        string parent = Parent(path);
                        if (existing == null)
                        {
                            if (!pending.ContainsKey(parent) || scene.Files.ContainsKey(parent)) RequireDirectoryAccess(scene, parent, 3);
                        }
                        else if (!existing.Dir && !existing.AllowsOwner(2))
                        {
                            if (!parsed.Has('f')) throw Denied(path);
                            RequireDirectoryAccess(scene, parent, 3);
                            replace = true;
                        }
                    }
                    Node copy = CloneNode(entry.Value);
                    if (!preserve && existing != null && !replace)
                    {
                        copy.Executable = existing.Executable;
                        copy.Mode = existing.Mode;
                    }
                    else if (!preserve && (copy.EffectiveMode & ~DefaultCopyBits) != 0)
                        copy.SetMode(copy.EffectiveMode & DefaultCopyBits);
                    pending[path] = copy;
                    if (move || existing == null || replace) changedDirectories.Add(Parent(path));
                }
                if (pending.Count == 0) continue;
                Programs.EnsureDiskBaseline(scene);
                long order = scene.NextModificationOrder();
                foreach (var entry in pending)
                {
                    if (!preserve) entry.Value.ModifiedOrder = order;
                    scene.Files[entry.Key] = entry.Value;
                }
                if (move)
                {
                    foreach (var entry in entries)
                        if (pending.ContainsKey(target + entry.Key.Substring(source.Length))) scene.Files.Remove(entry.Key);
                    changedDirectories.Add(Parent(source));
                    if (node.Dir && pending.ContainsKey(target)) ctx.DirectoryMoved(source, target);
                }
                foreach (string parent in changedDirectories)
                    if (!pending.ContainsKey(parent)) MarkModified(scene, parent, order);
            }
        }

        private static string Archive(Scene scene, List<string> args)
        {
            RequireArgs(args, 1, "tar -czf archive.tar.gz file");
            var parsed = new Options();
            var operands = new List<KeyValuePair<string, string>>();
            string archive = null;
            string baseDir = scene.Cwd;
            for (int i = 0; i < args.Count; i++)
            {
                string arg = args[i];
                if (arg == "--")
                {
                    operands.AddRange(args.Skip(i + 1).Select(name => new KeyValuePair<string, string>(baseDir, name)));
                    break;
                }
                if (arg == "-C" || arg == "--directory")
                {
                    if (++i == args.Count) throw new ShellError("tar -C requires a directory.");
                    baseDir = ResolvePath(scene, baseDir, args[i]);
                    RequireDirectoryAccess(scene, baseDir, 1);
                    continue;
                }
                if (arg == "--gzip") { parsed.Flags.Add('z'); continue; }
                if (arg == "--create") { parsed.Flags.Add('c'); continue; }
                if (arg == "--extract") { parsed.Flags.Add('x'); continue; }
                if (arg == "--list") { parsed.Flags.Add('t'); continue; }
                if (arg == "--verbose") { parsed.Flags.Add('v'); continue; }
                if (arg == "--same-permissions" || arg == "--preserve-permissions") { parsed.Flags.Add('p'); continue; }
                if (arg == "--no-same-permissions") { parsed.Flags.Remove('p'); continue; }
                if (arg == "--file" || arg.StartsWith("--file="))
                {
                    if (arg == "--file" && i + 1 == args.Count) throw new ShellError("tar --file requires an archive name.");
                    archive = ResolvePath(scene, arg == "--file" ? args[++i] : arg.Substring(7));
                    continue;
                }
                if (arg.StartsWith("-") || (i == 0 && Regex.IsMatch(arg, "^[cxtvzpf]+$")))
                {
                    string flags = arg.TrimStart('-');
                    for (int j = 0; j < flags.Length; j++)
                    {
                        char flag = flags[j];
                        if (!"cxtvzpf".Contains(flag)) throw new ShellError("tar: unsupported option: " + arg);
                        parsed.Flags.Add(flag);
                        if (flag != 'f') continue;
                        if (j + 1 < flags.Length && arg.StartsWith("-")) archive = ResolvePath(scene, flags.Substring(j + 1));
                        else
                        {
                            if (++i == args.Count) throw new ShellError("tar -f requires an archive name.");
                            archive = ResolvePath(scene, args[i]);
                        }
                        if (arg.StartsWith("-")) break;
                    }
                }
                else operands.Add(new KeyValuePair<string, string>(baseDir, arg));
            }
            if (archive == null || parsed.Flags.Count(flag => "cxt".Contains(flag)) != 1)
                throw new ShellError("tar requires one of -c, -x or -t, and an archive name with -f.");
            var output = new StringBuilder();
            if (parsed.Has('c'))
            {
                if (operands.Count == 0) throw new ShellError("Usage: tar -czf archive.tar.gz file");
                Node old = RequireWritableFile(scene, archive);
                scene.PrepareModificationOrder();
                var members = new Dictionary<string, Node>();
                foreach (var operand in operands)
                {
                    string path = ResolvePath(scene, operand.Key, operand.Value);
                    RequireNode(scene, path);
                    string member = TarMember(operand.Value);
                    foreach (var entry in scene.Files.Where(pair => pair.Key != archive &&
                        (pair.Key == path || Below(path, pair.Key))).OrderBy(pair => pair.Key, StringComparer.Ordinal))
                    {
                        RequireMode(entry.Value, entry.Key, entry.Value.Dir ? 5 : 4);
                        string suffix = entry.Key == path ? "" : entry.Key.Substring(path == "/" ? 1 : path.Length + 1);
                        string name = member == "" ? suffix : suffix == "" ? member : member + "/" + suffix;
                        if (name == "") continue;
                        members[name] = CloneNode(entry.Value);
                        if (parsed.Has('v')) AddOutput(output, name + (entry.Value.Dir ? "/" : "") + "\n");
                    }
                }
                StoreNode(scene, archive, new Node
                {
                    Members = members,
                    Size = SumSizes(members.Values),
                    Executable = old != null && old.Executable,
                    Mode = old == null ? null : old.Mode
                });
            }
            else
            {
                Node node = RequireAccess(scene, archive, 4);
                if (node.Members == null) throw new ShellError(archive + ": not a simulated archive.");
                Scene pending = null;
                if (parsed.Has('x'))
                {
                    pending = scene.StageFiles();
                    pending.PrepareModificationOrder();
                    node = pending.Files[archive];
                }
                var requested = operands.Select(operand => TarMember(operand.Value)).ToList();
                var selected = node.Members.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                    .Where(pair => requested.Count == 0 || requested.Any(name =>
                        name == "" || name == TarMember(pair.Key) || Below(name, TarMember(pair.Key)))).ToList();
                if (requested.Any(name => !selected.Any(pair => name == "" ||
                    name == TarMember(pair.Key) || Below(name, TarMember(pair.Key)))))
                    throw new ShellError("tar: requested member missing from archive.");
                if (parsed.Has('x'))
                {
                    var directories = new Dictionary<string, Node>(StringComparer.Ordinal);
                    foreach (var entry in selected)
                    {
                        string relative = TarMember(entry.Key);
                        if (relative == "") continue;
                        string path = NormalizePath(baseDir, relative);
                        Node existing;
                        pending.Files.TryGetValue(path, out existing);
                        if (path == archive || (existing != null && existing.Dir != entry.Value.Dir))
                            throw new ShellError(path + ": cannot overwrite destination.");
                        Node restored = CloneNode(entry.Value);
                        if (!parsed.Has('p'))
                        {
                            int bits = restored.EffectiveMode & DefaultCopyBits;
                            if (restored.Dir && existing != null) bits |= existing.EffectiveMode & (SetIdBits | StickyBit);
                            if (bits != restored.EffectiveMode) restored.SetMode(bits);
                        }
                        if (restored.Dir)
                        {
                            MakeDir(pending, path, true);
                            directories[path] = restored;
                        }
                        else
                        {
                            MakeDir(pending, Parent(path), true);
                            RequireDirectoryAccess(pending, Parent(path), 3);
                            StoreNode(pending, path, restored, preserveModification: true);
                        }
                    }
                    foreach (var directory in directories) pending.Files[directory.Key] = directory.Value;
                }
                if (parsed.Has('t') || parsed.Has('v'))
                    foreach (var entry in selected) AddOutput(output, entry.Key.TrimEnd('/') + (entry.Value.Dir ? "/" : "") + "\n");
                if (pending != null) scene.CommitFiles(pending);
            }
            return output.ToString();
        }

        private static string TarMember(string name)
        {
            return NormalizePath("/", name == "" ? "." : name).TrimStart('/');
        }
    }
}
