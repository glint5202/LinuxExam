#if !CONSOLE
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace LinuxExam
{
    internal sealed partial class TeacherWindow
    {
        private readonly Label globalLinuxSummary = new Label
        {
            AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(8, 0, 0, 0)
        };
        private readonly HashSet<Question> localMachineQuestions = new HashSet<Question>();

        private Control BuildGlobalLinuxSettings()
        {
            var bar = Bar();
            bar.Controls.Add(ActionButton("Edit global Linux settings...", EditGlobalLinux, true));
            bar.Controls.Add(globalLinuxSummary);
            return bar;
        }

        private void RefreshGlobalLinuxSettings()
        {
            globalLinuxSummary.Text = (draft.GlobalMachine == null ? "Per-question machine resources" : "Global machine enabled") +
                " / Preset files and directories: " + (draft.GlobalFiles == null ? 0 : draft.GlobalFiles.Count) +
                " / Environment variables: " + (draft.GlobalEnv == null ? 0 : draft.GlobalEnv.Count) + "";
        }

        private void EditGlobalLinux()
        {
            var scene = new Scene
            {
                Machine = draft.GlobalMachine == null ? new Machine() : Json.Clone(draft.GlobalMachine),
                Files = draft.GlobalFiles == null ? new Dictionary<string, Node>() : Json.Clone(draft.GlobalFiles),
                Env = draft.GlobalEnv == null ? new Dictionary<string, string>() : Json.Clone(draft.GlobalEnv)
            };
            var tabs = new TabControl { Dock = DockStyle.Fill };
            var resourceTab = Stack();
            var enabled = new CheckBox
            {
                Text = "Enable global machine", Checked = draft.GlobalMachine != null,
                Dock = DockStyle.Fill, Margin = new Padding(6, 0, 3, 0)
            };
            var resources = BuildResourceEditor(scene.Machine);
            resources.Enabled = enabled.Checked;
            enabled.CheckedChanged += delegate { resources.Enabled = enabled.Checked; };
            AddRow(resourceTab, enabled, 28);
            AddRow(resourceTab, Caption("Questions inherit this configuration by default. Clear this box and apply to remove the global machine."), 28);
            AddRow(resourceTab, resources, 100, true);
            AddDialogTab(tabs, "Machine resources", resourceTab);
            AddDialogTab(tabs, "Files and directories", WithResourceNote(BuildFileEditor(scene), "Available in all questions. Question-specific files and directories take precedence at the same path."));
            var environment = Fields();
            AddEnvironmentFields(environment, scene.Env);
            AddDialogTab(tabs, "Environment variables", WithResourceNote(environment, "Available in all questions. Question-specific values take precedence."));
            if (!EditDialog("Global Linux settings", tabs, delegate
            {
                if (enabled.Checked) Programs.ValidateMachine(scene.Machine, "Global machine resources");
                Teacher.ValidateGlobalFiles(scene.Files);
                Teacher.ValidateGlobalEnv(scene.Env);
            })) return;
            draft.GlobalMachine = enabled.Checked ? scene.Machine : null;
            draft.GlobalFiles = scene.Files;
            draft.GlobalEnv = scene.Env;
            RefreshGlobalLinuxSettings();
            status.Text = "Global Linux settings updated";
        }

        private void LoadMachineOverrides()
        {
            localMachineQuestions.Clear();
            var ids = new HashSet<string>(draft.MachineOverrides ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
            foreach (var question in draft.Questions.Where(item => ids.Contains(item.Id)))
                localMachineQuestions.Add(question);
        }

        private void StoreMachineOverrides()
        {
            // Keep the association during ID edits, even when two question IDs temporarily coincide.
            draft.MachineOverrides = draft.Questions.Where(localMachineQuestions.Contains).Select(item => item.Id)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        private void RenameQuestion(Question question, string id)
        {
            question.Id = id;
            if (localMachineQuestions.Contains(question)) StoreMachineOverrides();
        }

        private void CopyMachineOverride(Question original, Question copy)
        {
            if (localMachineQuestions.Contains(original) && localMachineQuestions.Add(copy)) StoreMachineOverrides();
        }

        private void RemoveMachineOverride(Question question)
        {
            if (localMachineQuestions.Remove(question)) StoreMachineOverrides();
        }

        private sealed class QuestionResources
        {
            public Control Control;
            public Machine Local;
            public bool Override;
        }

        private QuestionResources BuildQuestionResources(Scene scene)
        {
            var resources = new QuestionResources
            {
                Local = scene.Machine ?? new Machine(), Override = localMachineQuestions.Contains(currentQuestion)
            };
            if (draft.GlobalMachine == null)
            {
                resources.Control = WithResourceNote(BuildResourceEditor(resources.Local), "No global machine configured. This question uses the settings below.");
                return resources;
            }

            var panel = Stack();
            var options = Bar();
            var source = new ComboBox
            {
                AccessibleName = "Machine source", DropDownStyle = ComboBoxStyle.DropDownList,
                Width = 207, Margin = new Padding(4, 7, 3, 3)
            };
            source.Items.AddRange(new object[] { "Inherit global machine", "Use question-specific machine" });
            source.SelectedIndex = resources.Override ? 1 : 0;
            options.Controls.Add(source);
            var container = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
            var note = Caption("");
            Action renderEditor = delegate
            {
                if (container.Controls.Count > 0) container.Controls[0].Dispose();
                var editor = BuildResourceEditor(resources.Override ? resources.Local : Json.Clone(draft.GlobalMachine));
                editor.Enabled = resources.Override;
                container.Controls.Add(editor);
            };
            var copy = ActionButton("Copy global machine to question", delegate
            {
                resources.Local = Json.Clone(draft.GlobalMachine);
                renderEditor();
            });
            options.Controls.Add(copy);
            Action show = delegate
            {
                resources.Override = source.SelectedIndex == 1;
                copy.Enabled = resources.Override;
                note.Text = resources.Override ? "Edit this question's settings or copy the global machine as a starting point." : "Preview of global settings. Select a question-specific machine to edit.";
                renderEditor();
            };
            source.SelectedIndexChanged += delegate { show(); };
            show();
            AddRow(panel, options, 44);
            AddRow(panel, note, 27);
            AddRow(panel, container, 100, true);
            resources.Control = panel;
            return resources;
        }

        private void ApplyQuestionResourceMode(Question question, QuestionResources resources)
        {
            question.Initial.Machine = resources.Local;
            if (resources.Override ? localMachineQuestions.Add(question) : localMachineQuestions.Remove(question))
                StoreMachineOverrides();
        }

        private Control BuildQuestionFileEditor(Scene scene)
        {
            var files = BuildFileEditor(scene, parent =>
            {
                var effective = draft.EffectiveFiles(new Question { Initial = scene });
                Node directory;
                return effective.TryGetValue(parent, out directory) && directory.Dir;
            });
            return draft.GlobalFiles != null && draft.GlobalFiles.Count > 0
                ? WithResourceNote(files, "Edit this question's files and directories here. Question-specific paths take precedence. Manage presets in global Linux settings.")
                : files;
        }

        private static Control WithResourceNote(Control body, string note)
        {
            var panel = Stack();
            AddRow(panel, Caption(note), 29);
            AddRow(panel, body, 100, true);
            return panel;
        }

        private void AddQuestionEnvironmentFields(TableLayoutPanel fields, Dictionary<string, string> variables)
        {
            if (draft.GlobalEnv != null && draft.GlobalEnv.Count > 0)
                AddField(fields, "", Caption("Edit variables for this question here. Question-specific values take precedence. Manage presets in global Linux settings."));
            AddEnvironmentFields(fields, variables);
        }

        private void AddEnvironmentFields(TableLayoutPanel fields, Dictionary<string, string> variables)
        {
            var environment = TextField(true, true);
            Action refresh = delegate
            {
                environment.Text = String.Join("\r\n", variables.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Key + "=" + x.Value));
            };
            refresh();
            AddField(fields, "Environment variables", environment, 140);
            var bar = Bar();
            bar.Controls.Add(ActionButton("Edit variables...", delegate
            {
                var items = variables.Select(x => new Variable { Name = x.Key, Value = x.Value }).ToList();
                if (!EditList("Environment variables", items, x => x.Name, () => new Variable(), x =>
                {
                    var editor = Fields();
                    var name = ValueBox(x.Name);
                    var value = ValueBox(x.Value);
                    AddField(editor, "Variable", name);
                    AddField(editor, "Value", value);
                    return EditDialog("Variables and values", editor, delegate { x.Name = name.Text; x.Value = value.Text; }, new Size(590, 400));
                }, values =>
                {
                    if (values.Any(v => String.IsNullOrWhiteSpace(v.Name)) || values.Select(v => v.Name).Distinct(StringComparer.Ordinal).Count() != values.Count)
                        throw new InvalidDataException("Variable names must be unique and nonempty.");
                })) return;
                variables.Clear();
                foreach (var variable in items) variables.Add(variable.Name, variable.Value ?? "");
                refresh();
            }));
            AddField(fields, "", bar, 47);
        }

        private Control BuildResourceEditor(Machine machine)
        {
            if (machine.Disks == null) machine.Disks = new List<DiskResource>();
            if (machine.Gpus == null) machine.Gpus = new List<GpuResource>();
            if (machine.Processes == null) machine.Processes = new List<ProcessResource>();
            var fields = Fields();
            var host = ValueBox(machine.Hostname);
            host.AccessibleName = "Hostname";
            host.TextChanged += delegate { machine.Hostname = host.Text; };
            AddField(fields, "Hostname", host);
            var cpu = ValueBox(machine.CpuModel);
            cpu.AccessibleName = "CPU model";
            cpu.TextChanged += delegate { machine.CpuModel = cpu.Text; };
            AddField(fields, "CPU model", cpu);
            BindResourceInteger(fields, "CPU sockets", machine.Sockets, 1, value => machine.Sockets = value);
            BindResourceInteger(fields, "Cores per socket", machine.CoresPerSocket, 1, value => machine.CoresPerSocket = value);
            BindResourceInteger(fields, "Threads per core", machine.ThreadsPerCore, 1, value => machine.ThreadsPerCore = value);
            BindResourceInteger(fields, "Total memory (MiB)", machine.MemoryMiB, 1, value => machine.MemoryMiB = value);
            BindResourceInteger(fields, "Used memory (MiB)", machine.MemoryUsedMiB, 0, value => machine.MemoryUsedMiB = value);

            var devices = Bar();
            devices.Controls.Add(ActionButton("Disks...", delegate
            {
                EditList("Disk resources", machine.Disks, disk => disk.Device + "  " + disk.Mount, () => new DiskResource(), EditDisk);
            }));
            devices.Controls.Add(ActionButton("GPU…", delegate
            {
                EditList("GPU resources", machine.Gpus, gpu => gpu.Index + "  " + gpu.Name, () => new GpuResource(), EditGpu);
            }));
            devices.Controls.Add(ActionButton("Advanced machine settings...", delegate { EditResourceDetails(machine); }));
            AddField(fields, "Devices and advanced settings", devices, 46);
            return fields;
        }

        private static void BindResourceInteger(TableLayoutPanel fields, string label, int value, int minimum, Action<int> changed)
        {
            var number = ResourceInteger(value, minimum);
            number.AccessibleName = label;
            number.ValueChanged += delegate { changed((int)number.Value); };
            AddField(fields, label, number);
        }

        private static NumericUpDown ResourceInteger(int value, int minimum = 0)
        {
            return Number(value, Math.Min(minimum, value), Int32.MaxValue);
        }

        private bool EditDisk(DiskResource disk)
        {
            var fields = Fields();
            var device = ValueBox(disk.Device);
            var mount = ValueBox(disk.Mount);
            var fs = ValueBox(disk.FsType);
            var size = ResourceInteger(disk.SizeMiB);
            var used = ResourceInteger(disk.UsedMiB);
            AddField(fields, "Device path", device);
            AddField(fields, "Mount point", mount);
            AddField(fields, "Filesystem", fs);
            AddField(fields, "Capacity (MiB)", size);
            AddField(fields, "Used (MiB)", used);
            return EditDialog("Disk properties", fields, delegate
            {
                disk.Device = device.Text;
                disk.Mount = mount.Text;
                disk.FsType = fs.Text;
                disk.SizeMiB = (int)size.Value;
                disk.UsedMiB = (int)used.Value;
            }, new Size(600, 400));
        }

        private bool EditGpu(GpuResource gpu)
        {
            var fields = Fields();
            var index = ResourceInteger(gpu.Index);
            var model = ValueBox(gpu.Name);
            var bus = ValueBox(gpu.BusId);
            var memory = ResourceInteger(gpu.MemoryMiB);
            var reserved = ResourceInteger(gpu.ReservedMiB);
            var temperature = ResourceInteger(gpu.TemperatureC);
            var utilization = ResourceInteger(gpu.IdleUtilPercent);
            AddField(fields, "GPU index", index);
            AddField(fields, "GPU model", model);
            AddField(fields, "PCI bus address", bus);
            AddField(fields, "Total VRAM (MiB)", memory);
            AddField(fields, "Reserved VRAM (MiB)", reserved);
            AddField(fields, "Temperature (°C)", temperature);
            AddField(fields, "Base utilization (%)", utilization);
            return EditDialog("GPU properties", fields, delegate
            {
                gpu.Index = (int)index.Value;
                gpu.Name = model.Text;
                gpu.BusId = bus.Text;
                gpu.MemoryMiB = (int)memory.Value;
                gpu.ReservedMiB = (int)reserved.Value;
                gpu.TemperatureC = (int)temperature.Value;
                gpu.IdleUtilPercent = (int)utilization.Value;
            }, new Size(630, 440));
        }

        private static TextBox ResourceDecimal(double? value)
        {
            return ValueBox(value.HasValue ? value.Value.ToString("R", CultureInfo.InvariantCulture) : "");
        }

        private static double ReadResourceDecimal(TextBox input)
        {
            double value;
            if (!Double.TryParse(input.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) ||
                Double.IsNaN(value) || Double.IsInfinity(value) || value < 0)
                throw new InvalidDataException("Enter a nonnegative number. Use a period as the decimal separator.");
            return value;
        }

        private void EditResourceDetails(Machine machine)
        {
            var details = Json.Clone(machine);
            var fields = Fields();
            var cpuUser = ResourceDecimal(details.CpuUserPercent);
            var cpuSystem = ResourceDecimal(details.CpuSystemPercent);
            var cpuWait = ResourceDecimal(details.CpuWaitPercent);
            var load = details.LoadAverage ?? new List<double>();
            var loadNames = new[] { "1-minute load", "5-minute load", "15-minute load" };
            var loads = Enumerable.Range(0, 3).Select(i => ResourceDecimal(i < load.Count ? (double?)load[i] : null)).ToArray();
            var swap = ResourceInteger(details.SwapMiB);
            var swapUsed = ResourceInteger(details.SwapUsedMiB);
            var uptime = ResourceInteger(details.UptimeMinutes);
            var driver = ValueBox(details.DriverVersion);
            var cudaDriver = ValueBox(details.DriverCudaVersion);
            var cudaToolkit = ValueBox(details.ToolkitCudaVersion);
            var tabs = new TabControl { Dock = DockStyle.Fill };
            AddField(fields, "CPU user (%)", cpuUser);
            AddField(fields, "", Caption("Leave blank to calculate user CPU usage from visible processes."), 28);
            AddField(fields, "CPU system (%)", cpuSystem);
            AddField(fields, "CPU I/O wait (%)", cpuWait);
            for (var i = 0; i < loads.Length; i++) AddField(fields, loadNames[i], loads[i]);
            AddField(fields, "Total swap (MiB)", swap);
            AddField(fields, "Used swap (MiB)", swapUsed);
            AddField(fields, "Uptime (minutes)", uptime);
            AddDialogTab(tabs, "Load and swap", fields);
            var other = Fields();
            AddField(other, "NVIDIA driver version", driver);
            AddField(other, "Driver CUDA version", cudaDriver);
            AddField(other, "CUDA toolkit version", cudaToolkit);
            var bar = Bar();
            bar.Controls.Add(ActionButton("Processes...", delegate
            {
                EditList("Process resources", details.Processes, item => item.Pid + "  " + item.Command,
                    () => new ProcessResource(), item => EditProperties("Process properties", item));
            }));
            AddField(other, "Simulated processes", bar, 46);
            AddDialogTab(tabs, "Drivers and processes", other);
            EditDialog("Advanced machine resources", tabs, delegate
            {
                var user = String.IsNullOrWhiteSpace(cpuUser.Text) ? (double?)null : ReadResourceDecimal(cpuUser);
                var system = ReadResourceDecimal(cpuSystem);
                var wait = ReadResourceDecimal(cpuWait);
                var averages = loads.Select(ReadResourceDecimal).ToList();
                machine.CpuUserPercent = user;
                machine.CpuSystemPercent = system;
                machine.CpuWaitPercent = wait;
                machine.LoadAverage = averages;
                machine.SwapMiB = (int)swap.Value;
                machine.SwapUsedMiB = (int)swapUsed.Value;
                machine.UptimeMinutes = (int)uptime.Value;
                machine.DriverVersion = driver.Text;
                machine.DriverCudaVersion = cudaDriver.Text;
                machine.ToolkitCudaVersion = cudaToolkit.Text;
                machine.Processes = details.Processes;
            }, new Size(660, 545));
        }
    }
}
#endif
