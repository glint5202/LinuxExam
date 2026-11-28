using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace LinuxExam
{
    public sealed class ShellCompletion
    {
        public string Line { get; private set; }
        public int Caret { get; private set; }
        public string[] Candidates { get; private set; }

        internal ShellCompletion(string line, int caret, string[] candidates)
        {
            Line = line;
            Caret = caret;
            Candidates = candidates;
        }
    }

    public static partial class Shell
    {
        private static readonly string[] NoCompletions = new string[0];

        private static bool CompletionSeparator(char c)
        {
            return Char.IsWhiteSpace(c) || ";|&<>".IndexOf(c) >= 0;
        }

        private static int CompletionWordEnd(string line, int start)
        {
            char quote = '\0';
            for (int i = start; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '\\' && quote != '\'') { i++; continue; }
                if (c == '$' && i + 1 < line.Length)
                {
                    bool substitution = quote != '\'' && line[i + 1] == '(';
                    bool ansiQuote = quote == '\0' && line[i + 1] == '\'';
                    if (substitution || ansiQuote)
                    {
                        try { i = substitution ? SubstitutionEnd(line, i + 2) : AnsiQuoteEnd(line, i + 2); }
                        catch (ShellError) { return line.Length; }
                        catch (LimitError) { return line.Length; }
                        continue;
                    }
                }
                if (quote != '\0')
                {
                    if (quote == c) quote = '\0';
                }
                else if (c == '\'' || c == '"') quote = c;
                else if (CompletionSeparator(c)) return i;
            }
            return line.Length;
        }

        // Decode literal shell syntax without expanding variables, globs or substitutions.
        private static string CompletionLiteral(string raw, bool commandWord, out char quote, out char closingQuote)
        {
            var decoded = new StringBuilder();
            quote = closingQuote = '\0';
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if (c == '\\' && quote != '\'')
                {
                    if (i + 1 == raw.Length) return null;
                    char next = raw[i + 1];
                    if (next == '\n') { i++; continue; }
                    if (quote == '\0' || "\\\"$`".IndexOf(next) >= 0) { decoded.Append(next); i++; continue; }
                }
                if (quote != '\0' && c == quote)
                {
                    if (i + 1 == raw.Length) closingQuote = quote;
                    quote = '\0';
                }
                else if (quote == '\0' && (c == '\'' || c == '"')) quote = c;
                else if (c == '$' && quote != '\'')
                {
                    if (quote != '\0' || i + 1 >= raw.Length || raw[i + 1] != '\'') return null;
                    int end;
                    try { end = AnsiQuoteEnd(raw, i + 2); }
                    catch (ShellError) { return null; }
                    decoded.Append(EscapeText(raw.Substring(i + 2, end - i - 2)));
                    i = end;
                }
                else if (quote == '\0' && "*?[".IndexOf(c) >= 0 && !(commandWord && raw == "[")) return null;
                else decoded.Append(c);
            }
            return decoded.ToString();
        }

        private static string EscapeCompletion(string value, char quote)
        {
            var escaped = new StringBuilder();
            foreach (char c in value)
            {
                if (c == '\n')
                {
                    if (quote != '\0') escaped.Append(quote);
                    escaped.Append("$'\\n'");
                    if (quote != '\0') escaped.Append(quote);
                    continue;
                }
                if (quote == '\'' && c == '\'') escaped.Append("'\\''");
                else
                {
                    if ((quote == '"' && "\\\"$`".IndexOf(c) >= 0) ||
                        (quote == '\0' && (CompletionSeparator(c) || "'\"\\$`*?[]#~".IndexOf(c) >= 0)))
                        escaped.Append('\\');
                    escaped.Append(c);
                }
            }
            return escaped.ToString();
        }

        private static IEnumerable<string> CompletionPaths(Scene scene, string prefix, bool home, bool directories, bool executable)
        {
            int slash = prefix.LastIndexOf('/');
            string typedDirectory = prefix.Substring(0, slash + 1);
            string typedName = prefix.Substring(slash + 1);
            string directory;
            try
            {
                directory = ResolvePath(scene, home ? Home(scene) + (slash < 0 ? "" : typedDirectory.Substring(1))
                    : slash < 0 ? "." : typedDirectory);
            }
            catch (ShellError) { yield break; }
            Node parent;
            if (!TryLookup(scene, directory, out parent) || !parent.Dir || !parent.AllowsOwner(5)) yield break;
            if (home && slash < 0)
            {
                yield return "~/";
                yield break;
            }
            foreach (var entry in scene.Files)
            {
                if (entry.Key == directory || Parent(entry.Key) != directory) continue;
                string name = Base(entry.Key);
                if (name.Length == 0 || name.IndexOf('\0') >= 0 || name.IndexOf('\r') >= 0 ||
                    !name.StartsWith(typedName, StringComparison.Ordinal) ||
                    (name[0] == '.' && !typedName.StartsWith(".", StringComparison.Ordinal))) continue;
                if ((entry.Value.Dir && (!directories || entry.Value.AllowsOwner(1))) ||
                    (!entry.Value.Dir && !directories && (!executable || entry.Value.AllowsOwner(1))))
                    yield return typedDirectory + name + (entry.Value.Dir ? "/" : "");
            }
        }

        public static ShellCompletion Complete(Scene scene, string line, int caret)
        {
            var unchanged = new ShellCompletion(line, caret, NoCompletions);
            if (scene.Mode.Length != 0 || line.Length > MaxText) return unchanged;

            string command = null;
            string redirect = null;
            int start = caret, end = caret;
            for (int i = 0; i <= caret && i < line.Length;)
            {
                char c = line[i];
                if (c == '#')
                {
                    int newline = line.IndexOfAny(new[] { '\r', '\n' }, i);
                    if (newline < 0 || newline >= caret) return unchanged;
                    i = newline;
                    continue;
                }
                if (CompletionSeparator(c) || (c == '2' && i + 1 < line.Length && line[i + 1] == '>'))
                {
                    if (i == caret) break;
                    if (";|&\r\n".IndexOf(c) >= 0) { command = null; redirect = null; }
                    else if (c == '<' || c == '>' || c == '2')
                    {
                        int opStart = i;
                        if (c == '2') i++;
                        if (i + 1 < line.Length && line[i + 1] == line[i]) i++;
                        else if (c == '2' && i + 2 < line.Length && line[i + 1] == '&' && line[i + 2] == '1') i += 2;
                        if (i >= caret) return unchanged;
                        string op = line.Substring(opStart, i - opStart + 1);
                        redirect = op == "2>&1" ? null : op;
                    }
                    i++;
                    continue;
                }

                int wordEnd = CompletionWordEnd(line, i);
                if (wordEnd >= caret)
                {
                    start = i;
                    end = wordEnd;
                    break;
                }
                if (redirect != null) redirect = null;
                else if (command == null)
                {
                    string rawCommand = line.Substring(i, wordEnd - i);
                    int equals = rawCommand.IndexOf('=');
                    if (!(equals > 0 && VariableName(rawCommand.Substring(0, equals))) &&
                        rawCommand != "if" && rawCommand != "then" && rawCommand != "else" && rawCommand != "do")
                    {
                        char ignoredQuote, ignoredClose;
                        command = CompletionLiteral(rawCommand, true, out ignoredQuote, out ignoredClose) ?? rawCommand;
                    }
                }
                i = wordEnd;
            }

            if (redirect == "<<") return unchanged;
            string raw = line.Substring(start, caret - start);
            bool commandWord = command == null && redirect == null;
            char quote, closingQuote;
            string prefix = CompletionLiteral(raw, commandWord, out quote, out closingQuote);
            if (prefix == null) return unchanged;
            bool home = raw.StartsWith("~/", StringComparison.Ordinal) || raw == "~";
            IEnumerable<string> names = commandWord && !home && !prefix.Contains("/")
                ? Programs.CommandNames(scene).Concat(new[] { ":", "[", ".", "for", "if" })
                    .Where(name => name.StartsWith(prefix, StringComparison.Ordinal))
                : CompletionPaths(scene, prefix, home, command == "cd" && redirect == null, commandWord);
            string[] matches = names.Distinct(StringComparer.Ordinal).OrderBy(name => name, StringComparer.Ordinal).ToArray();
            if (matches.Length == 0) return unchanged;

            string first = matches[0];
            string last = matches[matches.Length - 1];
            int common = prefix.Length;
            while (common < first.Length && common < last.Length && first[common] == last[common]) common++;
            if (common > prefix.Length && Char.IsHighSurrogate(first[common - 1])) common--;
            bool unique = matches.Length == 1;
            if (!unique && common == prefix.Length) return new ShellCompletion(line, caret, matches);

            bool keepClosingQuote = closingQuote != '\0';
            if (quote != '\0' && caret < end && line[end - 1] == quote)
            {
                char originalQuote, originalClosingQuote;
                CompletionLiteral(line.Substring(start, end - start), commandWord, out originalQuote, out originalClosingQuote);
                keepClosingQuote = originalClosingQuote == quote;
            }
            if (closingQuote != '\0')
            {
                quote = closingQuote;
                raw = raw.Substring(0, raw.Length - 1);
            }
            bool directory = unique && first.EndsWith("/", StringComparison.Ordinal);
            string completed = line.Substring(0, start) + raw + EscapeCompletion(first.Substring(prefix.Length, common - prefix.Length), quote);
            if (directory && closingQuote == '\0')
            {
                int nextSlash = line.IndexOf('/', caret, end - caret);
                if (nextSlash >= 0 && !line.Substring(caret, nextSlash - caret).Any(c => "'\"\\$".IndexOf(c) >= 0))
                    return new ShellCompletion(completed + line.Substring(nextSlash + 1), completed.Length, NoCompletions);
            }

            int position = completed.Length;
            if (quote != '\0' && (keepClosingQuote || (unique && !directory)))
                completed += quote;
            if (unique && !directory)
            {
                if (end == line.Length || !Char.IsWhiteSpace(line[end])) completed += " ";
                position = completed.Length;
            }
            return new ShellCompletion(completed + line.Substring(end), position, NoCompletions);
        }
    }
}
