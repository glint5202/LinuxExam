using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using LinuxExam;

internal static partial class TeacherUiSmoke
{
    private static void ExerciseGlobalLinux(TeacherWindow window, string work)
    {
        var source = Fixture();
        source.Questions[0].Initial.Machine.Hostname = "old-local-host";
        source.Questions[0].Initial.Env["SHARED_MODE"] = "local";
        var oldJson = Json.Parse<Dictionary<string, object>>(Json.Dump(source));
        foreach (var key in new[] { "GlobalMachine", "MachineOverrides", "GlobalFiles", "GlobalEnv" }) oldJson.Remove(key);
        var draft = Json.Parse<Exam>(Json.Dump(oldJson));
        var path = Path.Combine(work, "global-linux.exam.json");
        Invoke(window, "SetDraft", draft, path, true);
        var pages = Value<TabControl>(window, "pages");
        pages.SelectedIndex = 1;

        RunModal(window, "题目 q · 初始场景", delegate { Click(pages.SelectedTab, "编辑初始场景…"); }, scene =>
        {
            var resources = SelectEditorTab(scene, "计算资源");
            Require(ResourceField<TextBox>(resources, "主机名").Text == "old-local-host" &&
                !Controls<ComboBox>(resources).Any(), "legacy draft keeps the original local resource editor");
            Click(scene, "取消");
        });

        pages.SelectedIndex = 0;
        Action openGlobal = delegate { Click(pages.SelectedTab, "编辑全局 Linux 配置…"); };
        var original = Json.Dump(draft);
        RunModal(window, "全局 Linux 配置", openGlobal, dialog =>
        {
            Controls<CheckBox>(dialog).Single().Checked = true;
            ResourceField<TextBox>(dialog, "主机名").Text = "discarded-host";
            Click(dialog, "取消");
        });
        Require(Json.Dump(draft) == original, "canceling the global editor leaves an old draft unchanged");

        RunModal(window, "全局 Linux 配置", openGlobal, dialog =>
        {
            Controls<CheckBox>(dialog).Single().Checked = true;
            var resources = SelectEditorTab(dialog, "计算资源");
            ResourceField<TextBox>(resources, "主机名").Text = "global-lab";
            ResourceField<TextBox>(resources, "CPU 型号").Text = "Global CPU";
            ResourceField<NumericUpDown>(resources, "CPU 插槽数").Value = 2;
            ResourceField<NumericUpDown>(resources, "每插槽核心数").Value = 4;
            ResourceField<NumericUpDown>(resources, "每核心线程数").Value = 2;
            ResourceField<NumericUpDown>(resources, "总内存（MiB）").Value = 65536;

            RunModal(dialog, "磁盘资源", delegate { Click(resources, "磁盘…"); }, disks =>
            {
                Click(disks, "删除");
                RunModal(disks, "磁盘属性", delegate { Click(disks, "新增…"); }, disk =>
                {
                    ResourceField<TextBox>(disk, "设备路径").Text = "/dev/vdz1";
                    ResourceField<TextBox>(disk, "挂载点").Text = "/";
                    ResourceField<NumericUpDown>(disk, "总容量（MiB）").Value = 200000;
                    Click(disk, "应用");
                });
                RunModal(disks, "磁盘属性", delegate { Click(disks, "编辑…"); }, disk =>
                {
                    ResourceField<NumericUpDown>(disk, "已用容量（MiB）").Value = 4000;
                    Click(disk, "应用");
                });
                Click(disks, "应用");
            });
            RunModal(dialog, "GPU 资源", delegate { Click(resources, "GPU…"); }, gpus =>
            {
                RunModal(gpus, "GPU 属性", delegate { Click(gpus, "新增…"); }, gpu =>
                {
                    ResourceField<TextBox>(gpu, "GPU 型号").Text = "Global GPU";
                    ResourceField<NumericUpDown>(gpu, "总显存（MiB）").Value = 32768;
                    Click(gpu, "应用");
                });
                Click(gpus, "应用");
            });
            RunModal(dialog, "高级计算资源", delegate { Click(resources, "高级计算资源…"); }, advanced =>
            {
                ResourceField<TextBox>(advanced, "1 分钟负载").Text = "2.75";
                Click(advanced, "应用");
            });

            var files = SelectEditorTab(dialog, "文件与目录");
            AddSceneNode(dialog, files, "新增目录…", "目录属性", "/shared");
            AddSceneNode(dialog, files, "新增文件…", "虚拟文件属性", "/shared/input.txt", "global data");
            var environment = SelectEditorTab(dialog, "环境变量");
            RunModal(dialog, "环境变量", delegate { Click(environment, "编辑变量…"); }, list =>
            {
                RunModal(list, "变量名与值", delegate { Click(list, "新增…"); }, entry =>
                {
                    ResourceField<TextBox>(entry, "变量名").Text = "SHARED_MODE";
                    ResourceField<TextBox>(entry, "值").Text = "global";
                    Click(entry, "应用");
                });
                Click(list, "应用");
            });
            Click(dialog, "应用");
        });
        Require(draft.GlobalMachine.Hostname == "global-lab" && draft.GlobalMachine.CpuModel == "Global CPU" &&
            draft.GlobalMachine.Sockets == 2 && draft.GlobalMachine.CoresPerSocket == 4 && draft.GlobalMachine.ThreadsPerCore == 2 &&
            draft.GlobalMachine.MemoryMiB == 65536 && draft.GlobalMachine.LoadAverage[0] == 2.75 &&
            draft.GlobalMachine.Disks.Single().UsedMiB == 4000 && draft.GlobalMachine.Gpus.Single().Name == "Global GPU",
            "structured common and optional resource settings save to the global machine");
        Require(draft.GlobalFiles["/shared"].Dir && draft.GlobalFiles["/shared/input.txt"].Text == "global data" &&
            draft.GlobalEnv["SHARED_MODE"] == "global" && draft.Questions[0].Initial.Machine.Hostname == "old-local-host",
            "shared files, directories and variables are separate from the existing question settings");

        pages.SelectedIndex = 1;
        var listBox = Value<ListBox>(window, "questions");
        Click(pages.SelectedTab, "新增");
        var added = draft.Questions[1];
        added.Prompt = "查看模拟环境。";
        added.Parts[0].Prompt = "记录主机名。";
        ExerciseQuestionResourceTrial(window, pages.SelectedTab, added.Id, "global-lab", "global");
        listBox.SelectedIndex = 0;
        Action openScene = delegate { Click(pages.SelectedTab, "编辑初始场景…"); };
        RunModal(window, "题目 q · 初始场景", openScene, dialog =>
        {
            var resources = SelectEditorTab(dialog, "计算资源");
            var mode = Controls<ComboBox>(resources).Single();
            Require(mode.SelectedIndex == 0 && !ResourceField<TextBox>(resources, "主机名").Enabled &&
                ResourceField<TextBox>(resources, "主机名").Text == "global-lab", "global inheritance previews the effective resources read-only");
            mode.SelectedIndex = 1;
            Require(ResourceField<TextBox>(resources, "主机名").Text == "old-local-host", "local machine remains available when overriding");
            Click(resources, "从全局复制到本题");
            ResourceField<TextBox>(resources, "主机名").Text = "discarded-local";
            Click(dialog, "取消");
        });
        Require(!draft.MachineOverrides.Any() && draft.Questions[0].Initial.Machine.Hostname == "old-local-host",
            "canceling the question editor discards source changes and copied resource edits");

        RunModal(window, "题目 q · 初始场景", openScene, dialog =>
        {
            ResourceField<TextBox>(SelectEditorTab(dialog, "工作目录与环境"), "初始工作目录").Text = "/shared";
            var files = SelectEditorTab(dialog, "文件与目录");
            AddSceneNode(dialog, files, "新增文件…", "虚拟文件属性", "/shared/input.txt", "local data");
            var resources = SelectEditorTab(dialog, "计算资源");
            var mode = Controls<ComboBox>(resources).Single();
            mode.SelectedIndex = 1;
            Click(resources, "从全局复制到本题");
            ResourceField<TextBox>(resources, "主机名").Text = "isolated-q";
            mode.SelectedIndex = 0;
            mode.SelectedIndex = 1;
            Require(ResourceField<TextBox>(resources, "主机名").Text == "isolated-q", "switching sources retains pending question resource edits");
            Click(dialog, "应用");
        });
        Require(draft.MachineOverrides.SequenceEqual(new[] { "q" }) && draft.Questions[0].Initial.Cwd == "/shared" &&
            !draft.Questions[0].Initial.Files.ContainsKey("/shared") && draft.Questions[0].Initial.Files["/shared/input.txt"].Text == "local data",
            "question saves a local override, work directory and same-path file under a global-only directory");
        ExerciseQuestionResourceTrial(window, pages.SelectedTab, "q", "isolated-q", "local");

        var id = Value<TextBox>(window, "questionId");
        id.Text = added.Id;
        id.Text = "overridden";
        Click(pages.SelectedTab, "复制");
        var copy = draft.Questions[1];
        Require(draft.MachineOverrides.SequenceEqual(new[] { "overridden", copy.Id }) && !draft.MachineOverrides.Contains(added.Id) &&
            copy.Initial.Machine.Hostname == "isolated-q", "rename through a duplicate ID and copy preserve the associated question override");

        Click(window, "保存");
        var saved = Json.Load<Exam>(path);
        Invoke(window, "SetDraft", saved, path, true);
        RunModal(window, "题目 overridden · 初始场景", openScene, dialog =>
        {
            var resources = SelectEditorTab(dialog, "计算资源");
            Require(Controls<ComboBox>(resources).Single().SelectedIndex == 1 && ResourceField<TextBox>(resources, "主机名").Text == "isolated-q",
                "reloading the saved draft restores the question's explicit override selection");
            Controls<ComboBox>(resources).Single().SelectedIndex = 0;
            Click(dialog, "应用");
        });
        Require(!saved.MachineOverrides.Contains("overridden") && saved.Questions[0].Initial.Machine.Hostname == "isolated-q",
            "returning to global inheritance preserves the dormant question machine without using it");
        ExerciseQuestionResourceTrial(window, pages.SelectedTab, "overridden", "global-lab", "local");

        Teacher.Validate(saved);
        var preview = saved.MaterializeScenes();
        var inherited = preview.Questions.Single(item => item.Id == "overridden").Initial;
        var overridden = preview.Questions.Single(item => item.Id == copy.Id).Initial;
        var newQuestion = preview.Questions.Single(item => item.Id == added.Id).Initial;
        Require(inherited.Machine.Hostname == "global-lab" && overridden.Machine.Hostname == "isolated-q" &&
            inherited.Files["/shared/input.txt"].Text == "local data" && inherited.Env["SHARED_MODE"] == "local" &&
            newQuestion.Files["/shared/input.txt"].Text == "global data" && newQuestion.Env["SHARED_MODE"] == "global",
            "materializing the exam for preview uses the same effective configuration as the teacher trial");

        pages.SelectedIndex = 0;
        RunModal(window, "全局 Linux 配置", openGlobal, dialog =>
        {
            Controls<CheckBox>(dialog).Single().Checked = false;
            Click(dialog, "应用");
        });
        Require(saved.GlobalMachine == null && saved.MachineOverrides.SequenceEqual(new[] { copy.Id }) &&
            saved.GlobalFiles.ContainsKey("/shared/input.txt") && saved.GlobalEnv["SHARED_MODE"] == "global",
            "disabling the global machine preserves explicit override selections and independent global files and variables");
        pages.SelectedIndex = 1;
        ExerciseQuestionResourceTrial(window, pages.SelectedTab, "overridden", "isolated-q", "local");
    }

    private static TabPage SelectEditorTab(Form dialog, string name)
    {
        var tabs = Controls<TabControl>(dialog).Single();
        tabs.SelectedTab = tabs.TabPages.Cast<TabPage>().Single(tab => tab.Text == name);
        Application.DoEvents();
        return tabs.SelectedTab;
    }

    private static T ResourceField<T>(Control container, string caption) where T : Control
    {
        var label = Controls<Label>(container).Single(x => x.Visible && x.Text == caption);
        var form = (TableLayoutPanel)label.Parent;
        return (T)form.GetControlFromPosition(1, form.GetRow(label));
    }

    private static void AddSceneNode(Form dialog, TabPage files, string button, string title, string path, string content = null)
    {
        RunModal(dialog, title, delegate { Click(files, button); }, node =>
        {
            ResourceField<TextBox>(node, "绝对路径").Text = path;
            if (content != null) ResourceField<TextBox>(node, "文本内容").Text = content;
            Click(node, "应用");
        });
    }

    private static void ExerciseQuestionResourceTrial(TeacherWindow window, TabPage page, string id, string host, string environment)
    {
        RunModal(window, "题目试运行 · " + id, delegate { Click(page, "试运行本题…"); }, dialog =>
        {
            var input = Controls<TextBox>(dialog).Single(x => !x.Multiline);
            var output = Controls<TextBox>(dialog).Single(x => x.ReadOnly);
            input.Text = "hostname";
            Click(dialog, "运行");
            Require(output.Text.Contains(host), "question trial uses the expected machine " + host);
            input.Text = "printenv SHARED_MODE";
            Click(dialog, "运行");
            Require(output.Text.Contains(environment), "question trial uses the expected environment value " + environment);
            dialog.Close();
        });
    }
}
