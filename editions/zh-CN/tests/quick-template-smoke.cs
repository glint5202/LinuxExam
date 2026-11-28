using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using LinuxExam;

internal static partial class TeacherUiSmoke
{
    private static void ExerciseQuickTemplate(TeacherWindow window)
    {
        var pages = Value<TabControl>(window, "pages");
        pages.SelectedTab = pages.TabPages.Cast<TabPage>().Single(page => page.Text == "模拟软件模板");
        var view = pages.SelectedTab;
        var draft = Value<Exam>(window, "draft");
        int originalCount = draft.Templates.Count;

        RunModal(window, "快速新增命令", () => Click(view, "快速新增命令…"), dialog =>
        {
            QuickInput(dialog, "命令名称").Text = "quick-qc";
            QuickInput(dialog, "模拟终端输出").Text = "quality=ok\r\nreads=17";
            QuickInput(dialog, "虚拟输出文件").Text = "qc.tsv";
            QuickInput(dialog, "文件内容").Text = "test\tstatus\r\nbasic\tpass\r\n";
            Click(dialog, "应用");
        });
        var saved = draft.Templates.Last();
        Require(draft.Templates.Count == originalCount + 1 && saved.Name == "quick-qc" &&
            Value<ListBox>(window, "templates").SelectedItem.ToString() == saved.Name,
            "quick command appears as the selected template");

        var scene = new Scene { Templates = new List<ProgramTemplate> { Json.Clone(saved) } };
        Require(Shell.Run(scene, "quick-qc --help").Contains("--output") && scene.Files.Count == 1,
            "generated help explains the output option and leaves the virtual files unchanged");
        Require(Shell.Run(scene, "quick-qc") == "quality=ok\nreads=17" && scene.ExitCode == 0 &&
            scene.Files["/qc.tsv"].Text == "test\tstatus\nbasic\tpass\n", "quick command writes the default virtual output");
        Require(Shell.Run(scene, "quick-qc -o second.tsv") == "quality=ok\nreads=17" && scene.ExitCode == 0 &&
            Shell.Run(scene, "quick-qc --output=third.tsv") == "quality=ok\nreads=17" && scene.ExitCode == 0 &&
            scene.Files["/second.tsv"].Text == scene.Files["/qc.tsv"].Text &&
            scene.Files["/third.tsv"].Text == scene.Files["/qc.tsv"].Text, "both output flags can override the virtual path");
        Require(Shell.Run(scene, "quick-qc --bad").Contains("unrecognized option") && scene.ExitCode == 2,
            "quick commands use the existing argument validator");

        RunModal(window, "模拟软件模板", () => Click(view, "编辑…"), dialog =>
        {
            Controls<TextBox>(dialog).Single(input => input.Text == saved.Help).Text = "Updated help";
            Click(dialog, "应用");
        });
        Require(draft.Templates.Last().Help == "Updated help", "the full editor can update a quick command");

        RunModal(window, "快速新增命令", () => Click(view, "快速新增命令…"), dialog =>
        {
            QuickInput(dialog, "命令名称").Text = "discarded-demo";
            Click(dialog, "取消");
        });
        Require(draft.Templates.Count == originalCount + 1, "cancelling the quick form leaves the draft unchanged");

        RunModal(window, "快速新增命令", () => Click(view, "快速新增命令…"), dialog =>
        {
            QuickInput(dialog, "命令名称").Text = "quick-text";
            QuickInput(dialog, "模拟终端输出").Text = "output only";
            Click(dialog, "应用");
        });
        scene = new Scene { Templates = new List<ProgramTemplate> { Json.Clone(draft.Templates.Last()) } };
        Require(draft.Templates.Count == originalCount + 2 && Shell.Run(scene, "quick-text") == "output only" &&
            scene.ExitCode == 0 && scene.Files.Count == 1, "the virtual output file can be omitted");
        Programs.Validate(draft);
    }

    private static TextBox QuickInput(Form dialog, string label)
    {
        return Controls<TextBox>(dialog).Single(input => input.AccessibleName == label);
    }
}
