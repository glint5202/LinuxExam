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
        private static readonly Regex NumericSortKey = new Regex(@"^\s*([+-]?)([0-9]*)(?:\.([0-9]*))?", RegexOptions.CultureInvariant);

        private static Result Ok(string output = "") { return new Result(0, output); }

        private static Result Builtin(Context ctx, List<string> argv, CommandInput input, bool interactive)
        {
            Scene scene = ctx.Scene;
            string command = argv[0];
            List<string> args = argv.Skip(1).ToList();
            switch (command)
            {
                case ":": case "true": return Ok();
                case "false": return new Result(1, "");
                case "pwd": return Ok(scene.Cwd + "\n");
                case "cd":
                    if (args.Count > 1) throw new ShellError("Usage: cd [directory]");
                    string previous = scene.Cwd;
                    string target = args.Count == 0 ? Home(scene) : args[0] == "-" ? ctx.Variable("OLDPWD") : args[0];
                    string destination = ResolvePath(scene, target);
                    RequireDirectoryAccess(scene, destination, 1);
                    scene.Cwd = destination;
                    ctx.Set("OLDPWD", previous);
                    return Ok(args.Count > 0 && args[0] == "-" ? destination + "\n" : "");
                case "ls": return Ok(ListDirectory(scene, args));
                case "mkdir":
                    var mkdir = ParseOptions(args, "p");
                    RequireArgs(mkdir.Args, 1, "mkdir [-p] directory");
                    foreach (string dir in mkdir.Args) MakeDir(scene, ResolvePath(scene, dir), mkdir.Has('p'));
                    return Ok();
                case "rmdir":
                    var rmdir = ParseOptions(args, "");
                    RequireArgs(rmdir.Args, 1, "rmdir directory");
                    foreach (string dir in rmdir.Args)
                    {
                        string path = ResolvePath(scene, dir);
                        RequireDir(scene, path);
                        RequireDirectoryAccess(scene, Parent(path), 3);
                        if (path == "/" || scene.Files.Keys.Any(other => Below(path, other)))
                            throw new ShellError(path + ": cannot remove the root or a nonempty directory.");
                        RemovePath(scene, path, new[] { path });
                    }
                    return Ok();
                case "touch":
                    var touch = ParseOptions(args, "c");
                    RequireArgs(touch.Args, 1, "touch file");
                    foreach (string file in touch.Args) Touch(scene, ResolvePath(scene, file), touch.Has('c'));
                    return Ok();
                case "chmod":
                    ChangeMode(scene, args);
                    return Ok();
                case "cp": Transfer(ctx, args, false); return Ok();
                case "mv": Transfer(ctx, args, true); return Ok();
                case "rm": Remove(scene, args); return Ok();
                case "du": return Ok(DiskUsage(scene, args));
                case "tar": return Ok(Archive(scene, args));
                case "basename":
                    RequireArgs(args, 1, "basename file [suffix]");
                    if (args.Count > 2) throw new ShellError("Usage: basename file [suffix]");
                    string basename = Base(args[0].TrimEnd('/'));
                    if (basename == "" && args[0].StartsWith("/")) basename = "/";
                    if (args.Count == 2 && basename.Length > args[1].Length && basename.EndsWith(args[1], StringComparison.Ordinal))
                        basename = basename.Substring(0, basename.Length - args[1].Length);
                    return Ok(basename + "\n");
                case "dirname":
                    RequireArgs(args, 1, "dirname file");
                    return Ok(String.Concat(args.Select(file =>
                    {
                        string stripped = file.TrimEnd('/');
                        int slash = stripped.LastIndexOf('/');
                        if (slash < 0) return stripped == "" && file.StartsWith("/") ? "/\n" : ".\n";
                        string prefix = stripped.Substring(0, slash).TrimEnd('/');
                        return (prefix == "" ? "/" : prefix) + "\n";
                    })));
                case "echo":
                    bool newline = true;
                    bool escapes = false;
                    while (args.Count > 0 && (args[0] == "-n" || args[0] == "-e" || args[0] == "-E"))
                    {
                        if (args[0] == "-n") newline = false;
                        else escapes = args[0] == "-e";
                        args.RemoveAt(0);
                    }
                    string value = String.Join(" ", args);
                    return Ok((escapes ? EscapeText(value) : value) + (newline ? "\n" : ""));
                case "printf": return Ok(Printf(args));
                case "cat":
                    var cat = ParseOptions(args, "n");
                    string content = ReadInputs(scene, cat.Args, input);
                    if (!cat.Has('n')) return Ok(content);
                    return Ok(String.Concat(Lines(content).Select((line, i) => (i + 1).ToString(CultureInfo.InvariantCulture).PadLeft(6) + "\t" + line)));
                case "head": case "tail": return Ok(Ends(scene, command, args, input));
                case "wc":
                    var wc = ParseOptions(args, "lwc");
                    bool all = wc.Flags.Count == 0;
                    bool countLines = all || wc.Has('l');
                    bool countWords = all || wc.Has('w');
                    bool countBytes = all || wc.Has('c');
                    var counts = new StringBuilder();
                    foreach (string file in wc.Args.DefaultIfEmpty())
                    {
                        string data = "";
                        long bytes = 0;
                        if (file == null || file == "-")
                        {
                            data = input.ReadToEnd();
                            if (countBytes) bytes = Encoding.UTF8.GetByteCount(data);
                        }
                        else
                        {
                            string absolute = ResolvePath(scene, file);
                            if (!IsVirtualNull(scene, absolute))
                            {
                                Node node = RequireReadableFile(scene, absolute);
                                if (countLines || countWords) data = ReadFileText(node, absolute);
                                if (countBytes) bytes = NodeSize(node);
                            }
                        }
                        var fields = new List<string>();
                        if (countLines) fields.Add(data.Count(c => c == '\n').ToString(CultureInfo.InvariantCulture));
                        if (countWords) fields.Add(Regex.Matches(data, @"\S+").Count.ToString(CultureInfo.InvariantCulture));
                        if (countBytes) fields.Add(bytes.ToString(CultureInfo.InvariantCulture));
                        if (file != null) fields.Add(file);
                        AddOutput(counts, String.Join(" ", fields) + "\n");
                    }
                    return Ok(counts.ToString());
                case "grep": return Search(scene, args, input);
                case "sort":
                    var sort = ParseOptions(args, "urnh");
                    IComparer<string> comparison = StringComparer.Ordinal;
                    if (sort.Has('h')) comparison = Comparer<string>.Create((a, b) => HumanSortNumber(a).CompareTo(HumanSortNumber(b)));
                    else if (sort.Has('n')) comparison = Comparer<string>.Create(CompareSortNumbers);
                    var strings = Lines(ReadInputs(scene, sort.Args, input)).Select(line => line.TrimEnd('\n'));
                    strings = sort.Has('r') ? strings.OrderByDescending(line => line, comparison) : strings.OrderBy(line => line, comparison);
                    var sorted = new StringBuilder();
                    string previousLine = null;
                    foreach (string line in strings)
                    {
                        if (sort.Has('u') && previousLine != null && comparison.Compare(previousLine, line) == 0) continue;
                        sorted.Append(line).Append('\n');
                        previousLine = line;
                    }
                    return Ok(sorted.ToString());
                case "uniq":
                    var uniq = ParseOptions(args, "c");
                    return Ok(Unique(ReadInputs(scene, uniq.Args, input), uniq.Has('c')));
                case "test": case "[":
                    bool bracketed = command == "[";
                    if (bracketed && (args.Count == 0 || args.Last() != "]")) throw new ShellError("[: missing ].");
                    if (bracketed) args.RemoveAt(args.Count - 1);
                    return new Result(Test(scene, args) ? 0 : 1, "");
                case "export":
                    if (args.Count == 0)
                        return Ok(String.Concat(scene.Env.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                            .Select(pair => "export " + pair.Key + "=" + JoinQuoted(new[] { pair.Value }) + "\n")));
                    foreach (string assignment in args)
                    {
                        int equals = assignment.IndexOf('=');
                        string name = equals < 0 ? assignment : assignment.Substring(0, equals);
                        if (!VariableName(name)) throw new ShellError("export: invalid variable name: " + name);
                        ctx.Set(name, equals < 0 ? ctx.Variable(name) : assignment.Substring(equals + 1));
                    }
                    return Ok();
                case "env":
                case "printenv":
                    if (command == "env" && args.Count != 0) throw new ShellError("Use NAME=value command to set a variable for one command.");
                    if (args.Count > 0)
                    {
                        var found = args.Where(scene.Env.ContainsKey).ToList();
                        return new Result(found.Count == args.Count ? 0 : 1,
                            String.Concat(found.Select(name => scene.Env[name] + "\n")));
                    }
                    return Ok(String.Concat(scene.Env.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                        .Select(pair => pair.Key + "=" + pair.Value + "\n")));
                case "unset":
                    foreach (string name in args)
                    {
                        if (!VariableName(name)) throw new ShellError("unset: invalid variable name: " + name);
                        scene.Env.Remove(name);
                    }
                    return Ok();
                case "clear": return Ok();
                case "vim": case "vi":
                    RequireArgs(args, 1, "vim file");
                    if (args.Count > 1) throw new ShellError("vim opens one file at a time.");
                    if (!interactive) throw new ShellError("Run vim on its own in the terminal.");
                    StartVim(scene, ResolvePath(scene, args[0]));
                    return Ok(View(scene));
                case "bash": case "sh":
                    RequireArgs(args, 1, "bash file [arguments]");
                    if (args[0] == "-c")
                    {
                        RequireArgs(args, 2, "bash -c 'command'");
                        return RunScript(ctx, args[1], args.Skip(2).ToList(), false, input);
                    }
                    return RunScript(ctx, ReadFile(scene, ResolvePath(scene, args[0])), args, false, input);
                case "source": case ".":
                    RequireArgs(args, 1, "source file");
                    return RunScript(ctx, ReadFile(scene, ResolvePath(scene, args[0])), args, true, input);
            }
            if (command.Contains("/"))
            {
                string script;
                try
                {
                    string file = ResolvePath(scene, command);
                    if (IsVirtualNull(scene, file)) throw Denied(file);
                    RequireAccess(scene, file, 1);
                    script = ReadFile(scene, file);
                }
                catch (ShellError ex) { return new Result(ex.MissingPath ? 127 : 126, "", ex.Message + "\n"); }
                return RunScript(ctx, script, argv, false, input);
            }
            string output, error;
            int status;
            if (Programs.TryRun(scene, argv, out output, out error, out status))
            {
                if (status == 0 && interactive && Programs.IsLiveCommand(argv))
                    StartLive(scene, argv);
                return new Result(status, output, error);
            }
            return new Result(127, "", command + ": command not found.\n");
        }

        private static string EnsureNewline(string value)
        {
            return String.IsNullOrEmpty(value) || value.EndsWith("\n") ? value ?? "" : value + "\n";
        }

        private static Result RunScript(Context parent, string text, IList<string> args, bool source, CommandInput input = null)
        {
            if (parent.Depth >= MaxDepth) throw new LimitError("Script call depth exceeded.");
            var scene = parent.Scene;
            var previous = new Dictionary<string, string>(scene.Env);
            if (!source || args.Count > 1)
            {
                for (int i = source ? 1 : 0; i <= 9; i++)
                {
                    string name = i.ToString(CultureInfo.InvariantCulture);
                    if (i < args.Count) scene.Env[name] = args[i];
                    else scene.Env.Remove(name);
                }
                scene.Env["#"] = Math.Max(0, args.Count - 1).ToString(CultureInfo.InvariantCulture);
            }
            Context child = new Context(scene, input, parent);
            child.Steps = parent.Steps;
            child.Depth = parent.Depth + 1;
            if (source) child.Status = parent.Status;
            else child.SaveDirectory();
            try
            {
                string script = text.Replace("\r\n", "\n").Replace('\r', '\n');
                return Execute(child, new Parser(script).Parse());
            }
            finally
            {
                parent.Steps = child.Steps;
                if (!source)
                {
                    child.RestoreDirectory();
                    scene.Env.Clear();
                    foreach (var pair in previous) scene.Env.Add(pair.Key, pair.Value);
                }
                else
                {
                    foreach (string name in Enumerable.Range(0, 10).Select(i => i.ToString(CultureInfo.InvariantCulture)).Concat(new [] { "#" }))
                    {
                        string value;
                        if (previous.TryGetValue(name, out value)) scene.Env[name] = value;
                        else scene.Env.Remove(name);
                    }
                }
            }
        }

        private static string ReadInputs(Scene scene, List<string> files, CommandInput input)
        {
            if (files.Count == 0) return input.ReadToEnd();
            var data = new StringBuilder();
            foreach (string file in files)
                AddOutput(data, file == "-" ? input.ReadToEnd() : ReadFile(scene, ResolvePath(scene, file)));
            return data.ToString();
        }

        private static IEnumerable<string> Lines(string content)
        {
            int start = 0;
            for (int i = 0; i < content.Length; i++)
            {
                if (content[i] != '\n') continue;
                yield return content.Substring(start, i + 1 - start);
                start = i + 1;
            }
            if (start < content.Length) yield return content.Substring(start);
        }

        private static string Ends(Scene scene, string command, List<string> args, CommandInput input)
        {
            int count = 10;
            var files = new List<string>();
            bool endOptions = false;
            for (int i = 0; i < args.Count; i++)
            {
                string arg = args[i];
                if (!endOptions && arg == "--") { endOptions = true; continue; }
                if (!endOptions && arg.StartsWith("-") && arg.Length > 1)
                {
                    string number;
                    if (arg == "-n" && i + 1 < args.Count) number = args[++i];
                    else if (arg.StartsWith("-n")) number = arg.Substring(2);
                    else number = arg.Substring(1);
                    if (!Int32.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out count))
                        throw new ShellError(command + ": invalid line count: " + arg);
                }
                else files.Add(arg);
            }
            if (files.Count == 0) files.Add("-");
            var output = new StringBuilder();
            foreach (string file in files)
            {
                if (files.Count > 1) AddOutput(output, (output.Length > 0 ? "\n" : "") + "==> " + file + " <==\n");
                var lines = file == "-" ? input.ReadLines() : Lines(ReadFile(scene, ResolvePath(scene, file)));
                if (command == "head")
                    lines = lines.Take(count);
                else
                {
                    var all = lines.ToList();
                    lines = all.Skip(Math.Max(0, all.Count - count));
                }
                foreach (string line in lines) AddOutput(output, line);
            }
            return output.ToString();
        }

        private static string EscapeText(string text)
        {
            return Regex.Replace(text, @"\\([nrt'""\\])", m =>
            {
                switch (m.Groups[1].Value[0])
                {
                    case 'n': return "\n";
                    case 'r': return "\r";
                    case 't': return "\t";
                    case '\'': return "'";
                    case '"': return "\"";
                    default: return "\\";
                }
            });
        }

        private static string Printf(List<string> args)
        {
            RequireArgs(args, 1, "printf format [value]");
            string format = EscapeText(args[0]);
            var result = new StringBuilder();
            int argument = 1;
            do
            {
                int start = argument;
                AddOutput(result, Regex.Replace(format, "%([%sdb])", match =>
                {
                    string spec = match.Groups[1].Value;
                    if (spec == "%") return "%";
                    string value = argument < args.Count ? args[argument++] : "";
                    if (spec == "b") return EscapeText(value);
                    if (spec == "d")
                    {
                        long number;
                        if (value == "") return "0";
                        if (!Int64.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out number))
                            throw new ShellError("printf: expected an integer: " + value);
                        return number.ToString(CultureInfo.InvariantCulture);
                    }
                    return value;
                }));
                if (argument == start) break;
            } while (argument < args.Count);
            return result.ToString();
        }

        private static Result Search(Scene scene, List<string> args, CommandInput input)
        {
            var parsed = ParseOptions(args, "nFivclqE");
            RequireArgs(parsed.Args, 1, "grep [options] pattern [file]");
            string pattern = parsed.Args[0];
            Regex expression;
            try
            {
                expression = new Regex(parsed.Has('F') ? Regex.Escape(pattern) : PosixClasses(pattern),
                    RegexOptions.CultureInvariant | (parsed.Has('i') ? RegexOptions.IgnoreCase : RegexOptions.None),
                    TimeSpan.FromMilliseconds(100));
            }
            catch (ArgumentException) { throw new ShellError("grep: invalid regular expression."); }
            var files = parsed.Args.Skip(1).ToList();
            if (files.Count == 0) files.Add("-");
            var output = new StringBuilder();
            bool matches = false;
            foreach (string file in files)
            {
                int number = 0;
                int count = 0;
                string prefix = files.Count > 1 ? file + ":" : "";
                var lines = file == "-" ? input.ReadLines() : Lines(ReadFile(scene, ResolvePath(scene, file)));
                foreach (string line in lines)
                {
                    number++;
                    bool match;
                    try { match = expression.IsMatch(line.TrimEnd('\n')); }
                    catch (RegexMatchTimeoutException) { throw new ShellError("grep: regular expression timed out."); }
                    if (match == parsed.Has('v')) continue;
                    count++;
                    matches = true;
                    if (parsed.Has('q')) return Ok();
                    if (parsed.Has('l')) { AddOutput(output, (file == "-" ? "(standard input)" : file) + "\n"); break; }
                    if (!parsed.Has('c')) AddOutput(output, prefix + (parsed.Has('n') ? number + ":" : "") + EnsureNewline(line));
                }
                if (parsed.Has('c')) AddOutput(output, prefix + count + "\n");
            }
            return new Result(matches ? 0 : 1, output.ToString());
        }

        private static string PosixClasses(string pattern)
        {
            return Regex.Replace(pattern, @"\[:([a-z]+):\]", match =>
            {
                switch (match.Groups[1].Value)
                {
                    case "alnum": return "A-Za-z0-9";
                    case "alpha": return "A-Za-z";
                    case "blank": return @" \t";
                    case "cntrl": return @"\x00-\x1F\x7F";
                    case "digit": return "0-9";
                    case "graph": return @"\x21-\x7E";
                    case "lower": return "a-z";
                    case "print": return @"\x20-\x7E";
                    case "punct": return @"\x21-\x2F\x3A-\x40\x5B-\x60\x7B-\x7E";
                    case "space": return @"\s";
                    case "upper": return "A-Z";
                    case "xdigit": return "A-Fa-f0-9";
                    default: throw new ShellError("grep: unknown character class: " + match.Value);
                }
            });
        }

        private static int CompareSortNumbers(string left, string right)
        {
            Match a = NumericSortKey.Match(left);
            Match b = NumericSortKey.Match(right);
            string aInteger = a.Groups[2].Value.TrimStart('0');
            string bInteger = b.Groups[2].Value.TrimStart('0');
            string aFraction = a.Groups[3].Value.TrimEnd('0');
            string bFraction = b.Groups[3].Value.TrimEnd('0');
            bool aNegative = a.Groups[1].Value == "-" && (aInteger.Length != 0 || aFraction.Length != 0);
            bool bNegative = b.Groups[1].Value == "-" && (bInteger.Length != 0 || bFraction.Length != 0);
            if (aNegative != bNegative) return aNegative ? -1 : 1;

            int order = aInteger.Length.CompareTo(bInteger.Length);
            if (order == 0) order = StringComparer.Ordinal.Compare(aInteger, bInteger);
            if (order == 0) order = StringComparer.Ordinal.Compare(aFraction, bFraction);
            return aNegative ? -order : order;
        }

        private static double HumanSortNumber(string line)
        {
            var match = Regex.Match(line, @"^\s*([+-]?(?:\d+(?:\.\d*)?|\.\d+))([KMGTPE]?)");
            double value;
            if (!Double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return 0;
            string unit = match.Groups[2].Value;
            return unit.Length > 0 ? value * Math.Pow(1024, "KMGTPE".IndexOf(unit) + 1) : value;
        }

        private static string Unique(string input, bool counted)
        {
            var output = new StringBuilder();
            string last = null;
            int count = 0;
            foreach (string line in Lines(input).Select(x => x.TrimEnd('\n')))
            {
                if (last != null && line != last)
                {
                    AddOutput(output, (counted ? count.ToString(CultureInfo.InvariantCulture).PadLeft(7) + " " : "") + last + "\n");
                    count = 0;
                }
                last = line;
                count++;
            }
            if (last != null) AddOutput(output, (counted ? count.ToString(CultureInfo.InvariantCulture).PadLeft(7) + " " : "") + last + "\n");
            return output.ToString();
        }

        private static bool Test(Scene scene, List<string> args)
        {
            bool negate = args.Count > 0 && args[0] == "!";
            if (negate) args.RemoveAt(0);
            bool result;
            if (args.Count < 2) result = args.Count == 1 && args[0].Length != 0;
            else if (args.Count == 2)
            {
                string op = args[0];
                string value = args[1];
                if (op == "-n" || op == "-z") result = (value.Length > 0) == (op == "-n");
                else
                {
                    Node node = null;
                    bool nullDevice = false;
                    try
                    {
                        if (value.Length != 0)
                        {
                            string path = ResolvePath(scene, value);
                            TryLookup(scene, path, out node);
                            nullDevice = IsVirtualNull(scene, path);
                        }
                    }
                    catch (ShellError) { }
                    bool exists = node != null;
                    switch (op)
                    {
                        case "-e": result = exists || nullDevice; break;
                        case "-r": result = (exists && node.AllowsOwner(4)) || nullDevice; break;
                        case "-w": result = (exists && node.AllowsOwner(2)) || nullDevice; break;
                        case "-f": result = exists && !node.Dir; break;
                        case "-d": result = exists && node.Dir; break;
                        case "-s": result = exists && !node.Dir && (node.Size != 0 || !String.IsNullOrEmpty(node.Text)); break;
                        case "-x": result = exists && node.AllowsOwner(1); break;
                        default: throw new ShellError("test: unsupported condition: " + op);
                    }
                }
            }
            else if (args.Count == 3)
            {
                switch (args[1])
                {
                    case "=": case "==": result = args[0] == args[2]; break;
                    case "!=": result = args[0] != args[2]; break;
                    default:
                        long left, right;
                        if (!Int64.TryParse(args[0], out left) || !Int64.TryParse(args[2], out right))
                            throw new ShellError("test: integer comparison requires integers.");
                        switch (args[1])
                        {
                            case "-eq": result = left == right; break;
                            case "-ne": result = left != right; break;
                            case "-lt": result = left < right; break;
                            case "-le": result = left <= right; break;
                            case "-gt": result = left > right; break;
                            case "-ge": result = left >= right; break;
                            default: throw new ShellError("test: unsupported comparison: " + args[1]);
                        }
                        break;
                }
            }
            else throw new ShellError("test: too many arguments.");
            return negate ? !result : result;
        }
    }
}
