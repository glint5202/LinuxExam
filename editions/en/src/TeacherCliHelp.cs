using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace LinuxExam
{
    internal static class TeacherCliHelp
    {
        private static Dictionary<string, Dictionary<string, object>> Catalog()
        {
            using (var resource = typeof(TeacherCliHelp).Assembly.GetManifestResourceStream("LinuxExam.TeacherCommands"))
            using (var reader = new StreamReader(resource))
                return Json.Parse<Dictionary<string, Dictionary<string, object>>>(reader.ReadToEnd());
        }

        internal static object Overview()
        {
            return new
            {
                commands = Catalog().Keys.OrderBy(name => name, StringComparer.Ordinal).ToArray(),
                request = "one UTF-8 JSON object via stdin or --request FILE",
                help = "teacher-cli.exe help <command>",
                manual = "docs/cli.md",
                catalog = "examples/teacher-commands.json",
                schema = "examples/cli-request.schema.json"
            };
        }

        internal static object Describe(string name)
        {
            Dictionary<string, object> description;
            if (!Catalog().TryGetValue(name, out description))
                throw new ArgumentException("Unknown teacher command: " + name);
            description.Add("command", name);
            return description;
        }
    }
}
