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
        private const int MaxSteps = 500;
        private const int MaxText = 160000;
        private const int MaxDepth = 16;

        private sealed class ShellError : Exception
        {
            public bool MissingPath { get; private set; }

            public ShellError(string message, bool missingPath = false) : base(message)
            {
                MissingPath = missingPath;
            }
        }

        private sealed class LimitError : Exception
        {
            public LimitError(string message) : base(message) { }
        }

        private sealed class Token
        {
            public string Text;
            public bool Operator;
            public string Here;
            public bool LiteralHere;
            public Token(string text, bool op) { Text = text; Operator = op; }
        }

        private sealed class Command
        {
            public readonly List<Token> Words = new List<Token>();
            public readonly List<Redirection> Redirections = new List<Redirection>();
        }

        private sealed class Redirection
        {
            public readonly string Operator;
            public readonly Token Operand;

            public Redirection(string op, Token operand)
            {
                Operator = op;
                Operand = operand;
            }
        }

        private sealed class Statement
        {
            public string Join;
            public readonly List<Command> Pipeline = new List<Command>();
            public string LoopVariable;
            public List<Token> LoopValues;
            public List<Statement> Body;
            public List<Statement> Condition;
            public List<Statement> Otherwise;
        }

        private sealed class Result
        {
            public int Status;
            public string Output;
            public string Error;
            public Result(int status, string output, string error = "")
            {
                Status = status;
                Output = output;
                Error = error;
            }
        }

        private sealed class Context
        {
            public readonly Scene Scene;
            public readonly CommandInput Input;
            private readonly List<string> savedDirectories;
            public int Steps;
            public int Depth;
            public int Status;

            public Context(Scene scene, CommandInput input = null, Context parent = null)
            {
                Scene = scene;
                Input = input ?? new CommandInput("");
                savedDirectories = parent == null ? new List<string>() : parent.savedDirectories;
            }

            public void SaveDirectory()
            {
                savedDirectories.Add(Scene.Cwd);
            }

            public void RestoreDirectory()
            {
                int last = savedDirectories.Count - 1;
                Scene.Cwd = savedDirectories[last];
                savedDirectories.RemoveAt(last);
            }

            public void DirectoryMoved(string source, string target)
            {
                Scene.Cwd = MovedDirectory(Scene.Cwd, source, target);
                for (int i = 0; i < savedDirectories.Count; i++)
                    savedDirectories[i] = MovedDirectory(savedDirectories[i], source, target);
            }

            private static string MovedDirectory(string path, string source, string target)
            {
                return path == source || Below(source, path) ? target + path.Substring(source.Length) : path;
            }

            public string Variable(string name)
            {
                if (name == "?") return Status.ToString(CultureInfo.InvariantCulture);
                if (name == "PWD") return Scene.Cwd;
                string value;
                if (Scene.Env.TryGetValue(name, out value)) return value;
                if (name == "#") return "0";
                return name == "HOME" ? Home(Scene) : "";
            }

            public void Set(string name, string value)
            {
                Scene.Env[name] = value;
            }

            public void Step()
            {
                if (++Steps > MaxSteps) throw new LimitError("Command execution step limit reached.");
            }
        }

        private sealed class CommandInput
        {
            private readonly string text;
            private int position;

            public CommandInput(string text) { this.text = text; }

            public string ReadToEnd()
            {
                string remaining = text.Substring(position);
                position = text.Length;
                return remaining;
            }

            public IEnumerable<string> ReadLines()
            {
                while (position < text.Length)
                {
                    int start = position;
                    int newline = text.IndexOf('\n', start);
                    position = newline < 0 ? text.Length : newline + 1;
                    yield return text.Substring(start, position - start);
                }
            }
        }

        private static bool VariableName(string value)
        {
            if (value.Length == 0 || !VariableStart(value[0])) return false;
            for (int i = 1; i < value.Length; i++)
                if (!VariableCharacter(value[i])) return false;
            return true;
        }

        private static bool VariableStart(char c) { return c == '_' || c >= 'A' && c <= 'Z' || c >= 'a' && c <= 'z'; }
        private static bool AsciiDigit(char c) { return c >= '0' && c <= '9'; }
        private static bool VariableCharacter(char c) { return VariableStart(c) || AsciiDigit(c); }

        private static void AddOutput(StringBuilder target, string part)
        {
            if (part.Length > MaxText - target.Length) throw new LimitError("Command output limit reached.");
            target.Append(part);
        }

        private static string JoinQuoted(IEnumerable<string> words)
        {
            return String.Join(" ", words.Select(word =>
                word.Length > 0 && Regex.IsMatch(word, @"^[^\s'""\\|;&<>]+$")
                    ? word
                    : "'" + word.Replace("'", "'\\''") + "'"));
        }

        private static List<Token> Lex(string code)
        {
            if (code.Length > MaxText) throw new LimitError("Command text is too long.");
            var result = new List<Token>();
            var word = new StringBuilder();
            var heredocs = new List<int>();
            char quote = '\0';
            for (int i = 0; i < code.Length; i++)
            {
                char c = code[i];
                if (c == '\\' && quote != '\'')
                {
                    if (i + 1 == code.Length) throw new ShellError("Missing character after trailing backslash.");
                    char next = code[i + 1];
                    if (next != '\n') word.Append(c).Append(next);
                    i++;
                }
                else if (c == '$' && quote != '\'' && i + 1 < code.Length && code[i + 1] == '(')
                {
                    int end = SubstitutionEnd(code, i + 2);
                    word.Append(code, i, end - i + 1);
                    i = end;
                }
                else if (c == '$' && quote == '\0' && i + 1 < code.Length && code[i + 1] == '\'')
                {
                    int end = AnsiQuoteEnd(code, i + 2);
                    word.Append(code, i, end - i + 1);
                    i = end;
                }
                else if (quote != '\0')
                {
                    word.Append(c);
                    if (c == quote) quote = '\0';
                }
                else if (c == '\'' || c == '"')
                {
                    quote = c;
                    word.Append(c);
                }
                else if (c == '>' && word.Length == 1 && word[0] == '2')
                {
                    word.Length = 0;
                    string op = "2>";
                    if (i + 1 < code.Length && code[i + 1] == '>') { op = "2>>"; i++; }
                    else if (i + 2 < code.Length && code[i + 1] == '&' && code[i + 2] == '1')
                    {
                        op = "2>&1";
                        i += 2;
                    }
                    result.Add(new Token(op, true));
                }
                else if (c == '#' && word.Length == 0)
                {
                    while (i + 1 < code.Length && code[i + 1] != '\n') i++;
                }
                else if (Char.IsWhiteSpace(c) || ";|&<>".IndexOf(c) >= 0)
                {
                    if (word.Length > 0)
                    {
                        result.Add(new Token(word.ToString(), false));
                        word.Length = 0;
                    }
                    if (c == '\n')
                    {
                        result.Add(new Token("\n", true));
                        foreach (int heredoc in heredocs)
                        {
                            if (result[heredoc + 1].Operator) throw new ShellError("Expected a delimiter after <<.");
                            Token marker = result[heredoc + 1];
                            string delimiter = marker.Text.Replace("'", "").Replace("\"", "").Replace("\\", "");
                            marker.LiteralHere = marker.Text != delimiter;
                            var body = new StringBuilder();
                            bool closed = false;
                            while (i < code.Length)
                            {
                                int end = code.IndexOf('\n', i + 1);
                                if (end < 0) end = code.Length;
                                string line = code.Substring(i + 1, end - i - 1);
                                i = end;
                                if (line == delimiter) { closed = true; break; }
                                body.Append(line).Append('\n');
                            }
                            if (!closed) throw new ShellError("Missing here-document delimiter: " + delimiter);
                            marker.Here = body.ToString();
                        }
                        heredocs.Clear();
                    }
                    else if (!Char.IsWhiteSpace(c))
                    {
                        string op = c.ToString();
                        if (i + 1 < code.Length && code[i + 1] == c && "|&><".IndexOf(c) >= 0)
                        {
                            op += c;
                            i++;
                        }
                        if (op == "<<") heredocs.Add(result.Count);
                        result.Add(new Token(op, true));
                    }
                }
                else word.Append(c);
            }
            if (quote != '\0') throw new ShellError("Unclosed quote.");
            if (heredocs.Count != 0) throw new ShellError("Missing here-document body and delimiter.");
            if (word.Length > 0) result.Add(new Token(word.ToString(), false));
            return result;
        }

        private static int SubstitutionEnd(string text, int start, int depth = 0)
        {
            if (depth > MaxDepth) throw new LimitError("Command substitutions nested too deeply.");
            char quote = '\0';
            for (int i = start; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '\\' && quote != '\'') { i++; continue; }
                if (c == '$' && quote != '\'' && i + 1 < text.Length && text[i + 1] == '(')
                {
                    i = SubstitutionEnd(text, i + 2, depth + 1);
                    continue;
                }
                if (c == '$' && quote == '\0' && i + 1 < text.Length && text[i + 1] == '\'')
                {
                    i = AnsiQuoteEnd(text, i + 2);
                    continue;
                }
                if (quote != '\0')
                {
                    if (c == quote) quote = '\0';
                    continue;
                }
                if (c == '\'' || c == '"') quote = c;
                else if (c == ')') return i;
            }
            throw new ShellError("Missing ) in command substitution.");
        }

        private static int AnsiQuoteEnd(string text, int start)
        {
            for (int i = start; i < text.Length; i++)
            {
                if (text[i] == '\\') i++;
                else if (text[i] == '\'') return i;
            }
            throw new ShellError("Unclosed ANSI-C quote.");
        }

        private sealed class Parser
        {
            private readonly List<Token> tokens;
            private int index;

            public Parser(string code) { tokens = Lex(code); }
            private bool End { get { return index == tokens.Count; } }
            private Token Current { get { return tokens[index]; } }
            private bool At(string text, bool op)
            {
                return !End && Current.Operator == op && Current.Text == text;
            }

            private void Require(string text)
            {
                if (!At(text, false)) throw new ShellError("Missing " + text + ".");
                index++;
            }

            public List<Statement> Parse(int depth = 0, params string[] stops)
            {
                if (depth > MaxDepth) throw new LimitError("Script statements nested too deeply.");
                var statements = new List<Statement>();
                string join = ";";
                while (!End)
                {
                    while (At(";", true) || At("\n", true)) index++;
                    if (End || (!Current.Operator && stops.Contains(Current.Text))) break;
                    var statement = new Statement { Join = join };
                    if (At("for", false))
                    {
                        index++;
                        if (End || Current.Operator || !VariableName(Current.Text))
                            throw new ShellError("Expected a variable name after for.");
                        statement.LoopVariable = tokens[index++].Text;
                        if (At("in", false))
                        {
                            index++;
                            statement.LoopValues = new List<Token>();
                            while (!End && !Current.Operator) statement.LoopValues.Add(tokens[index++]);
                        }
                        if (!At(";", true) && !At("\n", true)) throw new ShellError("Missing separator after for list.");
                        while (At(";", true) || At("\n", true)) index++;
                        Require("do");
                        statement.Body = Parse(depth + 1, "done");
                        Require("done");
                    }
                    else if (At("if", false))
                    {
                        index++;
                        statement.Condition = Parse(depth + 1, "then");
                        Require("then");
                        statement.Body = Parse(depth + 1, "else", "fi");
                        if (At("else", false))
                        {
                            index++;
                            statement.Otherwise = Parse(depth + 1, "fi");
                        }
                        Require("fi");
                    }
                    else
                    {
                        statement.Pipeline.Add(ParseCommand());
                        while (At("|", true))
                        {
                            index++;
                            while (At("\n", true)) index++;
                            statement.Pipeline.Add(ParseCommand());
                        }
                    }
                    statements.Add(statement);
                    if (End) break;
                    if (At("&&", true) || At("||", true))
                    {
                        join = tokens[index++].Text;
                        while (At("\n", true)) index++;
                        if (End || Current.Operator || stops.Contains(Current.Text))
                            throw new ShellError(join + " requires a following command.");
                    }
                    else if (At(";", true) || At("\n", true)) join = ";";
                    else throw new ShellError("Unexpected syntax: " + Current.Text);
                }
                return statements;
            }

            private Command ParseCommand()
            {
                var command = new Command();
                while (!End)
                {
                    if (!Current.Operator)
                    {
                        command.Words.Add(tokens[index++]);
                        continue;
                    }
                    if (At("2>&1", true))
                    {
                        command.Redirections.Add(new Redirection(tokens[index++].Text, null));
                        continue;
                    }
                    if (!At("<", true) && !At(">", true) && !At(">>", true) && !At("<<", true)
                        && !At("2>", true) && !At("2>>", true)) break;
                    string op = tokens[index++].Text;
                    if (End || Current.Operator) throw new ShellError(op + " requires a filename.");
                    command.Redirections.Add(new Redirection(op, tokens[index++]));
                }
                if (command.Words.Count == 0) throw new ShellError("Missing command.");
                return command;
            }
        }

        private sealed class ExpandedWord
        {
            public readonly StringBuilder Text = new StringBuilder();
            public readonly StringBuilder Pattern = new StringBuilder();
            public bool HasGlob;
            public bool HasValue;

            public void Append(char c, bool literal)
            {
                Text.Append(c);
                Pattern.Append(literal && "*?[]\\".IndexOf(c) >= 0 ? "\\" + c : c.ToString());
                HasGlob |= !literal && "*?[".IndexOf(c) >= 0;
                HasValue = true;
            }
        }

        private static IEnumerable<string> Expand(Context ctx, string raw, bool allowFields = true, bool allowGlob = true,
            bool hereDocument = false)
        {
            var fields = new List<ExpandedWord> { new ExpandedWord() };
            ExpandedWord field = fields[0];
            char quote = hereDocument ? '"' : '\0';
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if (hereDocument && c == '\\' && i + 1 < raw.Length && raw[i + 1] == '\n')
                {
                    i++;
                    continue;
                }
                if (c == '\\' && quote != '\'' && i + 1 < raw.Length
                    && (quote == '\0' || (hereDocument ? "\\$`" : "\\\"$`").IndexOf(raw[i + 1]) >= 0))
                {
                    field.Append(raw[++i], true);
                }
                else if (quote == '\0' && c == '$' && i + 1 < raw.Length && raw[i + 1] == '\'')
                {
                    int end = AnsiQuoteEnd(raw, i + 2);
                    field.HasValue = true;
                    foreach (char letter in EscapeText(raw.Substring(i + 2, end - i - 2))) field.Append(letter, true);
                    i = end;
                }
                else if (!hereDocument && quote != '\0' && c == quote)
                {
                    quote = '\0';
                }
                else if (quote == '\0' && (c == '\'' || c == '"'))
                {
                    quote = c;
                    field.HasValue = true;
                }
                else if (c == '$' && quote != '\'' && i + 1 < raw.Length)
                {
                    int end = i + 1;
                    string value = "";
                    string name = null;
                    if (raw[end] == '(')
                    {
                        end = SubstitutionEnd(raw, end + 1);
                        Result result = RunScript(ctx, raw.Substring(i + 2, end - i - 2), new string[0], false);
                        value = result.Output.TrimEnd('\n');
                    }
                    else if (raw[end] == '{')
                    {
                        end = raw.IndexOf('}', i + 2);
                        if (end < 0) throw new ShellError("Missing } in variable name.");
                        value = ExpandParameter(ctx, raw.Substring(i + 2, end - i - 2));
                    }
                    else if (VariableStart(raw[end]))
                    {
                        while (end + 1 < raw.Length && VariableCharacter(raw[end + 1])) end++;
                        name = raw.Substring(i + 1, end - i);
                    }
                    else if (AsciiDigit(raw[end]) || raw[end] == '?' || raw[end] == '#')
                    {
                        name = raw[end].ToString();
                    }
                    else
                    {
                        field.Append(c, quote != '\0');
                        continue;
                    }
                    i = end;
                    if (name != null) value = ctx.Variable(name);
                    if (quote != '\0' || !allowFields)
                    {
                        foreach (char letter in value) field.Append(letter, true);
                    }
                    else
                    {
                        foreach (char letter in value)
                        {
                            if (letter == ' ' || letter == '\t' || letter == '\n')
                            {
                                if (field.HasValue)
                                {
                                    field = new ExpandedWord();
                                    fields.Add(field);
                                }
                            }
                            else field.Append(letter, false);
                        }
                    }
                }
                else if (quote == '\0' && i == 0 && c == '~' && (raw.Length == 1 || raw[1] == '/'))
                {
                    foreach (char letter in Home(ctx.Scene)) field.Append(letter, true);
                }
                else field.Append(c, quote != '\0');
            }
            foreach (var entry in fields)
            {
                if (!entry.HasValue && allowFields) continue;
                string value = entry.Text.ToString();
                if (entry.HasGlob && allowGlob)
                {
                    List<string> matches = ExpandGlob(ctx.Scene, value, entry.Pattern.ToString());
                    if (matches.Count > 0)
                    {
                        foreach (string match in matches) yield return match;
                        continue;
                    }
                }
                yield return value;
            }
        }

        private static string ExpandParameter(Context ctx, string expression)
        {
            if (VariableName(expression) || Regex.IsMatch(expression, @"^[0-9?#]$")) return ctx.Variable(expression);
            if (expression.StartsWith("#") && VariableName(expression.Substring(1)))
                return ctx.Variable(expression.Substring(1)).Length.ToString(CultureInfo.InvariantCulture);
            Match syntax = Regex.Match(expression, @"^([A-Za-z_][A-Za-z0-9_]*|[0-9])(%%?|##?)(.*)$");
            if (!syntax.Success) throw new ShellError("Unsupported variable expansion: " + expression);
            string value = ctx.Variable(syntax.Groups[1].Value);
            string operation = syntax.Groups[2].Value;
            string wildcard = syntax.Groups[3].Value;
            string pattern = String.Concat(wildcard.Select(c => c == '*'
                ? operation.Length == 2 ? ".*" : ".*?"
                : c == '?' ? "." : Regex.Escape(c.ToString())));
            bool prefix = operation[0] == '#';
            RegexOptions options = RegexOptions.CultureInvariant | RegexOptions.Singleline;
            if (!prefix) options |= RegexOptions.RightToLeft;
            try
            {
                Match match = Regex.Match(value, prefix ? @"\A" + pattern : pattern + @"\z", options, TimeSpan.FromMilliseconds(100));
                return match.Success ? value.Remove(match.Index, match.Length) : value;
            }
            catch (RegexMatchTimeoutException) { throw new ShellError("Variable pattern match timed out."); }
        }

        private static string RedirectPath(Context ctx, string raw)
        {
            var targets = Expand(ctx, raw).ToList();
            if (targets.Count != 1) throw new ShellError(raw + ": redirection requires a single file.");
            return ResolvePath(ctx.Scene, targets[0]);
        }

        private static Result Execute(Context ctx, List<Statement> code)
        {
            var output = new StringBuilder();
            int status = ctx.Status;
            foreach (var statement in code)
            {
                if ((statement.Join == "&&" && status != 0) || (statement.Join == "||" && status == 0))
                    continue;
                ctx.Step();
                if (statement.LoopVariable != null)
                {
                    status = 0;
                    int count;
                    Int32.TryParse(ctx.Variable("#"), NumberStyles.None, CultureInfo.InvariantCulture, out count);
                    var values = statement.LoopValues == null
                        ? Enumerable.Range(1, Math.Min(9, count)).Select(x => ctx.Variable(x.ToString(CultureInfo.InvariantCulture))).ToList()
                        : statement.LoopValues.SelectMany(token => Expand(ctx, token.Text)).ToList();
                    foreach (string value in values)
                    {
                        ctx.Step();
                        ctx.Set(statement.LoopVariable, value);
                        Result loop = Execute(ctx, statement.Body);
                        status = loop.Status;
                        AddOutput(output, loop.Output);
                    }
                }
                else if (statement.Condition != null)
                {
                    Result condition = Execute(ctx, statement.Condition);
                    AddOutput(output, condition.Output);
                    var branch = condition.Status == 0 ? statement.Body : statement.Otherwise;
                    Result result = branch == null ? new Result(0, "") : Execute(ctx, branch);
                    status = result.Status;
                    AddOutput(output, result.Output);
                }
                else
                {
                    CommandInput input = ctx.Input;
                    string stageOutput = "";
                    bool singleCommand = statement.Pipeline.Count == 1;
                    var parentEnvironment = ctx.Scene.Env;
                    int beforePipeline = status;
                    foreach (Command command in statement.Pipeline)
                    {
                        Result result;
                        if (!singleCommand) ctx.SaveDirectory();
                        try
                        {
                            // Pipeline stages share file and machine effects, but have separate shell environments.
                            if (!singleCommand)
                                ctx.Scene.Env = new Dictionary<string, string>(parentEnvironment, parentEnvironment.Comparer);
                            ctx.Status = beforePipeline;
                            bool interactive = singleCommand && command.Redirections.Count == 0 && ctx.Depth == 0;
                            result = ExecuteRedirected(ctx, command, input, interactive);
                        }
                        finally
                        {
                            if (!singleCommand)
                            {
                                ctx.Scene.Env = parentEnvironment;
                                ctx.RestoreDirectory();
                            }
                        }
                        AddOutput(output, result.Error);
                        status = result.Status;
                        stageOutput = result.Output;
                        input = new CommandInput(stageOutput);
                    }
                    AddOutput(output, stageOutput);
                }
                ctx.Status = status;
            }
            return new Result(status, output.ToString());
        }

        private static Result ExecuteRedirected(Context ctx, Command command, CommandInput input, bool interactive)
        {
            var scene = ctx.Scene;
            string inputPath = null, outputPath = null, errorPath = null;
            bool errorToOutput = false;
            Result result;
            try
            {
                foreach (Redirection redirect in command.Redirections)
                {
                    switch (redirect.Operator)
                    {
                        case "<":
                            inputPath = RedirectPath(ctx, redirect.Operand.Text);
                            input = new CommandInput(ReadFile(scene, inputPath));
                            break;
                        case "<<":
                            inputPath = null;
                            Token here = redirect.Operand;
                            input = new CommandInput(here.LiteralHere ? here.Here :
                                Expand(ctx, here.Here, false, false, hereDocument: true).Single());
                            break;
                        case "2>&1":
                            errorPath = outputPath;
                            errorToOutput = outputPath == null;
                            break;
                        default:
                            string destination = RedirectPath(ctx, redirect.Operand.Text);
                            bool append = redirect.Operator.EndsWith(">>", StringComparison.Ordinal);
                            WriteFile(scene, destination, "", append);
                            // A later overwrite truncates the same file already opened for input.
                            if (!append && destination == inputPath) input = new CommandInput("");
                            if (redirect.Operator[0] == '2')
                            {
                                errorPath = destination;
                                errorToOutput = false;
                            }
                            else outputPath = destination;
                            break;
                    }
                }
                result = ExecuteCommand(ctx, command.Words, input, interactive);
            }
            catch (ShellError ex)
            {
                result = new Result(1, "", ex.Message + "\n");
            }
            try
            {
                if (outputPath != null && result.Output.Length != 0) WriteFile(scene, outputPath, result.Output, true);
                if (errorPath != null && result.Error.Length != 0) WriteFile(scene, errorPath, result.Error, true);
            }
            catch (ShellError ex)
            {
                return new Result(1, "", ex.Message + "\n");
            }
            string output = (outputPath == null ? result.Output : "") + (errorToOutput ? result.Error : "");
            return new Result(result.Status, output, errorPath == null && !errorToOutput ? result.Error : "");
        }

        private static Result ExecuteCommand(Context ctx, List<Token> words, CommandInput input, bool interactive)
        {
            ctx.Step();
            var assignments = new Dictionary<string, string>();
            int first = 0;
            for (; first < words.Count; first++)
            {
                string raw = words[first].Text;
                int equals = raw.IndexOf('=');
                if (equals < 1 || !VariableName(raw.Substring(0, equals))) break;
                assignments[raw.Substring(0, equals)] = Expand(ctx, raw.Substring(equals + 1), false, false).Single();
            }
            List<string> argv = words.Skip(first).SelectMany(token => Expand(ctx, token.Text)).ToList();
            if (argv.Count > 1024) throw new LimitError("Too many arguments after expansion.");
            if (argv.Count == 0)
            {
                foreach (var assignment in assignments) ctx.Set(assignment.Key, assignment.Value);
                return new Result(0, "");
            }
            var temporary = new Dictionary<string, string>();
            try
            {
                foreach (var assignment in assignments)
                {
                    string previous;
                    ctx.Scene.Env.TryGetValue(assignment.Key, out previous);
                    temporary.Add(assignment.Key, previous);
                    ctx.Scene.Env[assignment.Key] = assignment.Value;
                }
                if (ctx.Scene.Trace.Count >= 15000) throw new LimitError("Command history limit reached for this environment.");
                var trace = assignments.Select(pair => pair.Key + "=" + pair.Value).Concat(argv);
                ctx.Scene.Trace.Add(JoinQuoted(trace));
                return Builtin(ctx, argv, input, interactive);
            }
            finally
            {
                foreach (var entry in temporary)
                {
                    if (entry.Value == null) ctx.Scene.Env.Remove(entry.Key);
                    else ctx.Scene.Env[entry.Key] = entry.Value;
                }
            }
        }

        public static string Run(Scene scene, string command)
        {
            if (scene.Mode.Length != 0) return Keys(scene, command);
            try
            {
                string code = command.Replace("\r\n", "\n").Replace('\r', '\n');
                Result result = Execute(new Context(scene) { Status = scene.ExitCode }, new Parser(code).Parse());
                scene.ExitCode = result.Status;
                return result.Output.TrimEnd('\n');
            }
            catch (ShellError ex) { scene.ExitCode = 2; return ex.Message; }
            catch (LimitError ex) { scene.ExitCode = 1; return ex.Message; }
        }
    }
}
