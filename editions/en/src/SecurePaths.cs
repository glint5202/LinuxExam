using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace LinuxExam
{
    internal static class SecurePaths
    {
        private const int MaxPrefix = 70;
        internal const string PendingAnswer = ".pending-answer";
        internal const string SealedAnswer = ".sealed-answer";

        internal static string StateName(string packageId) { return "attempt-" + packageId + ".state"; }

        internal static string AtomicName() { return ".linuxexam-" + Guid.NewGuid().ToString("N") + ".tmp"; }

        internal static string AnswerName(IEnumerable<Field> fields, Dictionary<string, string> identity, string attempt,
                                          bool legacyCodeUnits = false)
        {
            var selected = fields.Where(field => field.Filename).ToList();
            // During self-check no identity has been entered. Use the longest possible prefix.
            if (identity == null && selected.Count > 0) return WithAttempt(new string('x', MaxPrefix), attempt);
            var prefix = new StringBuilder();
            string value = String.Join("_", selected.Select(field => identity[field.Id]));
            for (int i = 0; i < value.Length && prefix.Length < MaxPrefix; i++)
            {
                int width = !legacyCodeUnits && Char.IsSurrogatePair(value, i) ? 2 : 1;
                if ((width == 2 ? Char.IsLetterOrDigit(value, i) : Char.IsLetterOrDigit(value[i])) || value[i] == '-')
                {
                    if (prefix.Length + width > MaxPrefix) break;
                    prefix.Append(value, i, width);
                }
                else if (prefix.Length > 0 && prefix[prefix.Length - 1] != '_') prefix.Append('_');
                i += width - 1;
            }
            return WithAttempt(prefix.ToString().Trim('_'), attempt);
        }

        private static string WithAttempt(string prefix, string attempt)
        {
            return (prefix.Length > 0 ? prefix : "answer") + "_" + attempt + ".examanswer";
        }
    }
}
