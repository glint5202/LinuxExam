using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Windows.Forms;
using LinuxExam;

internal static partial class TeacherUiSmoke
{
    private const string Password = "teacher-smoke-password";

    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var exportFolders = new Queue<string>();
            var importFolders = new Queue<string>();
            var importKeys = new Queue<string>();
            var gradePaths = new Queue<string>();
            using (var window = new TeacherWindow(args[0], exportFolders.Dequeue, importFolders.Dequeue, importKeys.Dequeue,
                selectGradePath: gradePaths.Dequeue))
            {
                MoveOffscreen(window);
                window.Show();
                Application.DoEvents();
                ExerciseDraft(window, args[1]);
                ExerciseScene(window);
                ExerciseTemplateAndTrial(window);
                ExerciseQuickTemplate(window);
                ExerciseGradingLayout(window);
                ExerciseGrading(window, args[1], exportFolders, importFolders, importKeys, gradePaths);
                ExerciseGlobalLinux(window, args[1]);
                ExerciseTemporaryStudent(window, args[1]);
            }
            Console.WriteLine("Teacher UI smoke passed: identity field editing, draft save and reload, global and per-question Linux settings, quick and advanced templates, answer navigation, direct Markdown export, independent manual scores, and managed temporary student review.");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    private static void ExerciseScene(TeacherWindow window)
    {
        var pages = Value<TabControl>(window, "pages");
        pages.SelectedIndex = 1;
        RunModal(window, "Question q - initial environment", delegate { Click(pages.SelectedTab, "Edit initial environment..."); }, scene =>
        {
            var tabs = Controls<TabControl>(scene).Single();
            tabs.SelectedIndex = 1;
            RunModal(scene, "Virtual file properties", delegate { Click(tabs.SelectedTab, "Add file..."); }, file =>
            {
                var path = Controls<TextBox>(file).Single(x => x.Text == "/");
                path.Text = "/teacher-ui.txt";
                Controls<TextBox>(file).Single(x => x.Text == "0644").Text = "0640";
                var content = Controls<TextBox>(file).Single(x => x.Multiline);
                content.Text = "私有场景样例";
                Click(file, "Calculate size from text");
                Click(file, "Apply");
            });
            Click(scene, "Apply");
        });
        var item = Value<Exam>(window, "draft").Questions[0].Initial.Files["/teacher-ui.txt"];
        Require(item.Text == "私有场景样例" && item.Size == System.Text.Encoding.UTF8.GetByteCount(item.Text) &&
            item.Mode == "0640", "scene file content, size and permission bits saved");
    }

    private static void ExerciseDraft(TeacherWindow window, string work)
    {
        var pages = Value<TabControl>(window, "pages");
        Require(pages.TabPages.Count == 6, "all six work areas must exist");
        Click(window, "Load demo");
        Require(Value<Exam>(window, "draft").Questions.Count >= 2, "sample paper loads");

        var fixture = Fixture();
        fixture.Fields.Add(new Field { Id = "school", Label = "学校", Required = true });
        Invoke(window, "SetDraft", fixture, null, true);
        var settings = (Panel)pages.SelectedTab.Controls[0];
        var previousSize = window.Size;
        window.Size = window.MinimumSize;
        Application.DoEvents();
        Require(settings.VerticalScroll.Visible, "settings can scroll at the minimum window size");
        settings.AutoScrollPosition = new Point(0, settings.VerticalScroll.Maximum);
        var fields = Value<DataGridView>(window, "identityFields");
        var fieldBounds = settings.RectangleToClient(fields.RectangleToScreen(fields.ClientRectangle));
        Require(settings.AutoScrollPosition.Y < 0 && settings.ClientRectangle.Contains(fieldBounds),
            "scrolling makes the identity fields reachable");
        var matchColumn = fields.Columns.Cast<DataGridViewColumn>().Single(x => x.DataPropertyName == "Match");
        Require(matchColumn.HeaderText == "Match duplicates" && matchColumn.ToolTipText.Contains("all checked fields") &&
            matchColumn.ToolTipText.Contains("Both submissions are retained"),
            "the Match column explains duplicate-identity detection");
        Require(matchColumn.Width >= matchColumn.GetPreferredWidth(DataGridViewAutoSizeColumnMode.ColumnHeader, true) &&
            fields.GetColumnDisplayRectangle(matchColumn.Index, true).Width == matchColumn.Width,
            "the duplicate-identity header is fully visible at the minimum window size");
        var deleteField = Controls<Button>(pages.SelectedTab).Single(x => x.Text == "Remove selected field");
        RequireUnclipped(deleteField, pages.SelectedTab);
        fields.CurrentCell = fields.Rows[1].Cells[1];
        Click(pages.SelectedTab, "Remove selected field");
        Require(fixture.Fields.Select(field => field.Id).SequenceEqual(new[] { "id" }),
            "deleting a selected required field removes it from the draft");
        Click(pages.SelectedTab, "Add field");
        BeginCellEdit(fields, 1, 0).Text = "unfinished";
        Click(pages.SelectedTab, "Remove selected field");
        Require(fields.Rows.Count == 1 && fixture.Fields.Count == 1, "an unfinished identity field can be deleted during editing");
        fields.CurrentCell = fields.Rows[0].Cells[0];
        Click(pages.SelectedTab, "Remove selected field");
        Require(fixture.Fields.Count == 0 && !deleteField.Enabled, "the last field can be removed from the draft");
        Click(pages.SelectedTab, "Add field");
        EditCell(fields, 0, 0, "id");
        EditCell(fields, 0, 1, "Student ID");
        fields.Rows[0].Cells[2].Value = true;
        Click(pages.SelectedTab, "Add field");
        EditCell(fields, 1, 0, "section");
        EditCell(fields, 1, 1, "班级");
        window.Size = previousSize;
        settings.AutoScrollPosition = Point.Empty;

        var preExamInstructions = Value<TextBox>(window, "examPreExamInstructions");
        var instructions = Value<TextBox>(window, "examInstructions");
        var showPoints = Value<CheckBox>(window, "examShowPoints");
        Require(preExamInstructions.Multiline && !preExamInstructions.ReadOnly && instructions.Multiline && !instructions.ReadOnly,
            "both instruction fields accept multiple lines");
        Value<TextBox>(window, "examTitle").Text = "教师界面验收";
        Value<NumericUpDown>(window, "examMinutes").Value = 4;
        preExamInstructions.Text = "考前准备\r\n请核对考生信息。";
        instructions.Text = "考试规则\r\n按Questions要求提交答案。";
        Require(showPoints.Checked && showPoints.Text == "Show points to students", "point visibility is shown in the guided settings");
        showPoints.Checked = false;

        pages.SelectedIndex = 1;
        var questionPrompt = Value<TextBox>(window, "questionPrompt");
        Require(questionPrompt.Multiline && !questionPrompt.ReadOnly, "main question prompt accepts multiple lines");
        const string editedQuestion = "大题第一行\r\n大题第二行";
        const string editedPart = "小问第一行\r\n小问第二行";
        questionPrompt.Text = editedQuestion;
        Value<TextBox>(window, "questionNotes").Text = "教师阅卷参考";
        var parts = Value<DataGridView>(window, "parts");
        ExercisePointCultures(parts, () => fixture.Questions[0].Parts[0].Points, 1.5m, delegate
        {
            try { Invoke(window, "CommitParts"); return true; }
            catch (TargetInvocationException error)
            {
                if (error.InnerException is InvalidDataException) return false;
                throw;
            }
        });
        EditCell(parts, 0, 2, "4");
        var culture = CultureInfo.CurrentCulture;
        try
        {
            var dialogCulture = CultureInfo.GetCultureInfo("en-BE");
            System.Threading.Thread.CurrentThread.CurrentCulture = dialogCulture;
            RunModal(window, "Edit selected part", delegate { Click(pages.SelectedTab, "Edit selected part..."); }, dialog =>
            {
                var partPrompt = Controls<TextBox>(dialog).Single(x => x.Multiline);
                Require(!partPrompt.ReadOnly, "part prompt accepts multiple lines");
                partPrompt.Text = editedPart;
                Controls<TextBox>(dialog).Single(x => x.Text == "4").Text = 4.5m.ToString(dialogCulture);
                Click(dialog, "Apply");
            });
            Require(fixture.Questions[0].Parts[0].Points == 4.5m, "part dialog commits a local decimal");
        }
        finally { System.Threading.Thread.CurrentThread.CurrentCulture = culture; }
        EditCell(parts, 0, 2, "4");
        Click(pages.SelectedTab, "Duplicate");
        Require(fixture.Questions.Count == 2 && fixture.Questions[1].Parts[0].Points == 4, "copy keeps edited part");
        Require(fixture.Questions[1].Notes == "教师阅卷参考", "copy keeps private notes");
        Require(fixture.Questions[1].Prompt == editedQuestion && fixture.Questions[1].Parts[0].Prompt == editedPart,
            "copy keeps both edited prompts");
        Value<ListBox>(window, "questions").SelectedIndex = 0;
        var raw = Value<TextBox>(window, "raw");
        pages.SelectedIndex = 3;
        var parsed = Json.Parse<Exam>(raw.Text);
        Require(parsed.Title == "教师界面验收" && parsed.PreExamInstructions == preExamInstructions.Text &&
            parsed.Instructions == instructions.Text && !parsed.ShowPoints, "raw view reflects guided exam settings");
        parsed.Title = "JSON 同步验收";
        parsed.PreExamInstructions = "JSON Before you start\n第二行";
        parsed.Instructions = "JSON Exam instructions\n第二行";
        parsed.ShowPoints = true;
        raw.Text = Json.Dump(parsed);
        pages.SelectedIndex = 0;
        Require(pages.SelectedIndex == 3, "edited JSON must be applied or discarded before leaving");
        Click(pages.SelectedTab, "Apply JSON");
        pages.SelectedIndex = 0;
        Require(Value<TextBox>(window, "examTitle").Text == parsed.Title &&
            preExamInstructions.Text == "JSON Before you start\r\n第二行" && instructions.Text == "JSON Exam instructions\r\n第二行" &&
            showPoints.Checked, "guided exam settings reflect applied JSON");
        showPoints.Checked = false;

        var path = Path.Combine(work, "draft.exam.json");
        Assign(window, "draftPath", path);
        Click(window, "Save");
        var saved = Json.Load<Exam>(path);
        Require(saved.Title == parsed.Title && saved.Minutes == 4 && !saved.ShowPoints &&
            saved.PreExamInstructions == parsed.PreExamInstructions && saved.Instructions == parsed.Instructions,
            "saved draft retains guided and JSON exam settings");
        Require(saved.Questions[0].Prompt == editedQuestion && saved.Questions[0].Parts[0].Prompt == editedPart &&
            saved.Questions[0].Parts[0].Points == 4 && saved.Questions[0].Notes == "教师阅卷参考",
            "saved draft retains question edits");
        Require(saved.Fields.Select(field => field.Id).SequenceEqual(new[] { "id", "section" }),
            "draft save retains newly added fields and omits deleted ones");
        Invoke(window, "SetDraft", Fixture(), null, true);
        Invoke(window, "SetDraft", Json.Load<Exam>(path), path, true);
        Require(Value<TextBox>(window, "examTitle").Text == saved.Title &&
            preExamInstructions.Text == "JSON Before you start\r\n第二行" && instructions.Text == "JSON Exam instructions\r\n第二行" &&
            !showPoints.Checked, "reloading a saved draft restores exam settings");
        Require(fields.Rows.Cast<DataGridViewRow>().Select(row => ((Field)row.DataBoundItem).Label)
            .SequenceEqual(new[] { "Student ID", "班级" }), "reloading restores the retained identity fields to the grid");
        Teacher.Validate(saved);
        var packageFolder = Path.Combine(work, "identity-package");
        Secure.Publish(saved, Password, packageFolder, true);
        var package = Path.Combine(packageFolder, "exam.package");
        Require(Secure.Fields(package).Select(field => field.Id).SequenceEqual(new[] { "id", "section" }),
            "student opening fields follow the saved draft");
        var session = Secure.Open(package, Password, new Dictionary<string, string> { { "id", "20260003" } },
            Path.Combine(packageFolder, "student-data"), true);
        try
        {
            Require(!session.Data.Identity.ContainsKey("school") && !session.Data.Identity.ContainsKey("unfinished") &&
                String.IsNullOrEmpty(session.Data.Identity["section"]), "student opening never asks for the deleted fields");
        }
        finally { Secure.Close(session); }
    }

    private static void ExerciseTemplateAndTrial(TeacherWindow window)
    {
        var pages = Value<TabControl>(window, "pages");
        pages.SelectedIndex = 2;
        RunModal(window, "Software templates", delegate { Click(pages.SelectedTab, "Add..."); }, dialog =>
        {
            var name = Controls<TextBox>(dialog).First(x => x.Text == "tool");
            name.Text = "testkit";
            RunModal(dialog, "Arguments and options", delegate { Click(dialog, "Arguments and options..."); }, arguments =>
            {
                RunModal(arguments, "Positional argument", delegate { Click(arguments, "Add..."); }, argument =>
                {
                    var inputs = Controls<TextBox>(argument).Where(x => !x.Multiline).ToList();
                    inputs[0].Text = "message";
                    inputs[1].Text = "trial";
                    Click(argument, "Apply");
                });
                Click(arguments, "Apply");
            });
            RunModal(dialog, "Rules (first match", delegate { Click(dialog, "Rules and effects..."); }, rules =>
            {
                RunModal(rules, "Behavior rule", delegate { Click(rules, "Edit..."); }, rule =>
                {
                    Controls<TextBox>(rule).First(x => x.Multiline).Text = "status={{message}}";
                    Click(rule, "Apply");
                });
                Click(rules, "Apply");
            });
            Click(dialog, "Apply");
        });
        Require(Value<Exam>(window, "draft").Templates.Single().Name == "testkit", "authoring saves the new command");
        RunModal(window, "Template trial", delegate { Click(pages.SelectedTab, "Try..."); }, dialog =>
        {
            var input = Controls<TextBox>(dialog).Single(x => !x.Multiline);
            var output = Controls<TextBox>(dialog).Single(x => x.ReadOnly);
            input.Text = "testkit checked";
            Click(dialog, "Run");
            Require(output.Text.Contains("Exit code: 0") && output.Text.Contains("status=checked"), "authored argument binding and output execute");
            input.Text = "mkdir teacher-ui-trial";
            Click(dialog, "Run");
            Require(output.Text.Contains("Exit code: 0"), "trial executes on simulated scene");
            Click(dialog, "Reset trial");
            Require(output.Text.Length == 0, "reset clears trial history");
            input.Text = "test -d teacher-ui-trial";
            Click(dialog, "Run");
            Require(output.Text.Contains("Exit code: 1"), "reset restores scene");
            dialog.Close();
        });
        Require(!Value<Exam>(window, "draft").Questions[0].Initial.Files.ContainsKey("/teacher-ui-trial"), "trial does not mutate authored scene");
    }

    private static void ExerciseGradingLayout(TeacherWindow window)
    {
        var pages = Value<TabControl>(window, "pages");
        pages.SelectedIndex = 5;
        var page = pages.SelectedTab;
        var attempts = Value<ComboBox>(window, "gradingAttempts");
        var position = Value<Label>(window, "gradingAttemptPosition");
        var evidence = Controls<TabControl>(page).Single();
        var split = Controls<SplitContainer>(page).Single();
        var notes = Value<CheckBox>(window, "reviewNotes");
        var originalSize = window.Size;
        var originalSplitter = split.SplitterDistance;
        var labels = new[] { "Import submissions", "Previous", "Next", "Export readable reports...", "Open grades...", "Save grades...", "Save grades as...", "Export scores and evidence..." };
        Require(!notes.Checked && !notes.Enabled, "private notes are unavailable before a matching rubric is loaded");
        Require(Controls<Label>(page).All(x => !x.Text.Contains("age.exe")), "the grading page has no legacy age program picker");

        foreach (var size in new[] { originalSize, new Size(980, 700), window.MinimumSize })
        {
            window.Size = size;
            Application.DoEvents();
            var controls = new List<Control> { attempts, position, notes, Controls<Label>(page).Single(x => x.Text == "Current submission") };
            foreach (var label in labels)
            {
                var button = Controls<Button>(page).Single(x => x.Text == label);
                Require(button.Width >= button.PreferredSize.Width && button.Height >= button.PreferredSize.Height,
                    "grading button is sized for its text: " + label);
                controls.Add(button);
            }
            var occupied = new List<Rectangle>();
            foreach (var control in controls)
            {
                RequireUnclipped(control, page);
                var bounds = control.Parent.RectangleToScreen(control.Bounds);
                Require(occupied.All(other => !other.IntersectsWith(bounds)), "grading controls do not overlap: " + control.Text);
                occupied.Add(bounds);
            }
            Require(attempts.Width >= TextRenderer.MeasureText("20260001", attempts.Font).Width + SystemInformation.VerticalScrollBarWidth,
                "the attempt selector has room for a student identifier and dropdown arrow");
            Require(notes.Width >= notes.PreferredSize.Width && notes.Height >= notes.PreferredSize.Height,
                "the private notes checkbox is sized for its text");
            RequireUnclipped(evidence, page);
            RequireEvidenceHeadings(evidence);
        }

        split.SplitterDistance = split.Width - split.SplitterWidth - split.Panel2MinSize;
        for (var i = 0; i < evidence.TabCount; i++)
        {
            evidence.SelectedIndex = i;
            Application.DoEvents();
            Require(evidence.SelectedTab.Visible, "evidence view can be opened in the narrow pane: " + evidence.SelectedTab.Text);
            RequireEvidenceHeadings(evidence);
        }
        evidence.SelectedIndex = 0;
        split.SplitterDistance = originalSplitter;
        window.Size = originalSize;
        Application.DoEvents();
    }

    private static void RequireUnclipped(Control control, Control page)
    {
        var bounds = control.Parent.RectangleToScreen(control.Bounds);
        var label = control is ComboBox ? "attempt selector" : control is TabControl ? "evidence tabs" : control.Text;
        Require(control.Visible && bounds.Width > 0 && bounds.Height > 0, "grading control is visible: " + label);
        for (var parent = control.Parent; parent != page.Parent; parent = parent.Parent)
        {
            var available = parent.RectangleToScreen(parent.ClientRectangle);
            Require(available.Contains(bounds), "grading control is clipped: " + label + " " + bounds + " in " + available);
        }
    }

    private static void RequireEvidenceHeadings(TabControl evidence)
    {
        Require(evidence.TabCount == 6, "all evidence views are available");
        for (var i = 0; i < evidence.TabCount; i++)
        {
            var heading = evidence.TabPages[i].Text;
            var bounds = evidence.GetTabRect(i);
            var textWidth = TextRenderer.MeasureText(heading, evidence.Font, Size.Empty, TextFormatFlags.NoPadding).Width;
            Require(evidence.ClientRectangle.Contains(bounds) && bounds.Width >= textWidth,
                "evidence tab heading is fully visible: " + heading + " " + bounds + " in " + evidence.ClientRectangle + " for text width " + textWidth);
        }
    }

    private static void ExerciseGrading(TeacherWindow window, string work, Queue<string> exportFolders,
        Queue<string> importFolders, Queue<string> importKeys, Queue<string> gradePaths)
    {
        var paper = Fixture();
        paper.Fields.Add(new Field { Id = "optional", Label = "可选识别码", Match = true });
        paper.Questions[0].Initial.Files["/original"] = new Node();
        var root = Path.Combine(work, "grading");
        Directory.CreateDirectory(root);
        Teacher.AtomicText(Path.Combine(root, "teacher-source.json"), Json.Dump(paper));
        var publicPaper = Json.Clone(paper);
        publicPaper.Questions[0].Notes = null;
        Secure.Publish(publicPaper, Password, root, true);
        var session = Secure.Open(Path.Combine(root, "exam.package"), Password,
            new Dictionary<string, string> { { "id", "20260001" } }, Path.Combine(root, "data"), true);
        var firstAttemptId = session.Data.Attempt;
        try
        {
            Runtime.Focus(session, false);
            Runtime.Command(session, "a", "echo tested > result.txt");
            Runtime.Command(session, "a", "chmod 777 result.txt; chmod 777 /original; chmod 644 /original");
            Runtime.Command(session, "a", "touch /original");
            Runtime.WriteText(session, "a", "考生Written answer");
            Runtime.WriteText(session, "b", "第二小题作答");
            Secure.Submit(session, false);
        }
        finally { Secure.Close(session); }
        var secondSession = Secure.Open(Path.Combine(root, "exam.package"), Password,
            new Dictionary<string, string> { { "id", "20260002" } }, Path.Combine(root, "data-second"), true);
        var secondAttemptId = secondSession.Data.Attempt;
        try
        {
            Runtime.WriteText(secondSession, "a", "另一考生的Submission");
            Secure.Submit(secondSession, false);
        }
        finally { Secure.Close(secondSession); }

        var pages = Value<TabControl>(window, "pages");
        pages.SelectedIndex = 5;
        var directoryInput = Value<TextBox>(window, "gradingDirectory");
        var keyInput = Value<TextBox>(window, "gradingKey");
        var plainFolder = Path.Combine(work, "readable-answers");
        importFolders.Enqueue(root);
        exportFolders.Enqueue(plainFolder);
        Click(pages.SelectedTab, "Export readable reports...");
        Require(directoryInput.Text == root && keyInput.Text == Path.Combine(root, "teacher.key"),
            "the first export opens the answer directory and detects the adjacent teacher key without another picker");
        var attempts = Value<ComboBox>(window, "gradingAttempts");
        var position = Value<Label>(window, "gradingAttemptPosition");
        var previousAttempt = Controls<Button>(pages.SelectedTab).Single(x => x.Text == "Previous");
        var nextAttempt = Controls<Button>(pages.SelectedTab).Single(x => x.Text == "Next");
        Require(attempts.Items.Count == 2, "answer selector shows both decrypted attempts");
        Require(attempts.SelectedIndex == 0 && position.Text == "Submission 1 / 2 submission(s)" && !previousAttempt.Enabled && nextAttempt.Enabled,
            "first attempt and boundary navigation are clear on import");
        Click(pages.SelectedTab, "Next");
        Require(attempts.SelectedIndex == 1 && position.Text == "Submission 2 / 2 submission(s)" && previousAttempt.Enabled && !nextAttempt.Enabled,
            "next button selects the second attempt and updates position");
        Click(pages.SelectedTab, "Previous");
        Require(attempts.SelectedIndex == 0 && position.Text == "Submission 1 / 2 submission(s)", "previous button returns to the first position");
        var firstIndex = attempts.FindString("20260001");
        var secondIndex = attempts.FindString("20260002");
        attempts.SelectedIndex = firstIndex;
        var timeline = Value<TextBox>(window, "gradingTimeline");
        Require(timeline.Text.Contains("Network time") && timeline.Text.Contains("Exam window lost focus") && timeline.Text.Contains("Manual submission"),
            "the selected student's time and focus evidence is visible without exporting");
        attempts.SelectedIndex = secondIndex;
        Require(!timeline.Text.Contains("Exam window lost focus"), "changing students refreshes the timeline");
        attempts.SelectedIndex = firstIndex;
        var messages = Value<TextBox>(window, "gradingMessages").Text;
        Require(messages.Contains("Incomplete duplicate-matching fields") && !messages.Contains("Duplicate identity"), "empty optional identifiers are not duplicates");
        Require(Value<TextBox>(window, "gradingAnswer").Text.Contains("考生Written answer"), "written answer visible");
        var evidence = Value<TextBox>(window, "gradingEvidence").Text;
        Require(evidence.Contains("echo tested") &&
            Value<TextBox>(window, "gradingFiles").Text.Contains("result.txt"), "terminal and files visible");
        Require(Value<TextBox>(window, "gradingFiles").Text.Contains("0777") &&
            !evidence.Contains("Modified /original ") && evidence.Contains("Modification order updated /original - modification order Not recorded → "),
            "final modes and the touch-only change are visible");
        Require(evidence.Contains("Final machine resources") && evidence.Contains("used 20480 MiB + 7 bytes"),
            "teacher window shows final disk usage for a sub-MiB change");
        Require(Value<TextBox>(window, "gradingNotes").Text == "独立的教师阅卷参考", "separate private notes visible");

        var notes = Value<CheckBox>(window, "reviewNotes");
        Require(notes.Enabled && !notes.Checked, "private notes are opt-in when the rubric matches the loaded papers");
        var plainFiles = Directory.GetFiles(plainFolder);
        Require(plainFiles.Length == 2 && plainFiles.All(file => Path.GetExtension(file) == ".md"),
            "the grading button exports a Markdown file for each attempt before scoring");
        var plainReports = plainFiles.Select(File.ReadAllText).ToList();
        Require(plainReports.Any(report => report.Contains("考生Written answer") && report.Contains("echo tested")) &&
            plainReports.Any(report => report.Contains("另一考生的Submission")), "batch Markdown includes evidence from both attempts");
        Require(plainReports.All(report => !report.Contains("独立的教师阅卷参考")), "default Markdown excludes private notes");
        var notesFolder = Path.Combine(work, "readable-answers-with-notes");
        exportFolders.Enqueue(notesFolder);
        notes.Checked = true;
        Click(pages.SelectedTab, "Export readable reports...");
        var privateFiles = Directory.GetFiles(notesFolder, "*.md");
        Require(privateFiles.Length == 2 && privateFiles.All(file => File.ReadAllText(file).Contains("独立的教师阅卷参考")),
            "explicit opt-in includes private notes on each readable answer");
        Require(!notes.Checked, "private notes are unchecked for the next export");

        var grid = Value<DataGridView>(window, "gradingParts");
        grid.CurrentCell = grid.Rows[1].Cells[0];
        Require(Value<TextBox>(window, "gradingAnswer").Text.Contains("第二小题作答"), "moving to a different subquestion refreshes evidence");
        ExercisePointCultures(grid, () => Value<Dictionary<string, Grade>>(window, "grades")[firstAttemptId + "/q/a"].Score.Value, 0.2m,
            () => (bool)Invoke(window, "CommitGradingEdit"));
        EditCell(grid, 0, 2, 2.5m.ToString());
        BeginCellEdit(grid, 0, 3).Text = "命令和结果对应";
        Click(pages.SelectedTab, firstIndex == 0 ? "Next" : "Previous");
        Require(attempts.SelectedIndex == secondIndex && Value<TextBox>(window, "gradingAnswer").Text.Contains("另一考生的Submission") &&
            GradeCell(grid, 2) == "" && GradeCell(grid, 3) == "", "button switches evidence and keeps another student's scores empty");

        BeginCellEdit(grid, 0, 3).Text = "第二份Comment";
        attempts.SelectedIndex = firstIndex;
        Require(attempts.SelectedIndex == firstIndex, "comment-only editing does not prevent navigation");
        attempts.SelectedIndex = secondIndex;
        Require(GradeCell(grid, 2) == "" && GradeCell(grid, 3) == "第二份Comment",
            "comment-only editing survives switching attempts");
        var lateSession = Secure.Open(Path.Combine(root, "exam.package"), Password,
            new Dictionary<string, string> { { "id", "20260003" } }, Path.Combine(root, "data-late"), true);
        try { Secure.Submit(lateSession, false); }
        finally { Secure.Close(lateSession); }
        var invalid = Path.Combine(root, "broken.examanswer");
        File.WriteAllText(invalid, "damaged");
        var refreshedFolder = Path.Combine(work, "readable-answers-rescanned");
        exportFolders.Enqueue(refreshedFolder);
        BeginCellEdit(grid, 0, 3).Text = "刷新期间的Comment";
        Click(pages.SelectedTab, "Export readable reports...");
        Require(attempts.Items.Count == 3 && attempts.SelectedItem.ToString().Contains(secondAttemptId) &&
            GradeCell(grid, 2) == "" && GradeCell(grid, 3) == "刷新期间的Comment" &&
            Directory.GetFiles(refreshedFolder, "*.md").Length == 3 &&
            Value<Label>(window, "status").Text.Contains("Exported: 3 readable report(s); import messages: 4") &&
            Value<TextBox>(window, "gradingMessages").Text.Contains("broken.examanswer"),
            "unchanged paths are rescanned and actual counts, anomalies, active student and pending edits are preserved");
        File.Delete(lateSession.AnswerPath);
        File.Delete(invalid);
        Click(pages.SelectedTab, "Import submissions");
        firstIndex = attempts.FindString("20260001");
        secondIndex = attempts.FindString("20260002");
        Require(attempts.Items.Count == 2 && attempts.SelectedIndex == secondIndex, "rescan removes vanished files and retains the selected student");
        EditCell(grid, 0, 3, "第二份Comment");
        BeginCellEdit(grid, 0, 2).Text = "99";
        Click(pages.SelectedTab, secondIndex == 0 ? "Next" : "Previous");
        Require(attempts.SelectedIndex == secondIndex && grid.Rows[0].ErrorText.Length > 0 &&
            Value<TextBox>(window, "gradingAnswer").Text.Contains("另一考生的Submission"),
            "an out-of-range active score prevents switching and remains available for correction");
        BeginCellEdit(grid, 0, 2).Text = "1";
        attempts.SelectedIndex = firstIndex;
        Require(attempts.SelectedIndex == firstIndex && GradeCell(grid, 2) == 2.5m.ToString() &&
            GradeCell(grid, 3) == "命令和结果对应", "dropdown restores the first student's score and the previously active comment");
        Click(pages.SelectedTab, firstIndex == 0 ? "Next" : "Previous");
        Require(attempts.SelectedIndex == secondIndex && GradeCell(grid, 2) == "1" && GradeCell(grid, 3) == "第二份Comment",
            "navigation restores the second student's corrected score and comment");
        var scorePath = Path.Combine(work, "ui.grades.json");
        gradePaths.Enqueue(scorePath);
        Click(pages.SelectedTab, "Save grades...");
        var grades = Teacher.LoadGrades(scorePath);
        var firstGrade = grades[firstAttemptId + "/q/a"];
        var secondGrade = grades[secondAttemptId + "/q/a"];
        Require(grades.Count == 2 && firstGrade.Score == 2.5m && firstGrade.Comment == "命令和结果对应" &&
            secondGrade.Score == 1 && secondGrade.Comment == "第二份Comment", "saved scores and comments are tied to their own answer IDs");
        ExerciseGradeMerge(work, root, scorePath, firstAttemptId, secondAttemptId);

        var anotherDirectory = Path.Combine(work, "new-answer-directory");
        Directory.CreateDirectory(anotherDirectory);
        File.Copy(Path.Combine(root, "teacher.key"), Path.Combine(anotherDirectory, "teacher.key"));
        File.Copy(secondSession.AnswerPath, Path.Combine(anotherDirectory, Path.GetFileName(secondSession.AnswerPath)));
        directoryInput.Text = anotherDirectory;
        var revisedExport = Path.Combine(work, "new-answer-export");
        exportFolders.Enqueue(revisedExport);
        Click(pages.SelectedTab, "Export readable reports...");
        Require(keyInput.Text == Path.Combine(anotherDirectory, "teacher.key") && attempts.Items.Count == 1 &&
            File.ReadAllText(Directory.GetFiles(revisedExport, "*.md").Single()).Contains("另一考生的Submission"),
            "changing the answer directory switches to its adjacent key and exports only its answers");

        keyInput.Clear();
        directoryInput.Clear();
        importFolders.Enqueue(null);
        var canceledExport = Path.Combine(work, "canceled-export");
        exportFolders.Enqueue(canceledExport);
        Click(pages.SelectedTab, "Export readable reports...");
        Require(exportFolders.Count == 1 && !Directory.Exists(canceledExport),
            "canceling the import directory never reaches export for a previous answer");

        var keylessDirectory = Path.Combine(work, "answer-directory-without-key");
        Directory.CreateDirectory(keylessDirectory);
        File.Copy(secondSession.AnswerPath, Path.Combine(keylessDirectory, Path.GetFileName(secondSession.AnswerPath)));
        directoryInput.Text = keylessDirectory;
        importKeys.Enqueue(null);
        Click(pages.SelectedTab, "Export readable reports...");
        Require(importKeys.Count == 0 && exportFolders.Count == 1 && !Directory.Exists(canceledExport),
            "a missing adjacent key opens the key picker and canceling never exports previous answers");

        importKeys.Enqueue(Path.Combine(root, "teacher.key"));
        Click(pages.SelectedTab, "Export readable reports...");
        Require(importKeys.Count == 0 && exportFolders.Count == 0 && Directory.GetFiles(canceledExport, "*.md").Length == 1,
            "an explicitly selected key decrypts the newly chosen directory");

        var wrongKey = Path.Combine(work, "bad.key");
        File.WriteAllText(wrongKey, "invalid key data");
        keyInput.Text = wrongKey;
        var failedExport = Path.Combine(work, "failed-export");
        exportFolders.Enqueue(failedExport);
        Click(pages.SelectedTab, "Export readable reports...");
        Require(exportFolders.Count == 1 && !Directory.Exists(failedExport) && attempts.Items.Count == 0,
            "changing only the key revalidates answers and a failed read never exports cached answers");
        exportFolders.Dequeue();

        paper.Questions[0].Id = "another-question";
        Teacher.AtomicText(Path.Combine(root, "teacher-source.json"), Json.Dump(paper));
        directoryInput.Text = root;
        keyInput.Text = Path.Combine(root, "teacher.key");
        Click(pages.SelectedTab, "Import submissions");
        Require(attempts.Items.Count == 2 && !notes.Enabled && !notes.Checked,
            "a rubric with a mismatched question ID does not enable private notes export");
    }

    private static void ExerciseGradeMerge(string work, string root, string scorePath, string first, string second)
    {
        var sharedPath = Path.Combine(work, "shared.grades.json");
        var alternate = Path.Combine(work, "alternate.grades.json");
        Teacher.SaveGradesCopy(sharedPath, scorePath);
        using (var writer = new TeacherWindow(work, selectGradePath: () => alternate))
        {
            MoveOffscreen(writer);
            writer.Show();
            Application.DoEvents();
            var page = Value<TabControl>(writer, "pages");
            page.SelectedIndex = 5;
            Value<TextBox>(writer, "gradingDirectory").Text = root;
            Click(page.SelectedTab, "Import submissions");
            Invoke(writer, "ShowSavedGrades", sharedPath);
            var attempts = Value<ComboBox>(writer, "gradingAttempts");
            attempts.SelectedIndex = attempts.FindString("20260002");
            var grid = Value<DataGridView>(writer, "gradingParts");
            EditCell(grid, 0, 2, "0");
            var remote = new Request { Directory = root, Grades = sharedPath, Attempt = first, Question = "q", Part = "b", Comment = "命令行Comment" };
            TeacherWorkflowCli.Run("grade", remote);
            Click(page.SelectedTab, "Save grades...");
            var merged = Teacher.OpenGrades(sharedPath);
            Require(merged[second + "/q/a"].Score == 0 && merged[first + "/q/b"].Score == null &&
                merged[first + "/q/b"].Comment == "命令行Comment", "GUI save merges a separate CLI edit");

            EditCell(grid, 0, 2, "2");
            EditCell(grid, 1, 3, "只写Comment");
            remote.Attempt = second;
            remote.Part = "a";
            remote.Score = 1;
            TeacherWorkflowCli.Run("grade", remote);
            var beforeConflict = File.ReadAllText(sharedPath);
            bool conflicted = false;
            try { Invoke(writer, "SaveGrades", false); }
            catch (TargetInvocationException error)
            {
                if (!(error.InnerException is IOException)) throw;
                conflicted = error.InnerException.Message.Contains(second + "/q/a");
            }
            Require(conflicted && File.ReadAllText(sharedPath) == beforeConflict && GradeCell(grid, 2) == "2",
                "a same-part conflict preserves the entire disk file and unsaved GUI edits");
            Click(page.SelectedTab, "Save grades as...");
            var savedAs = Teacher.OpenGrades(alternate);
            Require(savedAs[second + "/q/a"].Score == 2 && savedAs[second + "/q/b"].Score == null &&
                savedAs[second + "/q/b"].Comment == "只写Comment" && File.ReadAllText(sharedPath) == beforeConflict,
                "Save As preserves the unsaved edit and comment in a new file");
        }

        var failedExport = Path.Combine(work, "failed-grade-export");
        Directory.CreateDirectory(failedExport);
        File.WriteAllText(Path.Combine(failedExport, "keep.txt"), "unrelated");
        var answers = Teacher.Import(root, Path.Combine(root, "teacher.key")).Answers;
        answers[1].Events = null;
        bool failed = false;
        try { Teacher.Export(answers, failedExport, Teacher.OpenGrades(scorePath)); }
        catch (ArgumentNullException) { failed = true; }
        Require(failed && Directory.GetFileSystemEntries(failedExport).Select(Path.GetFileName).SequenceEqual(new[] { "keep.txt" }) &&
            File.ReadAllText(Path.Combine(failedExport, "keep.txt")) == "unrelated",
            "an error after the first report removes this run's partial results and preserves unrelated files");
    }

    private static Exam Fixture()
    {
        var paper = new Exam { Id = "teacher-smoke", Title = "教师端样卷", Minutes = 3, NetworkTime = false, ShowPoints = true };
        paper.Fields.Add(new Field { Id = "id", Label = "Student ID", Required = true, Filename = true, Report = true });
        var question = new Question { Id = "q", Prompt = "查看当前Directory，并把指定内容Save至 file.", Notes = "独立的教师阅卷参考" };
        question.Parts.Add(new Part { Id = "a", Prompt = "记录终端命令并说明结果。", Points = 3 });
        question.Parts.Add(new Part { Id = "b", Prompt = "另述一条检查命令。", Points = 4 });
        paper.Questions.Add(question);
        return paper;
    }

    private static void ExerciseTemporaryStudent(TeacherWindow window, string work)
    {
        var preview = ManagedPreview.Start(Fixture(), Password);
        var customWork = Path.Combine(work, "another");
        var other = ManagedPreview.Start(Fixture(), Password, customWork);
        var session = Secure.Open(preview.Package, Password, new Dictionary<string, string> { { "id", "temporary-ui" } }, preview.Work, true);
        try
        {
            Runtime.Command(session, "a", "echo draft > trial.txt");
            Runtime.WriteText(session, "a", "试考作答");
            Secure.Submit(session, false);
        }
        finally { Secure.Close(session); }

        OpenTemporaryManager(window, preview);
        var pages = Value<TabControl>(window, "pages");
        Require(pages.SelectedTab.Text == "Grading - preview" && Value<string>(window, "gradesPath") == preview.Grades,
            "temporary import selects the normal grader with dedicated score progress");
        Require(Value<TextBox>(window, "gradingAnswer").Text.Contains("试考作答") &&
            Value<TextBox>(window, "gradingEvidence").Text.Contains("echo draft") &&
            Value<TextBox>(window, "gradingNotes").Text == "独立的教师阅卷参考", "temporary import displays answers, evidence and private teacher notes");
        var grid = Value<DataGridView>(window, "gradingParts");
        EditCell(grid, 0, 2, "1");
        Click(pages.SelectedTab, "Save grades...");
        Require(Teacher.LoadGrades(preview.Grades).Values.Single().Score == 1, "temporary scores are saved inside the preview");
        TeacherWorkflowCli.Run("grade", new Request { Directory = preview.Work, Key = preview.TeacherKey,
            Grades = preview.Grades, Attempt = session.Data.Attempt, Question = "q", Part = "b", Comment = "临时Comment" });
        EditCell(grid, 0, 2, "2");
        Click(pages.SelectedTab, "Save grades...");
        var previewGrades = Teacher.OpenGrades(preview.Grades);
        Require(previewGrades[session.Data.Attempt + "/q/a"].Score == 2 &&
            previewGrades[session.Data.Attempt + "/q/b"].Comment == "临时Comment",
            "preview grading merges changes from both entry points");
        Value<CheckBox>(window, "reviewNotes").Checked = true;
        Click(pages.SelectedTab, "Export readable reports...");
        var report = Directory.GetFiles(Path.Combine(preview.Directory, "reports", "readable"), "*.md").Single();
        Require(File.ReadAllText(report).Contains("独立的教师阅卷参考"), "temporary readable reports remain in the managed preview");

        var formalDirectory = Path.Combine(work, "grading");
        Value<TextBox>(window, "gradingDirectory").Text = formalDirectory;
        Click(pages.SelectedTab, "Import submissions");
        Require(pages.SelectedTab.Text == "Grading" && Value<string>(window, "gradesPath") == Path.Combine(work, "ui.grades.json") &&
            Value<Dictionary<string, Grade>>(window, "grades").Count == 2,
            "manual import restores formal grading progress and paths");

        using (var reopened = new TeacherWindow(work, confirmPreviewCleanup: (message, title) => true))
        {
            MoveOffscreen(reopened);
            reopened.Show();
            Application.DoEvents();
            OpenTemporaryManager(reopened, preview);
            Require(GradeCell(Value<DataGridView>(reopened, "gradingParts"), 2) == "2", "saved temporary score and attempt reopen in a new teacher window");
            var neighbor = ManagedPreview.Start(Fixture(), Password);
            Click(reopened, "Student preview...");
            var manager = Value<Form>(reopened, "previewManager");
            MoveOffscreen(manager);
            manager.Size = manager.MinimumSize;
            Application.DoEvents();
            foreach (var button in Controls<Button>(manager).Where(button => button.Text.StartsWith("Remove", StringComparison.Ordinal)))
                RequireUnclipped(button, manager);
            var choices = Controls<ComboBox>(manager).Single();
            Require(choices.Items.Count == 2, "both temporary student instances appear in the same workspace");
            choices.SelectedIndex = choices.Items.Cast<PreviewLocation>().ToList().FindIndex(item => item.Id == preview.Id);
            Click(manager, "Remove selected preview...");
            Require(!Directory.Exists(preview.Directory) && File.Exists(neighbor.Student) && File.Exists(neighbor.TeacherKey) &&
                choices.Items.Cast<PreviewLocation>().Single().Id == neighbor.Id, "selected cleanup removes its instance and retains the other instance in the workspace");
            Require(Value<TabControl>(reopened, "pages").SelectedTab.Text == "Grading" &&
                Value<ComboBox>(reopened, "gradingAttempts").Items.Count == 0, "cleanup clears deleted preview evidence from the grader");
            Click(manager, "Clear workspace...");
            Require(!Directory.Exists(neighbor.Directory) && Directory.Exists(other.Directory) &&
                Directory.Exists(formalDirectory) && File.Exists(Path.Combine(work, "ui.grades.json")),
                "bulk cleanup removes managed files and keeps unrelated workspaces and formal grading");
        }

        var launches = new List<PreviewLocation>();
        using (var author = new TeacherWindow(work, launchPreview: launches.Add))
        {
            MoveOffscreen(author);
            author.Show();
            Application.DoEvents();
            var selectedDraft = Fixture();
            Invoke(author, "SetDraft", selectedDraft, null, true);
            Click(author, "Student preview...");
            var manager = Value<Form>(author, "previewManager");
            MoveOffscreen(manager);
            Click(manager, "Create and open from draft");
            var created = launches.Single();
            Require(File.Exists(created.Student) && File.Exists(created.StudentCli) && File.Exists(created.Package) &&
                Json.Load<Exam>(created.TeacherSource).Title == selectedDraft.Title, "creation exports the current draft with real student executables");
            var secret = Controls<TextBox>(manager).Single(x => x.AccessibleName == "Preview password");
            var generated = secret.Text;
            Require(generated.Length >= 10, "creation displays its generated opening password");
            Click(manager, "Reopen student app");
            Require(launches.Count == 2 && launches[1].Id == created.Id, "reopen requests the existing student executable and workspace");
            Click(manager, "Import and grade test submissions");
            Require(Value<ComboBox>(author, "gradingAttempts").Items.Count == 0, "import before submission shows an empty preview grader");
        }
    }

    private static void OpenTemporaryManager(TeacherWindow window, PreviewLocation preview)
    {
        Click(window, "Student preview...");
        var manager = Value<Form>(window, "previewManager");
        MoveOffscreen(manager);
        var choices = Controls<ComboBox>(manager).Single();
        Require(choices.Items.Cast<PreviewLocation>().Single().Id == preview.Id && choices.Text == preview.Id,
            "teacher manager lists previews created through the shared service");
        var details = Controls<TextBox>(manager).Single(x => x.AccessibleName == "Preview files and paths").Text;
        Require(details.Contains(preview.Student) && details.Contains(preview.StudentCli) && details.Contains(preview.TeacherKey),
            "manager publishes real student and private key paths");
        Click(manager, "Show password");
        Require(Controls<TextBox>(manager).Single(x => x.AccessibleName == "Preview password").Text == Password,
            "manager retrieves the managed opening password");
        Click(manager, "Import and grade test submissions");
        Require(Value<Form>(window, "previewManager") == null, "manager closes to expose the selected grading page");
    }

    private static void RunModal(Form owner, string title, Action open, Action<Form> action)
    {
        Exception failure = null;
        bool visited = false;
        using (var timer = new Timer { Interval = 25 })
        {
            timer.Tick += delegate
            {
                var dialog = Application.OpenForms.Cast<Form>().FirstOrDefault(x => x != owner && x.Text.StartsWith(title, StringComparison.Ordinal));
                if (dialog == null) return;
                timer.Stop();
                visited = true;
                MoveOffscreen(dialog);
                try { action(dialog); }
                catch (Exception error) { failure = error; dialog.Close(); }
            };
            timer.Start();
            open();
        }
        if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
        Require(visited, "modal opened: " + title);
    }

    private static void MoveOffscreen(Form form)
    {
        form.Opacity = 0;
        form.ShowInTaskbar = false;
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-20000, -20000);
    }

    private static string GradeCell(DataGridView grid, int column)
    {
        return Convert.ToString(grid.Rows[0].Cells[column].Value);
    }

    private static TextBox BeginCellEdit(DataGridView grid, int row, int column)
    {
        grid.CurrentCell = grid.Rows[row].Cells[column];
        Require(grid.IsCurrentCellInEditMode || grid.BeginEdit(true), "cell enters edit mode");
        var input = grid.EditingControl as TextBox;
        Require(input != null, "expected a text edit surface");
        return input;
    }

    private static void EditCell(DataGridView grid, int row, int column, string value)
    {
        BeginCellEdit(grid, row, column).Text = value;
        Require(grid.EndEdit(), "value is accepted by the grid");
    }

    private static void ExercisePointCultures(DataGridView grid, Func<decimal> readValue, decimal fraction, Func<bool> commit)
    {
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            foreach (string name in new[] { "zh-CN", "zh-TW", "zh-HK", "en-US", "en-GB", "en-CA", "en-BE" })
            {
                var culture = CultureInfo.GetCultureInfo(name);
                System.Threading.Thread.CurrentThread.CurrentCulture = culture;
                EditCell(grid, 0, 2, fraction.ToString(culture));
                Require(readValue() == fraction, "local decimal separator preserves the fractional value");
                BeginCellEdit(grid, 0, 2).Text = fraction.ToString(CultureInfo.InvariantCulture)
                    .Replace(".", culture.NumberFormat.NumberGroupSeparator);
                Require(!commit() && readValue() == fraction, "a thousands separator cannot change the score or maximum");
                grid.CancelEdit();
            }
        }
        finally { System.Threading.Thread.CurrentThread.CurrentCulture = previousCulture; }
    }

    private static IEnumerable<T> Controls<T>(Control owner) where T : Control
    {
        foreach (Control control in owner.Controls)
        {
            var found = control as T;
            if (found != null) yield return found;
            foreach (var child in Controls<T>(control)) yield return child;
        }
    }

    private static void Click(Control owner, string label)
    {
        Controls<Button>(owner).Single(x => x.Text == label && x.Visible).PerformClick();
        Application.DoEvents();
    }

    private static T Value<T>(object owner, string name)
    {
        return (T)FindField(owner, name).GetValue(owner);
    }

    private static void Assign(object owner, string name, object value)
    {
        FindField(owner, name).SetValue(owner, value);
    }

    private static FieldInfo FindField(object owner, string name)
    {
        return owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
    }

    private static object Invoke(object owner, string name, params object[] arguments)
    {
        return owner.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(owner, arguments);
    }

    private static void Require(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException(detail);
    }
}
