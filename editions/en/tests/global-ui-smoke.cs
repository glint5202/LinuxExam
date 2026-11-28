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

        RunModal(window, "Question q - initial environment", delegate { Click(pages.SelectedTab, "Edit initial environment..."); }, scene =>
        {
            var resources = SelectEditorTab(scene, "Machine resources");
            Require(ResourceField<TextBox>(resources, "Hostname").Text == "old-local-host" &&
                !Controls<ComboBox>(resources).Any(), "legacy draft keeps the original local resource editor");
            Click(scene, "Cancel");
        });

        pages.SelectedIndex = 0;
        Action openGlobal = delegate { Click(pages.SelectedTab, "Edit global Linux settings..."); };
        var original = Json.Dump(draft);
        RunModal(window, "Global Linux settings", openGlobal, dialog =>
        {
            Controls<CheckBox>(dialog).Single().Checked = true;
            ResourceField<TextBox>(dialog, "Hostname").Text = "discarded-host";
            Click(dialog, "Cancel");
        });
        Require(Json.Dump(draft) == original, "canceling the global editor leaves an old draft unchanged");

        RunModal(window, "Global Linux settings", openGlobal, dialog =>
        {
            Controls<CheckBox>(dialog).Single().Checked = true;
            var resources = SelectEditorTab(dialog, "Machine resources");
            ResourceField<TextBox>(resources, "Hostname").Text = "global-lab";
            ResourceField<TextBox>(resources, "CPU model").Text = "Global CPU";
            ResourceField<NumericUpDown>(resources, "CPU sockets").Value = 2;
            ResourceField<NumericUpDown>(resources, "Cores per socket").Value = 4;
            ResourceField<NumericUpDown>(resources, "Threads per core").Value = 2;
            ResourceField<NumericUpDown>(resources, "Total memory (MiB)").Value = 65536;

            RunModal(dialog, "Disk resources", delegate { Click(resources, "Disks..."); }, disks =>
            {
                Click(disks, "Delete");
                RunModal(disks, "Disk properties", delegate { Click(disks, "Add..."); }, disk =>
                {
                    ResourceField<TextBox>(disk, "Device path").Text = "/dev/vdz1";
                    ResourceField<TextBox>(disk, "Mount point").Text = "/";
                    ResourceField<NumericUpDown>(disk, "Capacity (MiB)").Value = 200000;
                    Click(disk, "Apply");
                });
                RunModal(disks, "Disk properties", delegate { Click(disks, "Edit..."); }, disk =>
                {
                    ResourceField<NumericUpDown>(disk, "Used (MiB)").Value = 4000;
                    Click(disk, "Apply");
                });
                Click(disks, "Apply");
            });
            RunModal(dialog, "GPU resources", delegate { Click(resources, "GPU…"); }, gpus =>
            {
                RunModal(gpus, "GPU properties", delegate { Click(gpus, "Add..."); }, gpu =>
                {
                    ResourceField<TextBox>(gpu, "GPU model").Text = "Global GPU";
                    ResourceField<NumericUpDown>(gpu, "Total VRAM (MiB)").Value = 32768;
                    Click(gpu, "Apply");
                });
                Click(gpus, "Apply");
            });
            RunModal(dialog, "Advanced machine resources", delegate { Click(resources, "Advanced machine settings..."); }, advanced =>
            {
                ResourceField<TextBox>(advanced, "1-minute load").Text = "2.75";
                Click(advanced, "Apply");
            });

            var files = SelectEditorTab(dialog, "Files and directories");
            AddSceneNode(dialog, files, "Add directory...", "Directory properties", "/shared");
            AddSceneNode(dialog, files, "Add file...", "Virtual file properties", "/shared/input.txt", "global data");
            var environment = SelectEditorTab(dialog, "Environment variables");
            RunModal(dialog, "Environment variables", delegate { Click(environment, "Edit variables..."); }, list =>
            {
                RunModal(list, "Variables and values", delegate { Click(list, "Add..."); }, entry =>
                {
                    ResourceField<TextBox>(entry, "Variable").Text = "SHARED_MODE";
                    ResourceField<TextBox>(entry, "Value").Text = "global";
                    Click(entry, "Apply");
                });
                Click(list, "Apply");
            });
            Click(dialog, "Apply");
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
        Click(pages.SelectedTab, "Add");
        var added = draft.Questions[1];
        added.Prompt = "查看模拟环境。";
        added.Parts[0].Prompt = "记录Hostname。";
        ExerciseQuestionResourceTrial(window, pages.SelectedTab, added.Id, "global-lab", "global");
        listBox.SelectedIndex = 0;
        Action openScene = delegate { Click(pages.SelectedTab, "Edit initial environment..."); };
        RunModal(window, "Question q - initial environment", openScene, dialog =>
        {
            var resources = SelectEditorTab(dialog, "Machine resources");
            var mode = Controls<ComboBox>(resources).Single();
            Require(mode.SelectedIndex == 0 && !ResourceField<TextBox>(resources, "Hostname").Enabled &&
                ResourceField<TextBox>(resources, "Hostname").Text == "global-lab", "global inheritance previews the effective resources read-only");
            mode.SelectedIndex = 1;
            Require(ResourceField<TextBox>(resources, "Hostname").Text == "old-local-host", "local machine remains available when overriding");
            Click(resources, "Copy global machine to question");
            ResourceField<TextBox>(resources, "Hostname").Text = "discarded-local";
            Click(dialog, "Cancel");
        });
        Require(!draft.MachineOverrides.Any() && draft.Questions[0].Initial.Machine.Hostname == "old-local-host",
            "canceling the question editor discards source changes and copied resource edits");

        RunModal(window, "Question q - initial environment", openScene, dialog =>
        {
            ResourceField<TextBox>(SelectEditorTab(dialog, "Directory and environment"), "Initial working directory").Text = "/shared";
            var files = SelectEditorTab(dialog, "Files and directories");
            AddSceneNode(dialog, files, "Add file...", "Virtual file properties", "/shared/input.txt", "local data");
            var resources = SelectEditorTab(dialog, "Machine resources");
            var mode = Controls<ComboBox>(resources).Single();
            mode.SelectedIndex = 1;
            Click(resources, "Copy global machine to question");
            ResourceField<TextBox>(resources, "Hostname").Text = "isolated-q";
            mode.SelectedIndex = 0;
            mode.SelectedIndex = 1;
            Require(ResourceField<TextBox>(resources, "Hostname").Text == "isolated-q", "switching sources retains pending question resource edits");
            Click(dialog, "Apply");
        });
        Require(draft.MachineOverrides.SequenceEqual(new[] { "q" }) && draft.Questions[0].Initial.Cwd == "/shared" &&
            !draft.Questions[0].Initial.Files.ContainsKey("/shared") && draft.Questions[0].Initial.Files["/shared/input.txt"].Text == "local data",
            "question saves a local override, work directory and same-path file under a global-only directory");
        ExerciseQuestionResourceTrial(window, pages.SelectedTab, "q", "isolated-q", "local");

        var id = Value<TextBox>(window, "questionId");
        id.Text = added.Id;
        id.Text = "overridden";
        Click(pages.SelectedTab, "Duplicate");
        var copy = draft.Questions[1];
        Require(draft.MachineOverrides.SequenceEqual(new[] { "overridden", copy.Id }) && !draft.MachineOverrides.Contains(added.Id) &&
            copy.Initial.Machine.Hostname == "isolated-q", "rename through a duplicate ID and copy preserve the associated question override");

        Click(window, "Save");
        var saved = Json.Load<Exam>(path);
        Invoke(window, "SetDraft", saved, path, true);
        RunModal(window, "Question overridden - initial environment", openScene, dialog =>
        {
            var resources = SelectEditorTab(dialog, "Machine resources");
            Require(Controls<ComboBox>(resources).Single().SelectedIndex == 1 && ResourceField<TextBox>(resources, "Hostname").Text == "isolated-q",
                "reloading the saved draft restores the question's explicit override selection");
            Controls<ComboBox>(resources).Single().SelectedIndex = 0;
            Click(dialog, "Apply");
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
        RunModal(window, "Global Linux settings", openGlobal, dialog =>
        {
            Controls<CheckBox>(dialog).Single().Checked = false;
            Click(dialog, "Apply");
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
            ResourceField<TextBox>(node, "Absolute path").Text = path;
            if (content != null) ResourceField<TextBox>(node, "Text content").Text = content;
            Click(node, "Apply");
        });
    }

    private static void ExerciseQuestionResourceTrial(TeacherWindow window, TabPage page, string id, string host, string environment)
    {
        RunModal(window, "Question trial - " + id, delegate { Click(page, "Try this question..."); }, dialog =>
        {
            var input = Controls<TextBox>(dialog).Single(x => !x.Multiline);
            var output = Controls<TextBox>(dialog).Single(x => x.ReadOnly);
            input.Text = "hostname";
            Click(dialog, "Run");
            Require(output.Text.Contains(host), "question trial uses the expected machine " + host);
            input.Text = "printenv SHARED_MODE";
            Click(dialog, "Run");
            Require(output.Text.Contains(environment), "question trial uses the expected environment value " + environment);
            dialog.Close();
        });
    }
}
