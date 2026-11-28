#if !CONSOLE
using System.Drawing;
using System.IO;
using System.Linq;

namespace LinuxExam
{
    internal sealed partial class TeacherWindow
    {
        private void QuickAddTemplate()
        {
            var panel = Stack();
            var fields = Fields();
            var name = ValueBox("");
            var output = ValueBox("", true);
            var filePath = ValueBox("");
            var fileContent = ValueBox("", true);
            name.AccessibleName = "Command name";
            output.AccessibleName = "Terminal output";
            filePath.AccessibleName = "Virtual output file";
            fileContent.AccessibleName = "File content";
            AddField(fields, name.AccessibleName, name);
            AddField(fields, output.AccessibleName, output, 103);
            AddField(fields, filePath.AccessibleName, filePath);
            AddField(fields, fileContent.AccessibleName, fileContent, 103);
            AddRow(panel, Caption("Optional output file. Use -o or --output to change the virtual destination."), 36);
            AddRow(panel, fields, 100, true);

            ProgramTemplate accepted = null;
            if (!EditDialog("Quick command", panel, delegate
            {
                var template = Teacher.QuickTemplate(name.Text, output.Text, filePath.Text, fileContent.Text);
                Teacher.PrepareTemplateTrial(template, new Scene());
                var existing = draft.Templates.Concat(draft.Questions.SelectMany(question =>
                    question.Initial.Templates ?? Enumerable.Empty<ProgramTemplate>()));
                if (existing.Any(other => other != null && (other.Name == template.Name ||
                    (other.Aliases != null && other.Aliases.Contains(template.Name)))))
                    throw new InvalidDataException("Command name already used by an exam or question template or alias.");
                accepted = template;
            }, new Size(690, 490))) return;

            draft.Templates.Add(accepted);
            ShowTemplateList(draft.Templates.Count - 1);
        }
    }
}
#endif
