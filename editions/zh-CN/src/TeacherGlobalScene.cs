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
            bar.Controls.Add(ActionButton("编辑全局 Linux 配置…", EditGlobalLinux, true));
            bar.Controls.Add(globalLinuxSummary);
            return bar;
        }

        private void RefreshGlobalLinuxSettings()
        {
            globalLinuxSummary.Text = (draft.GlobalMachine == null ? "计算资源按题设置" : "已启用全局计算资源") +
                "　/　预置文件与目录 " + (draft.GlobalFiles == null ? 0 : draft.GlobalFiles.Count) +
                " 项　/　环境变量 " + (draft.GlobalEnv == null ? 0 : draft.GlobalEnv.Count) + " 项";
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
                Text = "启用全局计算资源", Checked = draft.GlobalMachine != null,
                Dock = DockStyle.Fill, Margin = new Padding(6, 0, 3, 0)
            };
            var resources = BuildResourceEditor(scene.Machine);
            resources.Enabled = enabled.Checked;
            enabled.CheckedChanged += delegate { resources.Enabled = enabled.Checked; };
            AddRow(resourceTab, enabled, 28);
            AddRow(resourceTab, Caption("启用后，题目默认继承此配置。清除勾选并应用会移除这份全局计算资源。"), 28);
            AddRow(resourceTab, resources, 100, true);
            AddDialogTab(tabs, "计算资源", resourceTab);
            AddDialogTab(tabs, "文件与目录", WithResourceNote(BuildFileEditor(scene), "预置到所有题目。同路径的本题文件或目录优先。"));
            var environment = Fields();
            AddEnvironmentFields(environment, scene.Env);
            AddDialogTab(tabs, "环境变量", WithResourceNote(environment, "预置到所有题目。同名的本题环境变量优先。"));
            if (!EditDialog("全局 Linux 配置", tabs, delegate
            {
                if (enabled.Checked) Programs.ValidateMachine(scene.Machine, "全局计算资源");
                Teacher.ValidateGlobalFiles(scene.Files);
                Teacher.ValidateGlobalEnv(scene.Env);
            })) return;
            draft.GlobalMachine = enabled.Checked ? scene.Machine : null;
            draft.GlobalFiles = scene.Files;
            draft.GlobalEnv = scene.Env;
            RefreshGlobalLinuxSettings();
            status.Text = "已更新全局 Linux 配置";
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
                resources.Control = WithResourceNote(BuildResourceEditor(resources.Local), "试卷未启用全局计算资源。本题使用下方配置。");
                return resources;
            }

            var panel = Stack();
            var options = Bar();
            var source = new ComboBox
            {
                AccessibleName = "计算资源来源", DropDownStyle = ComboBoxStyle.DropDownList,
                Width = 207, Margin = new Padding(4, 7, 3, 3)
            };
            source.Items.AddRange(new object[] { "继承试卷全局配置", "使用本题独立配置" });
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
            var copy = ActionButton("从全局复制到本题", delegate
            {
                resources.Local = Json.Clone(draft.GlobalMachine);
                renderEditor();
            });
            options.Controls.Add(copy);
            Action show = delegate
            {
                resources.Override = source.SelectedIndex == 1;
                copy.Enabled = resources.Override;
                note.Text = resources.Override ? "可修改本题配置，也可从全局复制一份再修改。" : "下方为全局配置预览。切换为本题独立配置后即可修改。";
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
                ? WithResourceNote(files, "这里编辑本题文件与目录。同路径的本题设置优先；预置项目在全局 Linux 配置中编辑。")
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
                AddField(fields, "", Caption("这里编辑本题变量。同名的本题变量优先；预置变量在全局 Linux 配置中编辑。"));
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
            AddField(fields, "环境变量", environment, 140);
            var bar = Bar();
            bar.Controls.Add(ActionButton("编辑变量…", delegate
            {
                var items = variables.Select(x => new Variable { Name = x.Key, Value = x.Value }).ToList();
                if (!EditList("环境变量", items, x => x.Name, () => new Variable(), x =>
                {
                    var editor = Fields();
                    var name = ValueBox(x.Name);
                    var value = ValueBox(x.Value);
                    AddField(editor, "变量名", name);
                    AddField(editor, "值", value);
                    return EditDialog("变量名与值", editor, delegate { x.Name = name.Text; x.Value = value.Text; }, new Size(590, 400));
                }, values =>
                {
                    if (values.Any(v => String.IsNullOrWhiteSpace(v.Name)) || values.Select(v => v.Name).Distinct(StringComparer.Ordinal).Count() != values.Count)
                        throw new InvalidDataException("变量名应非空且唯一。");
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
            host.AccessibleName = "主机名";
            host.TextChanged += delegate { machine.Hostname = host.Text; };
            AddField(fields, "主机名", host);
            var cpu = ValueBox(machine.CpuModel);
            cpu.AccessibleName = "CPU 型号";
            cpu.TextChanged += delegate { machine.CpuModel = cpu.Text; };
            AddField(fields, "CPU 型号", cpu);
            BindResourceInteger(fields, "CPU 插槽数", machine.Sockets, 1, value => machine.Sockets = value);
            BindResourceInteger(fields, "每插槽核心数", machine.CoresPerSocket, 1, value => machine.CoresPerSocket = value);
            BindResourceInteger(fields, "每核心线程数", machine.ThreadsPerCore, 1, value => machine.ThreadsPerCore = value);
            BindResourceInteger(fields, "总内存（MiB）", machine.MemoryMiB, 1, value => machine.MemoryMiB = value);
            BindResourceInteger(fields, "已用内存（MiB）", machine.MemoryUsedMiB, 0, value => machine.MemoryUsedMiB = value);

            var devices = Bar();
            devices.Controls.Add(ActionButton("磁盘…", delegate
            {
                EditList("磁盘资源", machine.Disks, disk => disk.Device + "  " + disk.Mount, () => new DiskResource(), EditDisk);
            }));
            devices.Controls.Add(ActionButton("GPU…", delegate
            {
                EditList("GPU 资源", machine.Gpus, gpu => gpu.Index + "  " + gpu.Name, () => new GpuResource(), EditGpu);
            }));
            devices.Controls.Add(ActionButton("高级计算资源…", delegate { EditResourceDetails(machine); }));
            AddField(fields, "设备与高级设置", devices, 46);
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
            AddField(fields, "设备路径", device);
            AddField(fields, "挂载点", mount);
            AddField(fields, "文件系统", fs);
            AddField(fields, "总容量（MiB）", size);
            AddField(fields, "已用容量（MiB）", used);
            return EditDialog("磁盘属性", fields, delegate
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
            AddField(fields, "GPU 编号", index);
            AddField(fields, "GPU 型号", model);
            AddField(fields, "PCI 总线地址", bus);
            AddField(fields, "总显存（MiB）", memory);
            AddField(fields, "预留显存（MiB）", reserved);
            AddField(fields, "温度（°C）", temperature);
            AddField(fields, "基础利用率（%）", utilization);
            return EditDialog("GPU 属性", fields, delegate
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
                throw new InvalidDataException("请输入非负数值，小数使用英文句点。");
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
            var loadNames = new[] { "1 分钟负载", "5 分钟负载", "15 分钟负载" };
            var loads = Enumerable.Range(0, 3).Select(i => ResourceDecimal(i < load.Count ? (double?)load[i] : null)).ToArray();
            var swap = ResourceInteger(details.SwapMiB);
            var swapUsed = ResourceInteger(details.SwapUsedMiB);
            var uptime = ResourceInteger(details.UptimeMinutes);
            var driver = ValueBox(details.DriverVersion);
            var cudaDriver = ValueBox(details.DriverCudaVersion);
            var cudaToolkit = ValueBox(details.ToolkitCudaVersion);
            var tabs = new TabControl { Dock = DockStyle.Fill };
            AddField(fields, "CPU 用户态（%）", cpuUser);
            AddField(fields, "", Caption("留空时，用户态占用率从可见进程计算。"), 28);
            AddField(fields, "CPU 系统态（%）", cpuSystem);
            AddField(fields, "CPU 等待（%）", cpuWait);
            for (var i = 0; i < loads.Length; i++) AddField(fields, loadNames[i], loads[i]);
            AddField(fields, "总交换空间（MiB）", swap);
            AddField(fields, "已用交换空间（MiB）", swapUsed);
            AddField(fields, "运行时长（分钟）", uptime);
            AddDialogTab(tabs, "负载与交换空间", fields);
            var other = Fields();
            AddField(other, "NVIDIA 驱动版本", driver);
            AddField(other, "驱动 CUDA 版本", cudaDriver);
            AddField(other, "CUDA 工具包版本", cudaToolkit);
            var bar = Bar();
            bar.Controls.Add(ActionButton("进程…", delegate
            {
                EditList("进程资源", details.Processes, item => item.Pid + "  " + item.Command,
                    () => new ProcessResource(), item => EditProperties("进程属性", item));
            }));
            AddField(other, "模拟进程", bar, 46);
            AddDialogTab(tabs, "驱动与进程", other);
            EditDialog("高级计算资源", tabs, delegate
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
