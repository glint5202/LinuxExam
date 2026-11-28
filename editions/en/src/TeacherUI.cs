using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace LinuxExam
{
    public static class TeacherUI
    {
        public static void Start(string baseDir)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new TeacherWindow(baseDir));
        }
    }

    internal sealed partial class TeacherWindow : Form
    {
        private static readonly Color Ink = Color.FromArgb(20, 43, 52);
        private static readonly Color Accent = Color.FromArgb(12, 104, 96);
        private static readonly Color Paper = Color.FromArgb(243, 247, 247);
        private readonly string baseDir;
        private readonly Func<string> selectReviewFolder;
        private readonly Func<string> selectGradingDirectory;
        private readonly Func<string> selectGradingKey;
        private readonly Func<string> selectGradePath;
        private readonly Action<PreviewLocation> launchPreview;
        private readonly Func<string, string, bool> confirmPreviewCleanup;
        private readonly TabControl pages = new TabControl();
        private readonly Label status = new Label();
        private readonly Label documentName = new Label();
        private Form previewManager;
        private string previewWork;
        private readonly TextBox examId = TextField();
        private readonly TextBox examTitle = TextField();
        private readonly TextBox examEmail = TextField();
        private readonly TextBox examPreExamInstructions = TextField(true);
        private readonly TextBox examInstructions = TextField(true);
        private readonly CheckBox examNetworkTime = new CheckBox { Text = "Prefer network time", AutoSize = true, Dock = DockStyle.Fill };
        private readonly CheckBox examShowPoints = new CheckBox { Text = "Show points to students", AutoSize = true, Dock = DockStyle.Fill };
        private readonly NumericUpDown examMinutes = new NumericUpDown { Dock = DockStyle.Left, Minimum = 1, Maximum = 10080, Width = 115 };
        private readonly DataGridView identityFields = Grid();
        private readonly ListBox questions = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
        private readonly ListBox templates = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
        private readonly TextBox raw = TextField(true);
        private readonly TextBox questionId = TextField();
        private readonly TextBox questionPrompt = TextField(true);
        private readonly TextBox questionNotes = TextField(true);
        private readonly CheckBox bonus = new CheckBox { Text = "Bonus question", AutoSize = true, Dock = DockStyle.Fill };
        private readonly DataGridView parts = Grid();
        private readonly TextBox publicationFolder = TextField();
        private readonly TextBox publicationPassword = TextField();
        private readonly TextBox publicationResult = TextField(true, true);
        private readonly TextBox gradingDirectory = TextField();
        private readonly TextBox gradingKey = TextField();
        private readonly ComboBox gradingAttempts = new ComboBox
        {
            Anchor = AnchorStyles.Left | AnchorStyles.Right, DropDownStyle = ComboBoxStyle.DropDownList,
            AccessibleName = "Select submission", CausesValidation = false
        };
        private readonly Label gradingAttemptPosition = new Label
        {
            AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 3, 10, 3)
        };
        private Button gradingPreviousAttempt;
        private Button gradingNextAttempt;
        private int gradingAttemptIndex = -1;
        private readonly CheckBox reviewNotes = new CheckBox
        {
            Text = "Include marking notes", AccessibleDescription = "Include notes from the teacher's exam copy in readable reports",
            AutoSize = true, Anchor = AnchorStyles.Left, Enabled = false, CausesValidation = false,
            Margin = new Padding(2, 3, 12, 3)
        };
        private readonly DataGridView gradingParts = Grid();
        private readonly TextBox gradingEvidence = TextField(true, true);
        private readonly TextBox gradingTimeline = TextField(true, true);
        private readonly TextBox gradingAnswer = TextField(true, true);
        private readonly TextBox gradingFiles = TextField(true, true);
        private readonly TextBox gradingNotes = TextField(true, true);
        private readonly TextBox gradingMessages = TextField(true, true);
        private ImportResult imported = new ImportResult();
        private Dictionary<string, Grade> grades = new Dictionary<string, Grade>();
        private string gradesPath;
        private Dictionary<string, Grade> gradeBaseline = new Dictionary<string, Grade>();
        private Exam gradingDraft;
        private bool gradingDraftIsManual;
        private bool renderingGrades;
        private bool gradingKeyIsAutomatic;
        private string importedDirectory;
        private string importedKey;
        private PreviewLocation gradingPreview;
        private string gradingPreviewWork;
        private Dictionary<string, Grade> formalGrades;
        private string formalGradesPath;
        private Dictionary<string, Grade> formalGradeBaseline;
        private Control questionDetail;
        private TabPage rawPage;
        private TabPage publishingPage;
        private TabPage gradingPage;
        private BindingList<Field> fieldList;
        private BindingList<Part> partList;
        private Question currentQuestion;
        private Exam draft;
        private string draftPath;
        private string baseline;
        private bool loading;
        private bool rawPending;

        public TeacherWindow(string baseDir, Func<string> selectReviewFolder = null,
            Func<string> selectGradingDirectory = null, Func<string> selectGradingKey = null,
            Action<PreviewLocation> launchPreview = null, Func<string, string, bool> confirmPreviewCleanup = null,
            Func<string> selectGradePath = null)
        {
            this.baseDir = Path.GetFullPath(baseDir);
            this.selectReviewFolder = selectReviewFolder ?? (() => ChooseFolder("Select an export folder for readable Markdown reports. These reports contain all registered student information."));
            this.selectGradingDirectory = selectGradingDirectory ?? (() => ChooseFolder("Select the folder containing submitted attachments", gradingDirectory.Text));
            this.selectGradingKey = selectGradingKey ?? ChooseGradingKeyFile;
            this.selectGradePath = selectGradePath ?? ChooseScorePath;
            this.launchPreview = launchPreview ?? ManagedPreview.Launch;
            this.confirmPreviewCleanup = confirmPreviewCleanup ?? ((message, title) => MessageBox.Show(previewManager, message, title,
                MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK);
            Text = "LinuxExam Teacher Workbench";
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(870, 620);
            Size = new Size(1190, 800);
            AutoScaleMode = AutoScaleMode.Dpi;
            Font = new Font("Microsoft YaHei UI", 10F);
            BackColor = Paper;
            ForeColor = Ink;

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 80));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 51));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 29));
            Controls.Add(root);

            var banner = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(17, 7, 17, 7),
                BackColor = Ink, ForeColor = Color.White, ColumnCount = 1, RowCount = 2
            };
            banner.RowStyles.Add(new RowStyle(SizeType.Percent, 62));
            banner.RowStyles.Add(new RowStyle(SizeType.Percent, 38));
            var name = new Label
            {
                Dock = DockStyle.Fill, Text = "LinuxExam  /  Teacher Workbench", TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font(Font.FontFamily, 17F, FontStyle.Bold), ForeColor = Color.White
            };
            documentName.Dock = DockStyle.Fill;
            documentName.TextAlign = ContentAlignment.MiddleLeft;
            documentName.ForeColor = Color.FromArgb(196, 225, 221);
            documentName.AutoEllipsis = true;
            banner.Controls.Add(name, 0, 0);
            banner.Controls.Add(documentName, 0, 1);
            root.Controls.Add(banner, 0, 0);
            root.Controls.Add(BuildDocumentBar(), 0, 1);

            pages.Dock = DockStyle.Fill;
            pages.Margin = new Padding(12, 0, 12, 3);
            root.Controls.Add(pages, 0, 2);
            status.Dock = DockStyle.Fill;
            status.TextAlign = ContentAlignment.MiddleLeft;
            status.Padding = new Padding(13, 0, 8, 0);
            status.AutoEllipsis = true;
            root.Controls.Add(status, 0, 3);

            AddPage("Exam details", BuildSettings());
            AddPage("Questions and environments", BuildQuestions());
            AddPage("Software templates", BuildTemplates());
            AddPage("Advanced JSON", BuildRaw());
            rawPage = pages.TabPages[pages.TabPages.Count - 1];
            AddPage("Publish", BuildPublishing());
            publishingPage = pages.TabPages[pages.TabPages.Count - 1];
            AddPage("Grading", BuildGrading());
            gradingPage = pages.TabPages[pages.TabPages.Count - 1];
            pages.Selecting += delegate(object sender, TabControlCancelEventArgs args)
            {
                if (rawPending && args.TabPage != rawPage)
                {
                    args.Cancel = true;
                    status.Text = "Apply the JSON or reload it from the current form first.";
                }
                else if (args.TabPage == rawPage && !rawPending)
                {
                    try { CommitGrids(); ReloadRaw(); }
                    catch (Exception ex) { args.Cancel = true; status.Text = ex.Message; }
                }
            };
            FormClosing += delegate(object sender, FormClosingEventArgs args)
            {
                try { args.Cancel = !CanReplaceDraft() || !CanReplaceGrades() || !CanCloseFormalGrading(); }
                catch (Exception ex)
                {
                    args.Cancel = true;
                    MessageBox.Show(this, ex.Message, "Cannot save changes", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            };
            SetDraft(Teacher.NewDraft(), null);
        }

        private Control BuildDocumentBar()
        {
            var bar = Bar();
            bar.Controls.Add(ActionButton("New", delegate { if (CanReplaceDraft()) SetDraft(Teacher.NewDraft(), null); }));
            bar.Controls.Add(ActionButton("Load demo", delegate { if (CanReplaceDraft()) SetDraft(Teacher.Demo(baseDir), null); }));
            bar.Controls.Add(ActionButton("Open draft...", OpenDraft));
            bar.Controls.Add(ActionButton("Save", delegate { SaveDraft(false); }, true));
            bar.Controls.Add(ActionButton("Student preview...", ShowPreviews));
            bar.Controls.Add(ActionButton("Publish student ZIP...", PublishExam, true));
            var more = new ContextMenuStrip();
            more.Items.Add("Save as...", null, delegate { Perform(delegate { SaveDraft(true); }); });
            more.Items.Add("Duplicate exam", null, delegate { Perform(DuplicateDraft); });
            bar.Controls.Add(MenuButton("More", more));
            return bar;
        }

        private Button MenuButton(string label, ContextMenuStrip menu)
        {
            Button button = null;
            button = ActionButton(label + " ▾", delegate { menu.Show(button, new Point(0, button.Height)); });
            button.Disposed += delegate { menu.Dispose(); };
            return button;
        }

        private Control BuildSettings()
        {
            var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
            var panel = Stack();
            panel.Dock = DockStyle.Top;
            panel.AutoSize = true;
            panel.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            scroll.Controls.Add(panel);

            var fields = Fields();
            fields.AutoScroll = false;
            AddField(fields, "Exam ID", examId);
            AddField(fields, "Exam title", examTitle);
            AddField(fields, "Duration (minutes)", examMinutes);
            AddField(fields, "Submission email", examEmail);
            AddField(fields, "Clock check", examNetworkTime);
            AddField(fields, "Show points", examShowPoints);
            AddField(fields, "Virtual Linux environment", BuildGlobalLinuxSettings(), 47);
            AddField(fields, "Before you start", examPreExamInstructions, 100);
            AddField(fields, "Exam instructions", examInstructions, 100);
            AddRow(panel, fields, 487);
            AddRow(panel, Caption("Student registration fields"), 32);
            var match = CheckColumn("Match duplicates", "Match");
            match.AutoSizeMode = DataGridViewAutoSizeColumnMode.ColumnHeader;
            match.ToolTipText = "Flags submissions when all checked fields are filled in and match for the same exam. Both submissions are retained.";
            var report = CheckColumn("Score report", "Report");
            report.ToolTipText = "Include this field in the exported score report.";
            identityFields.Columns.AddRange(Column("ID", "Id"), Column("Display label", "Label", 155),
                CheckColumn("Required", "Required"), CheckColumn("Filename", "Filename"),
                match, report);
            identityFields.AllowUserToAddRows = false;
            ConfigureEditGrid(identityFields);
            var fieldActions = Bar();
            fieldActions.Controls.Add(ActionButton("Add field", AddIdentityField));
            var deleteField = ActionButton("Remove selected field", DeleteIdentityField);
            deleteField.CausesValidation = false;
            deleteField.Enabled = false;
            identityFields.CurrentCellChanged += delegate { deleteField.Enabled = identityFields.CurrentRow != null; };
            fieldActions.Controls.Add(deleteField);
            AddRow(panel, fieldActions, 43);
            AddRow(panel, identityFields, 175);
            examId.TextChanged += delegate { if (!loading) { draft.Id = examId.Text; UpdateDocumentName(); } };
            examTitle.TextChanged += delegate { if (!loading) { draft.Title = examTitle.Text; UpdateDocumentName(); } };
            examMinutes.ValueChanged += delegate { if (!loading) draft.Minutes = (int)examMinutes.Value; };
            examEmail.TextChanged += delegate { if (!loading) draft.Email = examEmail.Text; };
            examNetworkTime.CheckedChanged += delegate { if (!loading) draft.NetworkTime = examNetworkTime.Checked; };
            examShowPoints.CheckedChanged += delegate { if (!loading) draft.ShowPoints = examShowPoints.Checked; };
            examPreExamInstructions.TextChanged += delegate { if (!loading) draft.PreExamInstructions = examPreExamInstructions.Text; };
            examInstructions.TextChanged += delegate { if (!loading) draft.Instructions = examInstructions.Text; };
            return scroll;
        }

        private void AddIdentityField()
        {
            if (!identityFields.EndEdit()) return;
            fieldList.Add(new Field());
            identityFields.CurrentCell = identityFields.Rows[fieldList.Count - 1].Cells[0];
            identityFields.Focus();
            identityFields.BeginEdit(true);
        }

        private void DeleteIdentityField()
        {
            var row = identityFields.CurrentRow;
            var selected = row == null ? null : row.DataBoundItem as Field;
            if (selected == null) return;
            identityFields.CancelEdit();
            fieldList.Remove(selected);
        }

        private Control BuildQuestions()
        {
            var split = TwoPanes(337);
            var left = Stack();
            var bar = Bar();
            bar.Controls.Add(ActionButton("Add", AddQuestion));
            bar.Controls.Add(ActionButton("Duplicate", CopyQuestion));
            bar.Controls.Add(ActionButton("Delete", DeleteQuestion));
            AddRow(left, bar, 45);
            AddRow(left, questions, 100, true);
            var order = Bar();
            order.Controls.Add(ActionButton("Move up", delegate { MoveQuestion(-1); }));
            order.Controls.Add(ActionButton("Move down", delegate { MoveQuestion(1); }));
            AddRow(left, order, 45);
            split.Panel1.Controls.Add(left);
            var detail = Stack();
            var fields = Fields();
            AddField(fields, "Question ID", questionId);
            AddField(fields, "Question type", bonus, 31);
            AddField(fields, "Student prompt", questionPrompt, 87);
            AddField(fields, "Private marking notes", questionNotes, 73);
            AddRow(detail, fields, 240);
            AddRow(detail, Caption("Parts and points"), 28);
            parts.Columns.AddRange(Column("ID", "Id", 65), Column("Prompt", "Prompt", 220), Column("Points", "Points", 55));
            parts.Columns[1].DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            parts.RowTemplate.Height = 35;
            ConfigureEditGrid(parts);
            parts.CellValidating += ValidatePartPoints;
            parts.CellParsing += ParsePartPoints;
            AddRow(detail, parts, 100, true);
            var scenes = Bar();
            scenes.Controls.Add(ActionButton("Edit selected part...", EditSelectedPart));
            scenes.Controls.Add(ActionButton("Edit initial environment...", EditCurrentScene, true));
            scenes.Controls.Add(ActionButton("Try this question...", TestQuestion));
            AddRow(detail, scenes, 45);
            questionDetail = detail;
            split.Panel2.Controls.Add(detail);
            questions.SelectedIndexChanged += delegate { if (!loading) SelectQuestion(); };
            questionId.TextChanged += delegate { if (!loading && currentQuestion != null) RenameQuestion(currentQuestion, questionId.Text); };
            questionId.Validated += delegate { RefreshSelectedQuestionLabel(); };
            questionPrompt.TextChanged += delegate { if (!loading && currentQuestion != null) currentQuestion.Prompt = questionPrompt.Text; };
            questionNotes.TextChanged += delegate { if (!loading && currentQuestion != null) currentQuestion.Notes = questionNotes.Text; };
            bonus.CheckedChanged += delegate
            {
                if (loading || currentQuestion == null) return;
                currentQuestion.Bonus = bonus.Checked;
                RefreshSelectedQuestionLabel();
            };
            return split;
        }

        private Control BuildTemplates()
        {
            var panel = Stack();
            var bar = Bar();
            bar.Controls.Add(ActionButton("Quick command...", QuickAddTemplate, true));
            bar.Controls.Add(ActionButton("Add...", NewTemplate));
            bar.Controls.Add(ActionButton("Edit...", ChangeTemplate));
            bar.Controls.Add(ActionButton("Duplicate...", DuplicateTemplate));
            bar.Controls.Add(ActionButton("Delete", DeleteTemplate));
            bar.Controls.Add(ActionButton("Try...", TestTemplate));
            var transfer = new ContextMenuStrip();
            transfer.Items.Add("Import JSON...", null, delegate { Perform(ImportTemplate); });
            transfer.Items.Add("Export JSON...", null, delegate { Perform(ExportTemplate); });
            bar.Controls.Add(MenuButton("Template file", transfer));
            AddRow(panel, bar, 46);
            AddRow(panel, templates, 100, true);
            templates.DoubleClick += delegate { if (templates.SelectedIndex >= 0) Perform(ChangeTemplate); };
            return panel;
        }

        private Control BuildRaw()
        {
            var panel = Stack();
            var bar = Bar();
            bar.Controls.Add(ActionButton("Apply JSON", ApplyRaw, true));
            bar.Controls.Add(ActionButton("Reload from form", ReloadRaw));
            AddRow(panel, bar, 46);
            raw.Font = new Font("Consolas", 10F);
            raw.AcceptsTab = true;
            raw.MaxLength = 33554432;
            AddRow(panel, raw, 100, true);
            raw.TextChanged += delegate { if (!loading) rawPending = true; };
            return panel;
        }

        private static DataGridViewCheckBoxColumn CheckColumn(string heading, string property)
        {
            return new DataGridViewCheckBoxColumn { HeaderText = heading, DataPropertyName = property, FillWeight = 70 };
        }

        private void ConfigureEditGrid(DataGridView grid)
        {
            grid.CurrentCellDirtyStateChanged += delegate
            {
                if (grid.CurrentCell is DataGridViewCheckBoxCell && grid.IsCurrentCellDirty)
                    grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            grid.DataError += delegate(object sender, DataGridViewDataErrorEventArgs args)
            {
                args.ThrowException = false;
                status.Text = "Check the current cell value.";
            };
        }

        private void SetDraft(Exam value, string path, bool saved = true)
        {
            Teacher.CheckEditableDraft(value);
            draft = value;
            LoadMachineOverrides();
            draftPath = path;
            if (saved) baseline = Json.Dump(value);
            loading = true;
            try
            {
                examId.Text = draft.Id ?? "";
                examTitle.Text = draft.Title ?? "";
                examEmail.Text = draft.Email ?? "";
                examPreExamInstructions.Text = EditorText(draft.PreExamInstructions);
                examInstructions.Text = EditorText(draft.Instructions);
                examNetworkTime.Checked = draft.NetworkTime;
                examShowPoints.Checked = draft.ShowPoints;
                examMinutes.Value = draft.Minutes;
                fieldList = new BindingList<Field>(draft.Fields);
                identityFields.DataSource = fieldList;
                ShowQuestionList(0);
                ShowTemplateList(0);
                RefreshGlobalLinuxSettings();
                ReloadRaw();
                UpdateDocumentName();
            }
            finally { loading = false; }
            status.Text = path == null ? "Untitled draft" : path;
        }

        private void CommitGrids()
        {
            if (!identityFields.EndEdit())
                throw new InvalidDataException("Correct the cell being edited.");
            var fieldsManager = identityFields.BindingContext[fieldList] as CurrencyManager;
            if (fieldsManager != null) fieldsManager.EndCurrentEdit();
            CommitParts();
        }

        private void CommitParts()
        {
            if (partList == null) return;
            var cell = parts.CurrentCell;
            decimal points;
            if (parts.IsCurrentCellInEditMode && cell.ColumnIndex == 2 &&
                !TryParsePartPoints(cell.OwningRow, cell.EditedFormattedValue, out points))
                throw new InvalidDataException(cell.OwningRow.ErrorText);
            if (!parts.EndEdit()) throw new InvalidDataException("Correct the part being edited.");
            var manager = parts.BindingContext[partList] as CurrencyManager;
            if (manager != null) manager.EndCurrentEdit();
        }

        private static bool TryParsePoints(string text, out decimal points)
        {
            return Decimal.TryParse(text, NumberStyles.Number & ~NumberStyles.AllowThousands, CultureInfo.CurrentCulture,
                out points) && points >= 0;
        }

        private static string PointFormatHint()
        {
            return "Use the local decimal separator, e.g. " + 1.5m.ToString(CultureInfo.CurrentCulture) + ". Omit thousands separators.";
        }

        private void ValidatePartPoints(object sender, DataGridViewCellValidatingEventArgs args)
        {
            if (loading || args.RowIndex < 0 || args.ColumnIndex != 2) return;
            decimal points;
            args.Cancel = !TryParsePartPoints(parts.Rows[args.RowIndex], args.FormattedValue, out points);
        }

        private bool TryParsePartPoints(DataGridViewRow row, object value, out decimal points)
        {
            bool valid = TryParsePoints(Convert.ToString(value, CultureInfo.CurrentCulture), out points);
            row.ErrorText = valid ? "" : "Maximum points must be nonnegative." + PointFormatHint();
            if (!valid) status.Text = row.ErrorText;
            return valid;
        }

        private void ParsePartPoints(object sender, DataGridViewCellParsingEventArgs args)
        {
            if (args.ColumnIndex != 2) return;
            decimal points;
            var row = parts.Rows[args.RowIndex];
            // WinForms parses the proposed value before CellValidating can reject it.
            args.Value = TryParsePartPoints(row, args.Value, out points) ? points : row.Cells[args.ColumnIndex].Value;
            args.ParsingApplied = true;
        }

        private void EditSelectedPart()
        {
            CommitParts();
            var row = parts.CurrentRow;
            var part = row == null ? null : row.DataBoundItem as Part;
            if (part == null) return;
            var fields = Fields();
            var id = ValueBox(part.Id);
            var prompt = ValueBox(part.Prompt, true);
            var points = ValueBox(part.Points.ToString(CultureInfo.CurrentCulture));
            AddField(fields, "Part ID", id);
            AddField(fields, "Maximum points", points);
            AddField(fields, "Student prompt", prompt, 228);
            if (EditDialog("Edit selected part", fields, delegate
            {
                decimal parsed;
                if (String.IsNullOrWhiteSpace(id.Text) || !TryParsePoints(points.Text, out parsed))
                    throw new InvalidDataException("Enter a part ID and a nonnegative maximum score." + PointFormatHint());
                part.Id = id.Text.Trim();
                part.Prompt = prompt.Text;
                part.Points = parsed;
            }))
            {
                partList.ResetItem(partList.IndexOf(part));
            }
        }

        private void SyncDraft()
        {
            CommitGrids();
            if (rawPending) ApplyRaw();
        }

        private bool CanReplaceDraft()
        {
            if (draft == null) return true;
            CommitGrids();
            if (!rawPending && Json.Dump(draft) == baseline) return true;
            var choice = MessageBox.Show(this, "Save the current exam draft?", "Unsaved draft changes",
                MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (choice == DialogResult.Cancel) return false;
            return choice == DialogResult.No || SaveDraft(false);
        }

        private void OpenDraft()
        {
            using (var dialog = new OpenFileDialog { Filter = "Exam draft (*.exam.json)|*.exam.json|JSON files (*.json)|*.json", Title = "Open exam draft" })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK || !CanReplaceDraft()) return;
                SetDraft(Json.Load<Exam>(dialog.FileName), dialog.FileName);
            }
        }

        private bool SaveDraft(bool saveAs)
        {
            SyncDraft();
            string target = draftPath;
            if (saveAs || target == null)
            {
                using (var dialog = new SaveFileDialog
                {
                    Title = "Save teacher draft", Filter = "Exam draft (*.exam.json)|*.exam.json|JSON files (*.json)|*.json",
                    DefaultExt = "exam.json", FileName = "exam-draft.exam.json", AddExtension = true
                })
                {
                    if (dialog.ShowDialog(this) != DialogResult.OK) return false;
                    target = dialog.FileName;
                }
            }
            Teacher.AtomicText(target, PrettyJson(Json.Dump(draft)));
            draftPath = target;
            baseline = Json.Dump(draft);
            UpdateDocumentName();
            status.Text = "Saved: " + target;
            return true;
        }

        private void DuplicateDraft()
        {
            SyncDraft();
            var copy = Teacher.DuplicateDraft(draft);
            if (!CanReplaceDraft()) return;
            SetDraft(copy, null, false);
            status.Text = "Created a copy with a new exam ID";
        }

        private void UpdateDocumentName()
        {
            documentName.Text = draft.Title + "    ·    " + (draftPath == null ? "Untitled draft" : draftPath);
        }

        private static string EditorText(string value)
        {
            return (value ?? "").Replace("\r\n", "\n").Replace("\n", "\r\n");
        }

        private void ReloadRaw()
        {
            bool previous = loading;
            loading = true;
            try { raw.Text = PrettyJson(Json.Dump(draft)); rawPending = false; }
            finally { loading = previous; }
        }

        private void ApplyRaw()
        {
            if (!rawPending) return;
            var parsed = Json.Parse<Exam>(raw.Text);
            SetDraft(parsed, draftPath, false);
            status.Text = "JSON changes applied";
        }

        private string QuestionLabel(int index)
        {
            var q = draft.Questions[index];
            return (index + 1).ToString(CultureInfo.CurrentCulture) + ".  " + q.Id + (q.Bonus ? " (bonus)" : "");
        }

        private void RefreshSelectedQuestionLabel()
        {
            var index = questions.SelectedIndex;
            if (loading || currentQuestion == null || index < 0 || !ReferenceEquals(currentQuestion, draft.Questions[index])) return;
            loading = true;
            try
            {
                questions.Items[index] = QuestionLabel(index);
                questions.SelectedIndex = index;
            }
            finally { loading = false; }
        }

        private void ShowQuestionList(int index)
        {
            bool previous = loading;
            loading = true;
            try
            {
                questions.Items.Clear();
                for (var i = 0; i < draft.Questions.Count; i++) questions.Items.Add(QuestionLabel(i));
                if (questions.Items.Count > 0) questions.SelectedIndex = Math.Min(Math.Max(0, index), questions.Items.Count - 1);
            }
            finally { loading = previous; }
            SelectQuestion();
        }

        private void SelectQuestion()
        {
            CommitParts();
            var index = questions.SelectedIndex;
            currentQuestion = index < 0 ? null : draft.Questions[index];
            questionDetail.Enabled = currentQuestion != null;
            bool previous = loading;
            loading = true;
            try
            {
                questionId.Text = currentQuestion == null ? "" : currentQuestion.Id ?? "";
                questionPrompt.Text = currentQuestion == null ? "" : EditorText(currentQuestion.Prompt);
                questionNotes.Text = currentQuestion == null ? "" : EditorText(currentQuestion.Notes);
                bonus.Checked = currentQuestion != null && currentQuestion.Bonus;
                parts.DataSource = null;
                partList = currentQuestion == null ? null : new BindingList<Part>(currentQuestion.Parts);
                if (partList != null) parts.DataSource = partList;
            }
            finally { loading = previous; }
        }

        private void AddQuestion()
        {
            CommitParts();
            draft.Questions.Add(Teacher.StarterQuestion(Teacher.NextQuestionId(draft)));
            ShowQuestionList(draft.Questions.Count - 1);
        }

        private void CopyQuestion()
        {
            if (currentQuestion == null) return;
            CommitParts();
            var copy = Json.Clone(currentQuestion);
            copy.Id = Teacher.NextQuestionId(draft);
            var index = questions.SelectedIndex + 1;
            draft.Questions.Insert(index, copy);
            CopyMachineOverride(currentQuestion, copy);
            ShowQuestionList(index);
        }

        private void DeleteQuestion()
        {
            var index = questions.SelectedIndex;
            if (index < 0 || !Confirm("Delete question " + currentQuestion.Id + "?")) return;
            CommitParts();
            draft.Questions.RemoveAt(index);
            RemoveMachineOverride(currentQuestion);
            ShowQuestionList(index);
        }

        private void MoveQuestion(int delta)
        {
            var index = questions.SelectedIndex;
            var destination = index + delta;
            if (index < 0 || destination < 0 || destination >= draft.Questions.Count) return;
            CommitParts();
            draft.Questions.RemoveAt(index);
            draft.Questions.Insert(destination, currentQuestion);
            ShowQuestionList(destination);
        }

        private bool Confirm(string message)
        {
            return MessageBox.Show(this, message, "LinuxExam Teacher Workbench", MessageBoxButtons.OKCancel,
                MessageBoxIcon.Question) == DialogResult.OK;
        }

        private Form EditorWindow(string title, Control body, Size size)
        {
            var dialog = new Form
            {
                Text = title, StartPosition = FormStartPosition.CenterParent, Size = size,
                MinimumSize = new Size(560, 400), AutoScaleMode = AutoScaleMode.Dpi,
                Font = Font, BackColor = Paper, ForeColor = Ink, ShowInTaskbar = false
            };
            dialog.Controls.Add(body);
            return dialog;
        }

        private bool EditDialog(string title, Control body, Action accept, Size? size = null)
        {
            var layout = Stack();
            AddRow(layout, body, 100, true);
            using (var dialog = EditorWindow(title, layout, size ?? new Size(860, 640)))
            {
                var bar = Bar();
                var save = ActionButton("Apply", delegate { }, true);
                var cancel = ActionButton("Cancel", delegate { });
                cancel.DialogResult = DialogResult.Cancel;
                bar.Controls.Add(save);
                bar.Controls.Add(cancel);
                AddRow(layout, bar, 46);
                save.Click += delegate
                {
                    try { accept(); dialog.DialogResult = DialogResult.OK; }
                    catch (Exception ex) { MessageBox.Show(dialog, ex.Message, "Check your input", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
                };
                dialog.CancelButton = cancel;
                return dialog.ShowDialog(Form.ActiveForm ?? this) == DialogResult.OK;
            }
        }

        private static TextBox ValueBox(string value, bool multiline = false)
        {
            var box = TextField(multiline);
            box.Text = multiline ? EditorText(value) : value ?? "";
            return box;
        }

        private static CheckBox Toggle(bool value)
        {
            return new CheckBox { Dock = DockStyle.Fill, Checked = value };
        }

        private static NumericUpDown Number(decimal value, decimal minimum, decimal maximum)
        {
            return new NumericUpDown
            {
                Dock = DockStyle.Left, Width = 180, Minimum = minimum, Maximum = maximum,
                Value = Math.Min(maximum, Math.Max(minimum, value))
            };
        }

        private static List<string> Lines(string text)
        {
            return text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
        }

        private void EditCurrentScene()
        {
            if (currentQuestion == null) return;
            var scene = Json.Clone(currentQuestion.Initial);
            var tabs = new TabControl { Dock = DockStyle.Fill };
            var settings = Fields();
            var cwd = ValueBox(scene.Cwd);
            var resources = BuildQuestionResources(scene);
            var trace = ValueBox(String.Join("\r\n", scene.Trace ?? new List<string>()), true);
            var exitCode = Number(scene.ExitCode, Int32.MinValue, Int32.MaxValue);
            if (scene.Env == null) scene.Env = new Dictionary<string, string>();
            AddField(settings, "Initial working directory", cwd);
            AddField(settings, "Initial exit code", exitCode);
            AddQuestionEnvironmentFields(settings, scene.Env);
            AddField(settings, "Initial terminal history", trace, 115);
            AddDialogTab(tabs, "Directory and environment", settings);
            AddDialogTab(tabs, "Files and directories", BuildQuestionFileEditor(scene));
            AddDialogTab(tabs, "Machine resources", resources.Control);
            AddDialogTab(tabs, "Question templates", BuildSceneTemplates(scene));
            if (EditDialog("Question " + currentQuestion.Id + " - initial environment", tabs, delegate
            {
                var path = cwd.Text.Trim();
                Node directory;
                var files = draft.EffectiveFiles(new Question { Initial = scene });
                if (!path.StartsWith("/") || !files.TryGetValue(path, out directory) || !directory.Dir)
                    throw new InvalidDataException("The initial working directory must be an existing absolute directory.");
                scene.Cwd = path;
                scene.ExitCode = (int)exitCode.Value;
                scene.Trace = trace.Lines.Where(x => x.Length > 0).ToList();
            }))
            {
                currentQuestion.Initial = scene;
                ApplyQuestionResourceMode(currentQuestion, resources);
                status.Text = "Initial environment updated";
            }
        }

        private sealed class Variable
        {
            [DisplayName("Variable")]
            public string Name { get; set; }
            [DisplayName("Value")]
            public string Value { get; set; }
        }

        private static void AddDialogTab(TabControl tabs, string name, Control control)
        {
            var tab = new TabPage(name);
            tab.Controls.Add(control);
            tabs.TabPages.Add(tab);
        }

        private bool EditProperties(string title, object value)
        {
            var properties = new PropertyGrid
            {
                Dock = DockStyle.Fill, SelectedObject = value, PropertySort = PropertySort.Alphabetical,
                HelpVisible = false, ToolbarVisible = false
            };
            return EditDialog(title, properties, delegate { properties.Focus(); }, new Size(665, 525));
        }

        private bool EditList<T>(string title, List<T> items, Func<T, string> label, Func<T> create,
            Func<T, bool> edit, Action<List<T>> validate = null)
        {
            var values = Json.Clone(items);
            var panel = Stack();
            var list = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
            Action<int> rebuild = index =>
            {
                list.Items.Clear();
                foreach (var item in values) list.Items.Add(label(item) ?? "(untitled)");
                if (list.Items.Count > 0) list.SelectedIndex = Math.Min(Math.Max(index, 0), list.Items.Count - 1);
            };
            rebuild(0);
            Action change = delegate
            {
                var index = list.SelectedIndex;
                if (index < 0) return;
                var copy = Json.Clone(values[index]);
                if (!edit(copy)) return;
                values[index] = copy;
                rebuild(index);
            };
            Action<int> move = delta =>
            {
                var index = list.SelectedIndex;
                var destination = index + delta;
                if (index < 0 || destination < 0 || destination >= values.Count) return;
                var value = values[index];
                values.RemoveAt(index);
                values.Insert(destination, value);
                rebuild(destination);
            };
            var bar = Bar();
            bar.Controls.Add(ActionButton("Add...", delegate
            {
                var value = create();
                if (!edit(value)) return;
                values.Add(value);
                rebuild(values.Count - 1);
            }, true));
            bar.Controls.Add(ActionButton("Edit...", change));
            bar.Controls.Add(ActionButton("Duplicate...", delegate
            {
                var index = list.SelectedIndex;
                if (index < 0) return;
                var value = Json.Clone(values[index]);
                if (!edit(value)) return;
                values.Insert(index + 1, value);
                rebuild(index + 1);
            }));
            bar.Controls.Add(ActionButton("Delete", delegate
            {
                var index = list.SelectedIndex;
                if (index < 0) return;
                values.RemoveAt(index);
                rebuild(index);
            }));
            bar.Controls.Add(ActionButton("Move up", delegate { move(-1); }));
            bar.Controls.Add(ActionButton("Move down", delegate { move(1); }));
            list.DoubleClick += delegate { Perform(change); };
            AddRow(panel, bar, 46);
            AddRow(panel, list, 100, true);
            return EditDialog(title, panel, delegate
            {
                if (validate != null) validate(values);
                items.Clear();
                items.AddRange(values);
            });
        }

        private Control BuildFileEditor(Scene scene, Func<string, bool> inheritedParent = null)
        {
            if (scene.Files == null) scene.Files = new Scene().Files;
            var panel = Stack();
            var list = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
            var text = TextField(true, true);
            List<string> paths = null;
            Action<string> refresh = selected =>
            {
                paths = scene.Files.Keys.OrderBy(p => p, StringComparer.Ordinal).ToList();
                list.Items.Clear();
                foreach (var path in paths)
                    list.Items.Add((scene.Files[path].Dir ? "Directory     " : scene.Files[path].Members != null ? "Archive     " : "File     ") + path);
                var found = paths.IndexOf(selected);
                if (paths.Count > 0) list.SelectedIndex = Math.Max(0, found);
            };
            list.SelectedIndexChanged += delegate
            {
                if (list.SelectedIndex < 0) { text.Clear(); return; }
                var node = scene.Files[paths[list.SelectedIndex]];
                text.Text = node.Dir ? "Directory" : (node.Members != null ? String.Join("\r\n", node.Members.Keys.OrderBy(x => x)) : EditorText(node.Text));
            };
            var bar = Bar();
            Action change = delegate
            {
                var index = list.SelectedIndex;
                if (index < 0) return;
                var existing = paths[index];
                if (existing == "/") return;
                refresh(EditFile(scene, existing, Json.Clone(scene.Files[existing]), inheritedParent));
            };
            bar.Controls.Add(ActionButton("Add file...", delegate { refresh(EditFile(scene, null, new Node(), inheritedParent)); }, true));
            bar.Controls.Add(ActionButton("Add directory...", delegate { refresh(EditFile(scene, null, new Node { Dir = true }, inheritedParent)); }));
            bar.Controls.Add(ActionButton("Edit...", change));
            bar.Controls.Add(ActionButton("Delete", delegate
            {
                if (list.SelectedIndex < 0) return;
                var path = paths[list.SelectedIndex];
                if (path == "/" || !Confirm("Delete " + path + " and its contents?")) return;
                foreach (var child in paths.Where(p => p == path || p.StartsWith(path + "/", StringComparison.Ordinal)))
                    scene.Files.Remove(child);
                refresh("/");
            }));
            list.DoubleClick += delegate { Perform(change); };
            refresh("/");
            var split = TwoPanes(303);
            split.Panel1.Controls.Add(list);
            split.Panel2.Controls.Add(text);
            AddRow(panel, bar, 46);
            AddRow(panel, split, 100, true);
            return panel;
        }

        private string EditFile(Scene scene, string oldPath, Node node, Func<string, bool> inheritedParent = null)
        {
            var fields = Fields();
            var path = ValueBox(oldPath ?? "/");
            var permissions = ValueBox(Node.ModeText(node.EffectiveMode));
            var content = ValueBox(node.Text, true);
            var size = Number(node.Size, 0, Int64.MaxValue);
            AddField(fields, "Absolute path", path);
            AddField(fields, "Octal permissions", permissions);
            if (!node.Dir)
            {
                AddField(fields, "Simulated bytes", size);
                AddField(fields, "Text content", content, 183);
                var bar = Bar();
                bar.Controls.Add(ActionButton("Calculate size from text", delegate { size.Value = Encoding.UTF8.GetByteCount(content.Text.Replace("\r\n", "\n")); }));
                bar.Controls.Add(ActionButton("Edit archive members...", delegate
                {
                    Dictionary<string, Node> members = node.Members;
                    if (EditJson("Archive members (object or null)", members, out members)) node.Members = members;
                }));
                AddField(fields, "", bar, 49);
            }
            string result = oldPath;
            EditDialog(node.Dir ? "Directory properties" : "Virtual file properties", fields, delegate
            {
                var value = path.Text.Trim();
                if (!value.StartsWith("/") || value == "/" || Shell.Path(scene, value) != value ||
                    value.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0)
                    throw new InvalidDataException("Enter a canonical absolute path, e.g. /home/student/report.txt.");
                if (oldPath != value && scene.Files.ContainsKey(value)) throw new InvalidDataException("Path already exists.");
                if (oldPath != null && value.StartsWith(oldPath + "/", StringComparison.Ordinal))
                    throw new InvalidDataException("A directory cannot be moved into itself.");
                var parent = value.Substring(0, value.LastIndexOf('/'));
                Node parentNode;
                if (parent.Length > 0 && (scene.Files.TryGetValue(parent, out parentNode) ? !parentNode.Dir :
                    inheritedParent == null || !inheritedParent(parent)))
                    throw new InvalidDataException("Create the parent directory in the environment first.");
                int mode;
                if (!Node.TryParseMode(permissions.Text.Trim(), out mode))
                    throw new InvalidDataException("Enter three or four octal digits, e.g. 640 or 0755.");
                if (mode != node.EffectiveMode) node.SetMode(mode);
                node.Size = (long)size.Value;
                var nextText = content.Text.Replace("\r\n", "\n");
                if (!node.Dir && nextText != (node.Text ?? "").Replace("\r\n", "\n") && node.Size == 0)
                    node.Size = Encoding.UTF8.GetByteCount(nextText);
                if (!node.Dir) node.Text = nextText;
                if (oldPath != null && oldPath != value)
                {
                    var descendants = scene.Files.Where(x => x.Key.StartsWith(oldPath + "/", StringComparison.Ordinal)).ToList();
                    foreach (var entry in descendants)
                    {
                        scene.Files.Remove(entry.Key);
                        scene.Files.Add(value + entry.Key.Substring(oldPath.Length), entry.Value);
                    }
                    scene.Files.Remove(oldPath);
                }
                scene.Files[value] = node;
                result = value;
            });
            return result;
        }

        private bool EditJson<T>(string title, T value, out T changed)
        {
            var text = ValueBox(PrettyJson(Json.Dump(value)), true);
            text.Font = new Font("Consolas", 10F);
            text.AcceptsTab = true;
            T result = value;
            var accepted = EditDialog(title, text, delegate { result = Json.Parse<T>(text.Text); });
            changed = result;
            return accepted;
        }

        private static string TemplateLabel(ProgramTemplate template)
        {
            return template.Name + (template.Aliases == null || template.Aliases.Count == 0
                ? "" : "  ·  " + String.Join(", ", template.Aliases));
        }

        private void ShowTemplateList(int index)
        {
            templates.Items.Clear();
            foreach (var value in draft.Templates) templates.Items.Add(TemplateLabel(value));
            if (templates.Items.Count > 0) templates.SelectedIndex = Math.Min(Math.Max(0, index), templates.Items.Count - 1);
        }

        private void NewTemplate()
        {
            var value = Teacher.StarterTemplate();
            if (!EditTemplate(value)) return;
            draft.Templates.Add(value);
            ShowTemplateList(draft.Templates.Count - 1);
        }

        private void ChangeTemplate()
        {
            var index = templates.SelectedIndex;
            if (index < 0) return;
            var value = Json.Clone(draft.Templates[index]);
            if (!EditTemplate(value)) return;
            draft.Templates[index] = value;
            ShowTemplateList(index);
        }

        private void DuplicateTemplate()
        {
            var index = templates.SelectedIndex;
            if (index < 0) return;
            var value = Json.Clone(draft.Templates[index]);
            value.Name += "-copy";
            value.Aliases = new List<string>();
            if (!EditTemplate(value)) return;
            draft.Templates.Insert(index + 1, value);
            ShowTemplateList(index + 1);
        }

        private void DeleteTemplate()
        {
            var index = templates.SelectedIndex;
            if (index < 0 || !Confirm("Delete template " + draft.Templates[index].Name + "?")) return;
            draft.Templates.RemoveAt(index);
            ShowTemplateList(index);
        }

        private void ImportTemplate()
        {
            using (var dialog = new OpenFileDialog { Filter = "Software template (*.json)|*.json", Title = "Import software template" })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                var value = Json.Load<ProgramTemplate>(dialog.FileName);
                if (value == null || value.SchemaVersion != 1) throw new InvalidDataException("A version 1 software template is required.");
                if (!EditTemplate(value)) return;
                draft.Templates.Add(value);
                ShowTemplateList(draft.Templates.Count - 1);
            }
        }

        private void ExportTemplate()
        {
            var index = templates.SelectedIndex;
            if (index < 0) return;
            using (var dialog = new SaveFileDialog
            {
                Filter = "Software template (*.json)|*.json", Title = "Export software template", DefaultExt = "json",
                FileName = "program-template.json"
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                Teacher.AtomicText(dialog.FileName, PrettyJson(Json.Dump(draft.Templates[index])));
                status.Text = "Exported: " + dialog.FileName;
            }
        }

        private Control BuildSceneTemplates(Scene scene)
        {
            if (scene.Templates == null) scene.Templates = new List<ProgramTemplate>();
            var panel = Stack();
            var overview = TextField(true, true);
            Action refresh = delegate { overview.Text = String.Join("\r\n", scene.Templates.Select(TemplateLabel)); };
            refresh();
            var bar = Bar();
            bar.Controls.Add(ActionButton("Edit question templates...", delegate
            {
                EditList("Question templates", scene.Templates, TemplateLabel, Teacher.StarterTemplate, EditTemplate);
                refresh();
            }, true));
            AddRow(panel, bar, 46);
            AddRow(panel, overview, 100, true);
            return panel;
        }

        private static string OptionalValue(TextBox box, string original)
        {
            var text = box.Text.Replace("\r\n", "\n");
            if (text.Length == 0 && original != "") return null;
            return text;
        }

        private static ComboBox Choice(string value, params string[] choices)
        {
            var list = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
            list.Items.AddRange(choices);
            if (!String.IsNullOrEmpty(value) && !list.Items.Contains(value)) list.Items.Add(value);
            list.SelectedItem = String.IsNullOrEmpty(value) ? choices[0] : value;
            return list;
        }

        private bool EditTemplate(ProgramTemplate template)
        {
            var panel = Stack();
            var fields = Fields();
            var name = ValueBox(template.Name);
            var aliases = ValueBox(String.Join("\r\n", template.Aliases ?? new List<string>()), true);
            var help = ValueBox(template.Help, true);
            var version = ValueBox(template.Version);
            var usage = ValueBox(template.UsageError, true);
            var noMatch = ValueBox(template.NoMatchError, true);
            var code = Number(template.NoMatchExitCode, 0, 255);
            var filters = Toggle(template.EnablePlaceholderFilters);
            AddField(fields, "Command name", name);
            AddField(fields, "Aliases (one per line)", aliases, 73);
            AddField(fields, "--help output", help, 88);
            AddField(fields, "--version output", version);
            AddField(fields, "Argument error message", usage, 72);
            AddField(fields, "No-match message", noMatch, 72);
            AddField(fields, "No-match exit code", code);
            AddField(fields, "Enable basename and html placeholder filters", filters);
            AddRow(panel, fields, 100, true);
            var bar = Bar();
            if (template.Arguments == null) template.Arguments = new List<ProgramArgument>();
            if (template.Rules == null) template.Rules = new List<ProgramRule>();
            bar.Controls.Add(ActionButton("Arguments and options...", delegate
            {
                EditList("Arguments and options", template.Arguments, x => x.Id + "  ·  " + x.Kind,
                    () => new ProgramArgument(), EditArgument);
            }, true));
            bar.Controls.Add(ActionButton("Rules and effects...", delegate
            {
                EditList("Rules (first match, top to bottom)", template.Rules,
                    x => x.When.Count + " conditions · exit code " + x.ExitCode + " · " + FirstLine(x.Output ?? x.Error),
                    () => new ProgramRule(), EditRule);
            }, true));
            AddRow(panel, bar, 46);
            return EditDialog("Software templates", panel, delegate
            {
                if (String.IsNullOrWhiteSpace(name.Text)) throw new InvalidDataException("Enter a command name.");
                template.Name = name.Text.Trim();
                template.Aliases = Lines(aliases.Text);
                template.Help = OptionalValue(help, template.Help);
                template.Version = OptionalValue(version, template.Version);
                template.UsageError = OptionalValue(usage, template.UsageError);
                template.NoMatchError = OptionalValue(noMatch, template.NoMatchError);
                template.NoMatchExitCode = (int)code.Value;
                template.EnablePlaceholderFilters = filters.Checked;
                Teacher.PrepareTemplateTrial(template, new Scene());
            }, new Size(880, 690));
        }

        private bool EditArgument(ProgramArgument argument)
        {
            var fields = Fields();
            var id = ValueBox(argument.Id);
            var kind = Choice(argument.Kind, "positional", "option", "switch");
            var flags = ValueBox(String.Join("\r\n", argument.Flags ?? new List<string>()), true);
            var choices = ValueBox(String.Join("\r\n", argument.Choices ?? new List<string>()), true);
            var defaultValue = ValueBox(argument.Default);
            var required = Toggle(argument.Required);
            AddField(fields, "Placeholder name", id);
            AddField(fields, "Argument type", kind);
            AddField(fields, "Option names (one per line)", flags, 80);
            AddField(fields, "Choices (one per line)", choices, 80);
            AddField(fields, "Default", defaultValue);
            AddField(fields, "Required", required);
            return EditDialog("Positional argument, option with value, or switch", fields, delegate
            {
                if (String.IsNullOrWhiteSpace(id.Text)) throw new InvalidDataException("Enter an argument name.");
                argument.Id = id.Text.Trim();
                argument.Kind = (string)kind.SelectedItem;
                argument.Flags = Lines(flags.Text);
                argument.Choices = Lines(choices.Text);
                argument.Default = OptionalValue(defaultValue, argument.Default);
                argument.Required = required.Checked;
            });
        }

        private bool EditRule(ProgramRule rule)
        {
            var panel = Stack();
            var fields = Fields();
            var output = ValueBox(rule.Output, true);
            var error = ValueBox(rule.Error, true);
            var code = Number(rule.ExitCode, 0, 255);
            AddField(fields, "Standard output", output, 130);
            AddField(fields, "Standard error", error, 130);
            AddField(fields, "Exit code", code);
            AddRow(panel, fields, 100, true);
            if (rule.When == null) rule.When = new List<ProgramCondition>();
            if (rule.Effects == null) rule.Effects = new List<ProgramEffect>();
            var bar = Bar();
            bar.Controls.Add(ActionButton("Conditions...", delegate
            {
                EditList("Conditions (all must match)", rule.When, x => x.Kind + "  " + x.Value,
                    () => new ProgramCondition { Kind = "equals" }, EditCondition);
            }));
            bar.Controls.Add(ActionButton("Effects...", delegate
            {
                EditList("Effects (apply only when exit code is 0)", rule.Effects, x => x.Kind + "  " + x.Path,
                    () => new ProgramEffect { Kind = "write-file" }, EditEffect);
            }));
            AddRow(panel, bar, 46);
            return EditDialog("Behavior rule", panel, delegate
            {
                rule.Output = OptionalValue(output, rule.Output);
                rule.Error = OptionalValue(error, rule.Error);
                rule.ExitCode = (int)code.Value;
            });
        }

        private bool EditCondition(ProgramCondition condition)
        {
            var fields = Fields();
            var kind = Choice(condition.Kind, "equals", "present", "path-exists", "file-exists", "file-readable", "directory-exists", "gpu-exists", "gpu-visible");
            var value = ValueBox(condition.Value);
            var expected = ValueBox(condition.Expected);
            var negate = Toggle(condition.Negate);
            AddField(fields, "Condition type", kind);
            AddField(fields, "Value or placeholder expression", value);
            AddField(fields, "Expected value for equality", expected);
            AddField(fields, "Negate", negate);
            return EditDialog("Use {{name}} to reference a value. For present, enter the name.", fields, delegate
            {
                condition.Kind = (string)kind.SelectedItem;
                condition.Value = value.Text;
                condition.Expected = condition.Kind == "equals" ? expected.Text : null;
                condition.Negate = negate.Checked;
            });
        }

        private bool EditEffect(ProgramEffect effect)
        {
            var fields = Fields();
            var kind = Choice(effect.Kind, "write-file", "mkdir", "start-process");
            var path = ValueBox(effect.Path);
            var content = ValueBox(effect.Content, true);
            var visibleGpu = ValueBox(effect.VisibleGpuIndex);
            var process = effect.Process == null ? new ProcessResource() : Json.Clone(effect.Process);
            AddField(fields, "Effect type", kind);
            AddField(fields, "Path or placeholder", path);
            AddField(fields, "Text to write", content, 130);
            AddField(fields, "Visible GPU index", visibleGpu);
            var bar = Bar();
            bar.Controls.Add(ActionButton("Process properties...", delegate
            {
                var copy = Json.Clone(process);
                if (EditProperties("Simulated process properties", copy)) process = copy;
            }));
            AddField(fields, "Simulated processes", bar, 47);
            return EditDialog("Simulated rule effects", fields, delegate
            {
                effect.Kind = (string)kind.SelectedItem;
                effect.Path = effect.Kind == "start-process" ? null : path.Text;
                effect.Content = effect.Kind == "write-file" ? OptionalValue(content, effect.Content) : null;
                effect.Process = effect.Kind == "start-process" ? process : null;
                effect.VisibleGpuIndex = effect.Kind == "start-process" ? OptionalValue(visibleGpu, effect.VisibleGpuIndex) : null;
            });
        }

        private static string FirstLine(string text)
        {
            if (String.IsNullOrEmpty(text)) return "";
            int end = text.IndexOfAny(new[] { '\r', '\n' });
            return end < 0 ? text : text.Substring(0, end);
        }

        private void TestTemplate()
        {
            var index = templates.SelectedIndex;
            if (index < 0) return;
            var value = draft.Templates[index];
            var scene = questions.SelectedIndex >= 0 ? Teacher.CreateEffectiveScene(draft, draft.Questions[questions.SelectedIndex]) : new Scene();
            Teacher.PrepareTemplateTrial(value, scene);
            TestConsole("Template trial - " + value.Name, scene, value.Name + " --help");
        }

        private void TestQuestion()
        {
            if (currentQuestion == null) return;
            var scene = Teacher.PrepareQuestionTrial(draft, currentQuestion);
            TestConsole("Question trial - " + currentQuestion.Id, scene, "pwd");
        }

        private void TestConsole(string title, Scene initial, string command)
        {
            var scene = Json.Clone(initial);
            var panel = Stack();
            var input = ValueBox(command);
            var output = TextField(true, true);
            var workingDirectory = Caption("Working directory:  " + scene.Cwd);
            output.Font = new Font("Consolas", 10F);
            AddRow(panel, workingDirectory, 32);
            AddRow(panel, output, 100, true);
            AddRow(panel, input, 37);
            var bar = Bar();
            Action run = delegate
            {
                if (input.Text.Length == 0) return;
                var before = scene.Cwd;
                var result = Shell.Run(scene, input.Text);
                output.AppendText(EditorText(before + " $ " + input.Text + "\n" + result +
                    "\nExit code: " + scene.ExitCode + "\n"));
                workingDirectory.Text = "Working directory:  " + scene.Cwd;
                input.SelectAll();
            };
            bar.Controls.Add(ActionButton("Run", run, true));
            bar.Controls.Add(ActionButton("View virtual files...", delegate
            {
                var files = TextField(true, true);
                files.Text = PrettyJson(Json.Dump(scene.Files));
                using (var dialog = EditorWindow("Virtual files in this trial", files, new Size(790, 580)))
                    dialog.ShowDialog(Form.ActiveForm ?? this);
            }));
            bar.Controls.Add(ActionButton("Reset trial", delegate
            {
                scene = Json.Clone(initial);
                output.Clear();
                workingDirectory.Text = "Working directory:  " + scene.Cwd;
            }));
            AddRow(panel, bar, 46);
            using (var dialog = EditorWindow(title, panel, new Size(870, 625)))
            {
                input.KeyDown += delegate(object sender, KeyEventArgs args)
                {
                    if (args.KeyCode != Keys.Enter) return;
                    args.SuppressKeyPress = true;
                    Perform(run);
                };
                dialog.Shown += delegate { input.Focus(); input.SelectAll(); };
                dialog.ShowDialog(Form.ActiveForm ?? this);
            }
        }

        private static string PrettyJson(string json)
        {
            var pretty = new StringBuilder(json.Length + 100);
            bool quoted = false, escaped = false;
            int depth = 0;
            for (var i = 0; i < json.Length; i++)
            {
                var c = json[i];
                if (quoted)
                {
                    pretty.Append(c);
                    if (escaped) escaped = false;
                    else if (c == '\\') escaped = true;
                    else if (c == '"') quoted = false;
                    continue;
                }
                switch (c)
                {
                    case '"': quoted = true; pretty.Append(c); break;
                    case '{':
                    case '[':
                        if (i + 1 < json.Length && (c == '{' ? json[i + 1] == '}' : json[i + 1] == ']'))
                        {
                            pretty.Append(c).Append(json[++i]);
                            break;
                        }
                        pretty.Append(c).AppendLine().Append(' ', ++depth * 2);
                        break;
                    case '}':
                    case ']':
                        pretty.AppendLine().Append(' ', --depth * 2).Append(c);
                        break;
                    case ',': pretty.Append(c).AppendLine().Append(' ', depth * 2); break;
                    case ':': pretty.Append(": "); break;
                    default: if (!Char.IsWhiteSpace(c)) pretty.Append(c); break;
                }
            }
            return pretty.ToString();
        }

        private Control BrowseField(TextBox edit, string button, Action choose)
        {
            var pair = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = Padding.Empty };
            pair.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            pair.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var browse = ActionButton(button, choose);
            browse.Margin = new Padding(2, 1, 3, 2);
            pair.Controls.Add(edit, 0, 0);
            pair.Controls.Add(browse, 1, 0);
            return pair;
        }

        private void ChooseFolder(TextBox target, string purpose)
        {
            var selected = ChooseFolder(purpose, target.Text);
            if (selected != null) target.Text = selected;
        }

        private string ChooseFolder(string purpose, string initialPath = "")
        {
            using (var dialog = new FolderBrowserDialog
            {
                Description = purpose, SelectedPath = Directory.Exists(initialPath) ? initialPath : "",
                ShowNewFolderButton = true
            })
            {
                return dialog.ShowDialog(Form.ActiveForm ?? this) == DialogResult.OK ? dialog.SelectedPath : null;
            }
        }

        private Control BuildPublishing()
        {
            var panel = Stack();
            var fields = Fields();
            AddField(fields, "Output directory", BrowseField(publicationFolder, "Browse...",
                delegate { ChooseFolder(publicationFolder, "Choose a publication directory"); }), 43);
            AddField(fields, "Opening password", BrowseField(publicationPassword, "Generate password",
                delegate { publicationPassword.Text = Teacher.GeneratePassword(); }), 43);
            AddRow(panel, fields, 110);
            var bar = Bar();
            bar.Controls.Add(ActionButton("Check exam", delegate
            {
                SyncDraft();
                Teacher.Validate(draft);
                publicationResult.Text = "Exam structure and simulated environment checks passed.";
            }));
            bar.Controls.Add(ActionButton("Publish exam...", PublishExam, true));
            AddRow(panel, bar, 49);
            AddRow(panel, publicationResult, 100, true);
            return panel;
        }

        private void PublishExam()
        {
            SyncDraft();
            Teacher.Validate(draft);
            if (String.IsNullOrWhiteSpace(publicationFolder.Text))
                ChooseFolder(publicationFolder, "Choose a publication directory");
            if (String.IsNullOrWhiteSpace(publicationFolder.Text)) return;
            if (String.IsNullOrEmpty(publicationPassword.Text)) publicationPassword.Text = Teacher.GeneratePassword();
            UseWaitCursor = true;
            try
            {
                var zip = Teacher.Publish(draft, publicationPassword.Text, publicationFolder.Text.Trim());
                var directory = Path.GetDirectoryName(zip);
                var key = Path.Combine(directory, "teacher.key");
                var source = Path.Combine(directory, "teacher-source.json");
                publicationResult.Text = EditorText("Exam published\n\nStudent ZIP:  " + zip +
                    "\nOpening password:  " + publicationPassword.Text + "\n\nTeacher private key:  " + key + "\nTeacher exam copy:  " + source +
                    "\nGive students only the ZIP and, when the exam starts, the opening password.");
                status.Text = zip;
                pages.SelectedTab = publishingPage;
            }
            finally { UseWaitCursor = false; }
        }

        private void ShowPreviews()
        {
            if (previewManager != null)
            {
                previewManager.Activate();
                return;
            }

            var panel = Stack();
            var fields = Fields();
            var root = TextField(false, true);
            root.AccessibleName = "Preview workspace";
            var choices = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, DisplayMember = "Id",
                AccessibleName = "Select a preview", Margin = new Padding(3, 4, 7, 4) };
            var secret = TextField(false, true);
            secret.AccessibleName = "Preview password";
            var details = TextField(true, true);
            details.AccessibleName = "Preview files and paths";
            var message = Caption("");
            var bar = Bar();
            Func<PreviewLocation> selected = () => (PreviewLocation)choices.SelectedItem;
            Action<string, string> refresh = (work, id) =>
            {
                var items = ManagedPreview.List(work);
                previewWork = work;
                root.Text = Teacher.PreviewRoot(work);
                choices.Items.Clear();
                choices.Items.AddRange(items.Cast<object>().ToArray());
                if (items.Count > 0)
                    choices.SelectedIndex = Math.Max(0, items.FindIndex(item => item.Id == id));
                message.Text = items.Count == 0 ? "No student previews in this workspace." : "Found " + items.Count + " student preview(s).";
            };
            AddField(fields, "Preview workspace", BrowseField(root, "Choose parent folder...", delegate
            {
                var work = ChooseFolder("Select the parent folder for the preview workspace", previewWork ?? Teacher.BaseDir);
                if (work != null) refresh(work, null);
            }), 43);
            AddField(fields, "Existing previews", choices, 39);
            var passwordField = BrowseField(secret, "Show password", delegate
            {
                var preview = selected();
                using (var lease = ManagedPreview.Open(preview.Id, previewWork))
                    secret.Text = lease.ReadPassword() ?? "Use the password chosen when this preview was created.";
                secret.Focus();
                secret.SelectAll();
            });
            var reveal = passwordField.Controls.OfType<Button>().Single();
            AddField(fields, "Preview password", passwordField, 43);
            AddRow(panel, fields, 138);
            var create = ActionButton("Create and open from draft", delegate
            {
                SyncDraft();
                var password = Teacher.GeneratePassword();
                PreviewLocation preview;
                UseWaitCursor = true;
                try { preview = ManagedPreview.Start(draft, password, previewWork); }
                finally { UseWaitCursor = false; }
                refresh(previewWork, preview.Id);
                secret.Text = password;
                launchPreview(preview);
                message.Text = "Preview opened. Use the password shown above.";
            }, true);
            var launch = ActionButton("Reopen student app", delegate
            {
                launchPreview(selected());
                message.Text = "Preview opened. Show the password and use the original test identity to resume.";
            });
            var import = ActionButton("Import and grade test submissions", delegate
            {
                if (ImportPreviewAnswers(selected(), previewWork)) previewManager.Close();
            });
            bar.Controls.Add(create);
            bar.Controls.Add(launch);
            bar.Controls.Add(import);
            AddRow(panel, bar, 47);
            var management = Bar();
            management.Controls.Add(ActionButton("Refresh list", delegate { refresh(previewWork, selected() == null ? null : selected().Id); }));
            management.Controls.Add(ActionButton("Default workspace", delegate { refresh(null, null); }));
            var cleanup = ActionButton("Remove selected preview...", delegate
            {
                var preview = selected();
                if (!confirmPreviewCleanup("Remove all files for the selected preview, including submissions, teacher key and grading results?\n\n" + preview.Directory,
                    "Remove selected preview")) return;
                var deleted = ManagedPreview.Cleanup(preview.Id, previewWork);
                if (gradingPreview != null && SamePath(preview.Directory, gradingPreview.Directory)) ClearPreviewGrading();
                refresh(previewWork, null);
                message.Text = deleted ? "Selected preview removed." : "Selected preview no longer exists.";
            });
            management.Controls.Add(cleanup);
            management.Controls.Add(ActionButton("Clear workspace...", delegate
            {
                if (!confirmPreviewCleanup("Remove all previews in this workspace, including submissions, teacher keys and grading results?\n\n" + root.Text,
                    "Clear preview data")) return;
                var result = CleanupPreviews(previewWork);
                refresh(previewWork, null);
                message.Text = "Removed " + result.Deleted.Count + " preview(s); retained " + result.Skipped.Count + ".";
                if (result.Skipped.Count > 0)
                    MessageBox.Show(previewManager, String.Join(Environment.NewLine, result.Skipped.Select(item => item.Id + " · " + item.Error)),
                        "Some preview data remains", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }));
            AddRow(panel, management, 47);
            AddRow(panel, details, 100, true);
            AddRow(panel, message, 32);

            Action updateSelection = delegate
            {
                var preview = selected();
                launch.Enabled = import.Enabled = reveal.Enabled = cleanup.Enabled = preview != null;
                secret.Clear();
                details.Text = preview == null ? "" : EditorText(
                    "Student GUI:  " + preview.Student + "\nStudent CLI:  " + preview.StudentCli +
                    "\nSelf-check (PowerShell):  & '" + preview.StudentCli.Replace("'", "''") + "' selfcheck" +
                    "\nExam package:  " + preview.Package + "\nSubmission and state directory:  " + preview.Work +
                    "\nPreview grading key:  " + preview.TeacherKey + "\nPrivate teacher copy:  " + preview.TeacherSource +
                    "\nGrading file:  " + preview.Grades + "\nGrading export directory:  " + preview.Reports);
            };
            choices.SelectedIndexChanged += delegate { updateSelection(); };
            updateSelection();
            previewManager = EditorWindow("Student preview", panel, new Size(880, 610));
            previewManager.MinimumSize = new Size(Math.Max(820, Math.Max(bar.PreferredSize.Width, management.PreferredSize.Width) + 64), 480);
            previewManager.FormClosed += delegate { previewManager = null; };
            previewManager.Show(this);
            refresh(previewWork, null);
        }

        private Control BuildGrading()
        {
            var panel = Stack();
            panel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            var paths = Fields();
            AddField(paths, "Submission directory", BrowseField(gradingDirectory, "Browse...", ChooseGradingDirectory), 41);
            AddField(paths, "Teacher private key", BrowseField(gradingKey, "Browse...", ChooseGradingKey), 41);
            gradingDirectory.TextChanged += delegate
            {
                if (gradingKeyIsAutomatic) gradingKey.Clear();
            };
            gradingKey.TextChanged += delegate { gradingKeyIsAutomatic = false; };
            AddRow(panel, paths, 102);
            var selection = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 6, RowCount = 1,
                AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Margin = Padding.Empty, Padding = new Padding(5, 3, 5, 0)
            };
            selection.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            selection.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            selection.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (var column = 3; column < selection.ColumnCount; column++)
                selection.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            selection.Controls.Add(ActionButton("Import submissions", delegate { LoadAnswers(); }, true), 0, 0);
            selection.Controls.Add(new Label { Text = "Current submission", AutoSize = true, Anchor = AnchorStyles.Left,
                Margin = new Padding(12, 3, 3, 3) }, 1, 0);
            gradingAttempts.Margin = new Padding(3, 3, 6, 3);
            selection.Controls.Add(gradingAttempts, 2, 0);
            selection.Controls.Add(gradingAttemptPosition, 3, 0);
            gradingPreviousAttempt = ActionButton("Previous", delegate { gradingAttempts.SelectedIndex = gradingAttemptIndex - 1; });
            gradingNextAttempt = ActionButton("Next", delegate { gradingAttempts.SelectedIndex = gradingAttemptIndex + 1; });
            gradingPreviousAttempt.CausesValidation = false;
            gradingNextAttempt.CausesValidation = false;
            selection.Controls.Add(gradingPreviousAttempt, 4, 0);
            selection.Controls.Add(gradingNextAttempt, 5, 0);
            RefreshAttemptNavigation();
            var selectionRow = panel.RowCount++;
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            panel.Controls.Add(selection, 0, selectionRow);

            var actions = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 2,
                AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Margin = Padding.Empty, Padding = new Padding(5, 1, 5, 5)
            };
            for (int column = 0; column < actions.ColumnCount; column++)
                actions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var readableExport = ActionButton("Export readable reports...", ExportReadableAnswers);
            readableExport.CausesValidation = false;
            actions.Controls.Add(readableExport, 0, 0);
            actions.Controls.Add(reviewNotes, 1, 0);
            actions.Controls.Add(ActionButton("Open grades...", OpenGrades), 0, 1);
            actions.Controls.Add(ActionButton("Save grades...", delegate { SaveGrades(); }), 1, 1);
            actions.Controls.Add(ActionButton("Save grades as...", delegate { SaveGrades(true); }), 2, 1);
            actions.Controls.Add(ActionButton("Export scores and evidence...", ExportGrades), 2, 0);
            var actionsRow = panel.RowCount++;
            panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            panel.Controls.Add(actions, 0, actionsRow);

            gradingParts.ReadOnly = false;
            gradingParts.AllowUserToAddRows = false;
            gradingParts.AllowUserToDeleteRows = false;
            gradingParts.Columns.AddRange(Column("Question / part", null, 75), Column("Maximum points", null, 62),
                Column("Score", null, 62), Column("Comment", null, 150));
            gradingParts.Columns[0].ReadOnly = true;
            gradingParts.Columns[1].ReadOnly = true;
            gradingParts.CellValidating += ValidateGrade;
            gradingParts.CellValueChanged += SetGrade;
            gradingParts.CurrentCellChanged += delegate { if (!renderingGrades) ShowEvidence(); };
            var split = TwoPanes(378);
            split.Panel1.Controls.Add(gradingParts);
            var evidence = new TabControl { Dock = DockStyle.Fill, Multiline = true, Padding = new Point(12, 4) };
            AddDialogTab(evidence, "Prompt and answer", gradingAnswer);
            AddDialogTab(evidence, "Terminal and changes", gradingEvidence);
            AddDialogTab(evidence, "Final virtual files", gradingFiles);
            AddDialogTab(evidence, "Exam timeline", gradingTimeline);
            var notes = Stack();
            var notesBar = Bar();
            notesBar.Controls.Add(ActionButton("Choose teacher copy...", OpenGradingDraft));
            AddRow(notes, notesBar, 46);
            AddRow(notes, gradingNotes, 100, true);
            AddDialogTab(evidence, "Teacher notes", notes);
            AddDialogTab(evidence, "Import log", gradingMessages);
            split.Panel2.Controls.Add(evidence);
            AddRow(panel, split, 100, true);
            gradingAttempts.SelectedIndexChanged += delegate { SelectGradingAttempt(); };
            return panel;
        }

        private Answer SelectedAnswer()
        {
            return gradingAttemptIndex < 0 ? null : imported.Answers[gradingAttemptIndex];
        }

        private void RefreshAttemptNavigation()
        {
            var count = imported.Answers.Count;
            gradingAttempts.Enabled = count > 0;
            gradingAttemptPosition.Text = gradingAttemptIndex < 0 ? "0 submissions" : "Submission " + (gradingAttemptIndex + 1) + " / " + count + " submission(s)";
            gradingPreviousAttempt.Enabled = gradingAttemptIndex > 0;
            gradingNextAttempt.Enabled = gradingAttemptIndex >= 0 && gradingAttemptIndex < count - 1;
        }

        private void SelectGradingAttempt()
        {
            if (renderingGrades || gradingAttempts.SelectedIndex == gradingAttemptIndex) return;
            if (!CommitGradingEdit())
            {
                renderingGrades = true;
                try { gradingAttempts.SelectedIndex = gradingAttemptIndex; }
                finally { renderingGrades = false; }
                return;
            }
            gradingAttemptIndex = gradingAttempts.SelectedIndex;
            ShowGradeRows();
        }

        private void ChooseGradingDirectory()
        {
            var selected = selectGradingDirectory();
            if (selected != null) gradingDirectory.Text = selected;
        }

        private void ChooseGradingKey()
        {
            var selected = selectGradingKey();
            if (selected == null) return;
            gradingKey.Text = selected;
            gradingKeyIsAutomatic = false;
        }

        private string ChooseGradingKeyFile()
        {
            using (var dialog = new OpenFileDialog
            {
                Title = "Choose the teacher private key for this exam", Filter = "Teacher key (*.key)|*.key|All files (*.*)|*.*"
            })
                return dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileName : null;
        }

        private bool LoadAnswers()
        {
            if (String.IsNullOrWhiteSpace(gradingDirectory.Text)) ChooseGradingDirectory();
            if (String.IsNullOrWhiteSpace(gradingDirectory.Text)) return false;
            var directory = Path.GetFullPath(gradingDirectory.Text.Trim());
            if (String.IsNullOrWhiteSpace(gradingKey.Text))
            {
                var adjacent = Teacher.FindGradingKey(directory);
                if (adjacent != null)
                {
                    gradingKey.Text = adjacent;
                    gradingKeyIsAutomatic = true;
                }
                else ChooseGradingKey();
            }
            if (String.IsNullOrWhiteSpace(gradingKey.Text)) return false;
            var keyPath = Path.GetFullPath(gradingKey.Text.Trim());
            if (!CommitGradingEdit()) return false;
            var fromPreview = gradingPreview != null && SamePath(directory, gradingPreview.Work) && SamePath(keyPath, gradingPreview.TeacherKey);
            if (gradingPreview != null && !fromPreview && !CanReplaceGrades()) return false;
            UseWaitCursor = true;
            try
            {
                using (var lease = fromPreview ? ManagedPreview.Open(gradingPreview.Id, gradingPreviewWork) : null)
                {
                    var source = lease == null ? Path.Combine(Path.GetDirectoryName(keyPath), "teacher-source.json") : lease.Location.TeacherSource;
                    Exam notes;
                    var next = ReadAnswers(directory, keyPath, source, out notes);
                    if (!fromPreview && gradingPreview != null) RestoreFormalGrading();
                    ShowImportedAnswers(next, notes, directory, keyPath);
                }
                return true;
            }
            finally { UseWaitCursor = false; }
        }

        private static bool SamePath(string first, string second)
        {
            return String.Equals(first, second, StringComparison.OrdinalIgnoreCase);
        }

        private PreviewCleanupResult CleanupPreviews(string work)
        {
            var result = ManagedPreview.CleanupAll(work);
            if (gradingPreview != null && SamePath(Path.GetDirectoryName(gradingPreview.Directory), Teacher.PreviewRoot(work)) &&
                (result.Deleted.Contains(gradingPreview.Id) || !Directory.Exists(gradingPreview.Directory)))
                ClearPreviewGrading();
            return result;
        }

        private bool ImportPreviewAnswers(PreviewLocation selected, string work)
        {
            if (rawPending) throw new InvalidOperationException("Apply the JSON or reload it from the current form first.");
            if (!CommitGradingEdit()) return false;
            var switching = gradingPreview == null || !SamePath(selected.Directory, gradingPreview.Directory);
            if (switching && gradingPreview != null && !CanReplaceGrades()) return false;
            UseWaitCursor = true;
            try
            {
                using (var lease = ManagedPreview.Open(selected.Id, work))
                {
                    var preview = lease.Location;
                    Exam notes;
                    var next = ReadAnswers(lease.EnsureWork(), preview.TeacherKey, preview.TeacherSource, out notes);
                    if (switching)
                    {
                        var nextGrades = File.Exists(preview.Grades) ? Teacher.OpenGrades(preview.Grades) : null;
                        if (gradingPreview == null)
                        {
                            formalGrades = grades;
                            formalGradesPath = gradesPath;
                            formalGradeBaseline = gradeBaseline;
                        }
                        grades = nextGrades ?? new Dictionary<string, Grade>();
                        gradesPath = preview.Grades;
                        gradeBaseline = nextGrades == null ? null : new Dictionary<string, Grade>(nextGrades);
                    }
                    gradingPreview = preview;
                    gradingPreviewWork = work;
                    gradingPage.Text = "Grading - preview";
                    gradingDirectory.Text = preview.Work;
                    gradingKey.Text = preview.TeacherKey;
                    gradingKeyIsAutomatic = true;
                    ShowImportedAnswers(next, notes, preview.Work, preview.TeacherKey);
                }
                pages.SelectedTab = gradingPage;
                return true;
            }
            finally { UseWaitCursor = false; }
        }

        private void RestoreFormalGrading()
        {
            grades = formalGrades;
            gradesPath = formalGradesPath;
            gradeBaseline = formalGradeBaseline;
            formalGrades = null;
            formalGradesPath = null;
            formalGradeBaseline = null;
            gradingPreview = null;
            gradingPreviewWork = null;
            gradingPage.Text = "Grading";
        }

        private void ClearPreviewGrading()
        {
            RestoreFormalGrading();
            gradingDirectory.Clear();
            gradingKey.Clear();
            ShowImportedAnswers(new ImportResult(), null, null, null);
        }

        private static ImportResult ReadAnswers(string directory, string keyPath, string source, out Exam notes)
        {
            var next = Teacher.Import(directory, keyPath);
            notes = null;
            if (File.Exists(source))
            {
                try { notes = ReadGradingDraft(source); }
                catch (Exception ex) { next.Messages.Add("Teacher copy - " + ex.Message); }
            }
            return next;
        }

        private void ShowImportedAnswers(ImportResult next, Exam notes, string directory, string keyPath)
        {
            var selected = SelectedAnswer();
            bool sameSource = SamePath(directory, importedDirectory) && SamePath(keyPath, importedKey);
            bool includeNotes = sameSource && reviewNotes.Checked;
            imported = next;
            importedDirectory = directory;
            importedKey = keyPath;
            if (!sameSource || !gradingDraftIsManual)
            {
                gradingDraft = notes;
                gradingDraftIsManual = false;
            }
            RefreshReviewNotesOption();
            reviewNotes.Checked = reviewNotes.Enabled && includeNotes;
            renderingGrades = true;
            try
            {
                gradingAttempts.Items.Clear();
                foreach (var answer in imported.Answers)
                {
                    var identity = String.Join(" · ", answer.Paper.Fields.Where(f => answer.Identity.ContainsKey(f.Id))
                        .Select(f => answer.Identity[f.Id]).Where(value => !String.IsNullOrWhiteSpace(value)));
                    gradingAttempts.Items.Add((identity.Length == 0 ? "No identity registered" : identity) + "  ·  " + answer.Attempt);
                }
                gradingAttemptIndex = selected == null ? -1 : imported.Answers.FindIndex(answer => answer.Attempt == selected.Attempt);
                if (gradingAttemptIndex < 0 && imported.Answers.Count > 0) gradingAttemptIndex = 0;
                gradingAttempts.SelectedIndex = gradingAttemptIndex;
            }
            finally { renderingGrades = false; }
            gradingMessages.Text = EditorText("Read " + imported.Answers.Count + " submission(s)\n\n" + String.Join("\n", imported.Messages));
            ShowGradeRows();
            status.Text = "Read " + imported.Answers.Count + " submission(s); import messages: " + imported.Messages.Count + ".";
        }

        private sealed class PartReview
        {
            public Question Question { get; set; }
            public Part Part { get; set; }
            public string Key { get; set; }
        }

        private static Exam ReadGradingDraft(string path)
        {
            var source = Json.Load<Exam>(path);
            Teacher.CheckEditableDraft(source);
            return source;
        }

        private void OpenGradingDraft()
        {
            using (var dialog = new OpenFileDialog { Title = "Choose the teacher copy for these submissions", Filter = "Teacher exam (*.json)|*.json" })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                var source = ReadGradingDraft(dialog.FileName);
                if (imported.Answers.Count > 0 && imported.Answers.All(answer => answer.ExamId != source.Id))
                    throw new InvalidDataException("The teacher copy has a different ID from the imported submissions.");
                gradingDraft = source;
                gradingDraftIsManual = true;
                RefreshReviewNotesOption();
                ShowEvidence();
                status.Text = "Loaded teacher copy: " + dialog.FileName;
            }
        }

        private void ShowGradeRows()
        {
            var activePart = gradingParts.CurrentRow == null ? null : gradingParts.CurrentRow.Tag as PartReview;
            int activeColumn = gradingParts.CurrentCell == null ? 0 : gradingParts.CurrentCell.ColumnIndex;
            renderingGrades = true;
            try
            {
                gradingParts.Rows.Clear();
                var answer = SelectedAnswer();
                gradingTimeline.Text = answer == null ? "" : ExamTimeline(answer);
                if (answer != null)
                {
                    int activeRow = -1;
                    foreach (var question in answer.Paper.Questions)
                    {
                        foreach (var part in question.Parts)
                        {
                            var key = Teacher.GradeKey(answer.Attempt, question.Id, part.Id);
                            Grade grade;
                            grades.TryGetValue(key, out grade);
                            var index = gradingParts.Rows.Add(question.Id + " / " + part.Id + (question.Bonus ? " *" : ""),
                                part.Points, grade == null || !grade.Score.HasValue ? "" : grade.Score.Value.ToString(CultureInfo.CurrentCulture),
                                grade == null ? "" : grade.Comment);
                            gradingParts.Rows[index].Tag = new PartReview { Question = question, Part = part, Key = key };
                            if (activePart != null && activePart.Key == key) activeRow = index;
                        }
                    }
                    if (gradingParts.Rows.Count > 0)
                        gradingParts.CurrentCell = activeRow < 0 ? gradingParts.Rows[0].Cells[0] : gradingParts.Rows[activeRow].Cells[activeColumn];
                }
            }
            finally { renderingGrades = false; }
            RefreshAttemptNavigation();
            ShowEvidence();
        }

        private void ValidateGrade(object sender, DataGridViewCellValidatingEventArgs args)
        {
            if (renderingGrades || args.RowIndex < 0 || args.ColumnIndex != 2) return;
            args.Cancel = !IsValidGrade(gradingParts.Rows[args.RowIndex], args.FormattedValue);
        }

        private bool IsValidGrade(DataGridViewRow row, object value)
        {
            var review = row.Tag as PartReview;
            if (review == null) return true;
            var text = Convert.ToString(value, CultureInfo.CurrentCulture);
            decimal score;
            var valid = String.IsNullOrWhiteSpace(text) ||
                (TryParsePoints(text, out score) && score <= review.Part.Points);
            row.ErrorText = valid ? "" : "Enter a score from 0 to " + review.Part.Points + ", or leave blank for pending." + PointFormatHint();
            if (!valid) status.Text = row.ErrorText;
            return valid;
        }

        private bool CommitGradingEdit()
        {
            var cell = gradingParts.CurrentCell;
            if (gradingParts.IsCurrentCellInEditMode && cell.ColumnIndex == 2 &&
                !IsValidGrade(cell.OwningRow, cell.EditedFormattedValue)) return false;
            return gradingParts.EndEdit();
        }

        private static string ExamTimeline(Answer answer)
        {
            var timeline = new StringBuilder();
            timeline.AppendLine("Started:  " + answer.Started);
            timeline.AppendLine("Deadline:  " + answer.Deadline);
            timeline.AppendLine("Submitted:  " + answer.Submitted + (answer.Reason == "deadline" ? "  Time expired" : "  Manual submission"));
            if (!String.IsNullOrEmpty(answer.StartedLocal)) timeline.AppendLine("Local start time:  " + answer.StartedLocal);
            if (!String.IsNullOrEmpty(answer.SubmittedLocal)) timeline.AppendLine("Local submission time:  " + answer.SubmittedLocal);
            timeline.AppendLine();
            foreach (Record record in answer.Events)
            {
                string label;
                switch (record.Kind)
                {
                    case "lifecycle": label = "Exam status"; break;
                    case "network-time": label = "Network time"; break;
                    case "clock-anomaly": label = "Clock difference"; break;
                    case "clock-evidence": label = "Local time"; break;
                    case "state-recovered": label = "Checkpoint restored"; break;
                    case "focus": label = "Exam window regained focus"; break;
                    case "blur": label = "Exam window lost focus"; break;
                    default: continue;
                }
                var detail = record.Kind == "network-time" ? Teacher.ClockReading(record) : record.Output;
                timeline.AppendLine(record.Time + "  " + label + "  " + record.Input + "  " + detail);
            }
            return timeline.ToString();
        }

        private void SetGrade(object sender, DataGridViewCellEventArgs args)
        {
            if (renderingGrades || args.RowIndex < 0 || args.ColumnIndex < 2) return;
            var row = gradingParts.Rows[args.RowIndex];
            var review = row.Tag as PartReview;
            if (review == null) return;
            var scoreText = Convert.ToString(row.Cells[2].Value, CultureInfo.CurrentCulture);
            var comment = Convert.ToString(row.Cells[3].Value, CultureInfo.CurrentCulture);
            if (String.IsNullOrWhiteSpace(scoreText) && String.IsNullOrWhiteSpace(comment))
            {
                grades.Remove(review.Key);
                return;
            }
            decimal? score = null;
            if (!String.IsNullOrWhiteSpace(scoreText))
            {
                decimal parsed;
                if (!TryParsePoints(scoreText, out parsed) || parsed > review.Part.Points) return;
                score = parsed;
            }
            grades[review.Key] = new Grade { Score = score, Comment = comment };
        }

        private void ShowEvidence()
        {
            var row = gradingParts.CurrentRow;
            var answer = SelectedAnswer();
            var review = row == null ? null : row.Tag as PartReview;
            if (answer == null || review == null)
            {
                gradingAnswer.Clear();
                gradingEvidence.Clear();
                gradingFiles.Clear();
                gradingNotes.Clear();
                return;
            }
            var question = review.Question;
            var part = review.Part;
            string text;
            answer.Text.TryGetValue(question.Id + "/" + part.Id, out text);
            gradingAnswer.Text = EditorText(question.Prompt + "\n\n" + part.Prompt + "\n\nStudent answer\n" + text +
                "\n\nStarted:  " + answer.Started + "\nDeadline:  " + answer.Deadline + "\nSubmitted:  " + answer.Submitted + "  " + answer.Reason);
            gradingEvidence.Text = EditorText(Teacher.Evidence(answer, question.Id));
            Scene final;
            gradingFiles.Text = answer.Scenes.TryGetValue(question.Id, out final)
                ? PrettyJson(Json.Dump(final.Files)) : "";
            var privateQuestion = gradingDraft == null || gradingDraft.Id != answer.ExamId ? null
                : gradingDraft.Questions.FirstOrDefault(x => x.Id == question.Id);
            gradingNotes.Text = EditorText(privateQuestion == null ? question.Notes : privateQuestion.Notes);
        }

        private bool CanReplaceGrades()
        {
            if (!CommitGradingEdit()) return false;
            if (!HasGradeEdits(gradeBaseline, grades)) return true;
            var subject = gradingPreview == null ? "Manual grades" : "Preview grades";
            var choice = MessageBox.Show(Form.ActiveForm ?? this, "Save current " + subject + "?", subject + " has unsaved changes",
                MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            return choice == DialogResult.No || (choice == DialogResult.Yes && SaveGrades());
        }

        private bool CanCloseFormalGrading()
        {
            if (gradingPreview == null || !HasGradeEdits(formalGradeBaseline, formalGrades)) return true;
            var choice = MessageBox.Show(this, "Save previous grades for the published exam?", "Unsaved grades for the published exam",
                MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (choice == DialogResult.No) return true;
            if (choice != DialogResult.Yes) return false;
            var path = formalGradesPath ?? selectGradePath();
            if (path == null) return false;
            formalGrades = SaveGradeFile(path, formalGrades, formalGradeBaseline, formalGradesPath == null);
            formalGradesPath = path;
            formalGradeBaseline = new Dictionary<string, Grade>(formalGrades);
            return true;
        }

        private static bool HasGradeEdits(Dictionary<string, Grade> baseline, Dictionary<string, Grade> edited)
        {
            return baseline == null ? edited.Count > 0 : Teacher.GradeUpdates(baseline, edited).Count > 0;
        }

        private string ChooseScorePath()
        {
            using (var dialog = new SaveFileDialog
            {
                Title = "Save grades to a new file", Filter = "Grading files (*.grades.json)|*.grades.json|JSON files (*.json)|*.json",
                FileName = "scores.grades.json", DefaultExt = "grades.json", AddExtension = true, OverwritePrompt = false
            })
                return dialog.ShowDialog(Form.ActiveForm ?? this) == DialogResult.OK ? dialog.FileName : null;
        }

        private static Dictionary<string, Grade> SaveGradeFile(string path, Dictionary<string, Grade> edited,
            Dictionary<string, Grade> baseline, bool newFile)
        {
            if (newFile)
            {
                Teacher.SaveNewGrades(path, edited);
                return edited;
            }
            var original = baseline ?? new Dictionary<string, Grade>();
            int changed;
            return Teacher.MergeGrades(path, original, Teacher.GradeUpdates(original, edited), baseline == null, out changed);
        }

        private bool SaveGrades(bool saveAs = false)
        {
            if (!CommitGradingEdit()) return false;
            bool newFile = saveAs || gradesPath == null;
            var path = newFile ? selectGradePath() : gradesPath;
            if (path == null) return false;
            using (var lease = gradingPreview == null ? null : ManagedPreview.Open(gradingPreview.Id, gradingPreviewWork))
                grades = SaveGradeFile(path, grades, gradeBaseline, newFile);
            gradesPath = path;
            gradeBaseline = new Dictionary<string, Grade>(grades);
            ShowGradeRows();
            status.Text = "Saved grades: " + gradesPath;
            return true;
        }

        private void OpenGrades()
        {
            if (gradingPreview != null)
            {
                if (!CanReplaceGrades()) return;
                using (var lease = ManagedPreview.Open(gradingPreview.Id, gradingPreviewWork))
                {
                    if (!File.Exists(gradesPath))
                    {
                        status.Text = "No grades have been saved for this preview.";
                        return;
                    }
                    ShowSavedGrades(gradesPath);
                }
                return;
            }
            using (var dialog = new OpenFileDialog
            {
                Title = "Open grading file", Filter = "Grading files (*.grades.json)|*.grades.json|JSON files (*.json)|*.json"
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK || !CanReplaceGrades()) return;
                ShowSavedGrades(dialog.FileName);
            }
        }

        private void ShowSavedGrades(string path)
        {
            grades = Teacher.OpenGrades(path);
            gradesPath = path;
            gradeBaseline = new Dictionary<string, Grade>(grades);
            ShowGradeRows();
            status.Text = "Opened grades: " + gradesPath;
        }

        private void RefreshReviewNotesOption()
        {
            reviewNotes.Checked = false;
            reviewNotes.Enabled = gradingDraft != null && imported.Answers.Count > 0 &&
                Teacher.ReviewRubricMatches(gradingDraft, imported.Answers);
        }

        private void ExportReadableAnswers()
        {
            if (!LoadAnswers()) return;
            if (imported.Answers.Count == 0)
            {
                status.Text = "Read 0 submissions; import messages: " + imported.Messages.Count + ". No submissions to export.";
                return;
            }
            var rubric = reviewNotes.Checked ? gradingDraft : null;
            reviewNotes.Checked = false;
            var folder = gradingPreview == null ? selectReviewFolder() : gradingPreview.ReadableReports;
            if (folder == null) return;
            UseWaitCursor = true;
            try
            {
                using (var lease = gradingPreview == null ? null : ManagedPreview.Open(gradingPreview.Id, gradingPreviewWork))
                {
                    var files = Teacher.ExportReview(imported.Answers, folder, rubric);
                    status.Text = "Exported: " + files.Count + " readable report(s); import messages: " + imported.Messages.Count + " · " + folder;
                }
            }
            finally { UseWaitCursor = false; }
        }

        private void ExportGrades()
        {
            if (imported.Answers.Count == 0) throw new InvalidOperationException("Import submissions first.");
            if (!CommitGradingEdit()) return;
            var target = gradingPreview == null ? ChooseFolder("Choose an export directory for scores and evidence") : gradingPreview.Reports;
            if (target == null) return;
            var run = Teacher.GradingRunDirectory(target);
            using (var lease = gradingPreview == null ? null : ManagedPreview.Open(gradingPreview.Id, gradingPreviewWork))
            {
                Teacher.Export(imported.Answers, run, grades);
            }
            status.Text = "Exported scores and evidence: " + run;
            MessageBox.Show(this, run, "Scores and evidence exported", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private static FlowLayoutPanel Bar()
        {
            return new FlowLayoutPanel
            {
                Dock = DockStyle.Fill, WrapContents = false, AutoScroll = true,
                Padding = new Padding(5, 3, 5, 1), Margin = Padding.Empty
            };
        }

        private Button ActionButton(string title, Action action, bool primary = false)
        {
            var button = new Button
            {
                Text = title, AutoSize = true, MinimumSize = new Size(72, 33), FlatStyle = FlatStyle.Flat,
                Margin = new Padding(4, 3, 3, 3), Padding = new Padding(6, 0, 6, 0),
                BackColor = primary ? Accent : Color.White, ForeColor = primary ? Color.White : Ink,
                UseVisualStyleBackColor = false
            };
            button.FlatAppearance.BorderColor = primary ? Accent : Color.FromArgb(187, 204, 204);
            button.Click += delegate { Perform(action); };
            return button;
        }

        private void Perform(Action action)
        {
            try { action(); }
            catch (Exception ex)
            {
                status.Text = ex.Message;
                MessageBox.Show(Form.ActiveForm ?? this, ex.Message, "Operation incomplete", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private static TextBox TextField(bool multiline = false, bool readOnly = false)
        {
            return new TextBox
            {
                Dock = DockStyle.Fill, Multiline = multiline, ReadOnly = readOnly, BorderStyle = BorderStyle.FixedSingle,
                BackColor = Color.White, ForeColor = Ink,
                ScrollBars = multiline ? ScrollBars.Both : ScrollBars.None,
                WordWrap = !multiline, Margin = new Padding(3, 4, 7, 4)
            };
        }

        private static Label Caption(string value)
        {
            return new Label { Text = value, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
        }

        private static TableLayoutPanel Stack()
        {
            return new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Margin = Padding.Empty, Padding = new Padding(8) };
        }

        private static void AddRow(TableLayoutPanel panel, Control control, float height, bool stretch = false)
        {
            var row = panel.RowCount++;
            panel.RowStyles.Add(new RowStyle(stretch ? SizeType.Percent : SizeType.Absolute, height));
            panel.Controls.Add(control, 0, row);
        }

        private static TableLayoutPanel Fields()
        {
            var fields = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(10), Margin = Padding.Empty,
                AutoScroll = true, BackColor = Color.White
            };
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 180));
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            return fields;
        }

        private static void AddField(TableLayoutPanel fields, string label, Control field, float height = 36)
        {
            var row = fields.RowCount++;
            fields.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            fields.Controls.Add(Caption(label), 0, row);
            fields.Controls.Add(field, 1, row);
        }

        private static DataGridView Grid()
        {
            return new DataGridView
            {
                Dock = DockStyle.Fill, BackgroundColor = Color.White, BorderStyle = BorderStyle.FixedSingle,
                RowHeadersVisible = false, AutoGenerateColumns = false, AllowUserToResizeRows = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false
            };
        }

        private static DataGridViewTextBoxColumn Column(string heading, string property = null, int weight = 100)
        {
            return new DataGridViewTextBoxColumn
            {
                HeaderText = heading, DataPropertyName = property ?? String.Empty, FillWeight = weight,
                SortMode = DataGridViewColumnSortMode.NotSortable
            };
        }

        private static SplitContainer TwoPanes(int width)
        {
            var split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1, Size = new Size(880, 500) };
            split.Panel1MinSize = 180;
            split.Panel2MinSize = 335;
            split.SplitterDistance = width;
            return split;
        }

        private void AddPage(string title, Control panel)
        {
            var tab = new TabPage(title) { BackColor = Paper };
            tab.Controls.Add(panel);
            pages.TabPages.Add(tab);
        }
    }
}
