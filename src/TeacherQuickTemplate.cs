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
            name.AccessibleName = "命令名称";
            output.AccessibleName = "模拟终端输出";
            filePath.AccessibleName = "虚拟输出文件";
            fileContent.AccessibleName = "文件内容";
            AddField(fields, name.AccessibleName, name);
            AddField(fields, output.AccessibleName, output, 103);
            AddField(fields, filePath.AccessibleName, filePath);
            AddField(fields, fileContent.AccessibleName, fileContent, 103);
            AddRow(panel, Caption("可选输出文件。支持 -o / --output 更换虚拟写入路径。"), 36);
            AddRow(panel, fields, 100, true);

            ProgramTemplate accepted = null;
            if (!EditDialog("快速新增命令", panel, delegate
            {
                var template = Teacher.QuickTemplate(name.Text, output.Text, filePath.Text, fileContent.Text);
                Teacher.PrepareTemplateTrial(template, new Scene());
                var existing = draft.Templates.Concat(draft.Questions.SelectMany(question =>
                    question.Initial.Templates ?? Enumerable.Empty<ProgramTemplate>()));
                if (existing.Any(other => other != null && (other.Name == template.Name ||
                    (other.Aliases != null && other.Aliases.Contains(template.Name)))))
                    throw new InvalidDataException("命令名称已用于试卷或题内模板的命令或别名。");
                accepted = template;
            }, new Size(690, 490))) return;

            draft.Templates.Add(accepted);
            ShowTemplateList(draft.Templates.Count - 1);
        }
    }
}
#endif
