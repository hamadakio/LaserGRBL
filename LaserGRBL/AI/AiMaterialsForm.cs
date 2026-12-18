using LaserGRBL.RasterConverter;
using LaserGRBL.UserControls;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace LaserGRBL.AI
{
    public class AiMaterialsForm : Form
    {
        private readonly AiMaterialLibrary mLibrary;
        private List<AiMaterialPreset> mCurrentList = new List<AiMaterialPreset>();
        private AiMaterialPreset mSelected;

        private TextBox txtSearch;
        private ListBox lstMaterials;

        private TextBox txtName;
        private TextBox txtCategory;
        private NumericUpDown numThickness;
        private TextBox txtLaserTag;

        private NumericUpDown numEngSpeed;
        private NumericUpDown numEngMinPower;
        private NumericUpDown numEngMaxPower;
        private ComboBox cbEngMode;
        private ComboBox cbEngTool;
        private NumericUpDown numEngQuality;

        private NumericUpDown numCutSpeed;
        private NumericUpDown numCutPower;
        private NumericUpDown numCutPasses;
        private ComboBox cbCutMode;
        private NumericUpDown numCutZStep;
        private CheckBox chkCutAir;

        private TextBox txtNotes;
        private Label lblSourceBadge;

        private Button btnNew;
        private Button btnDuplicate;
        private Button btnSave;
        private Button btnDelete;
        private Button btnImport;
        private Button btnExport;
        private Button btnClose;

        public AiMaterialsForm(AiMaterialLibrary library)
        {
            mLibrary = library ?? new AiMaterialLibrary();
            InitializeComponent();
            ApplyTheme();
            RefreshList();
        }

        public static void ShowMaterialsDialog(IWin32Window owner, AiMaterialLibrary library)
        {
            using (AiMaterialsForm f = new AiMaterialsForm(library))
                f.ShowDialog(owner);
        }

        private void InitializeComponent()
        {
            Text = "Biblioteca de Materiais da IA (Gravação e Corte)";
            Size = new Size(760, 560);
            MinimumSize = new Size(740, 540);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            ShowIcon = false;

            // Left search & list
            txtSearch = new TextBox { Location = new Point(14, 14), Width = 240 };
            txtSearch.TextChanged += (s, e) => RefreshList();

            lstMaterials = new ListBox { Location = new Point(14, 44), Size = new Size(240, 420) };
            lstMaterials.SelectedIndexChanged += LstMaterials_SelectedIndexChanged;

            // Right editor panel
            int rx = 270;
            int y = 14;

            lblSourceBadge = new Label { Location = new Point(rx, y), Size = new Size(460, 20), Font = new Font("Segoe UI", 8.5f, FontStyle.Bold) };
            Controls.Add(lblSourceBadge);

            y += 24;
            Controls.Add(new Label { Text = "Nome:", Location = new Point(rx, y + 3), AutoSize = true });
            txtName = new TextBox { Location = new Point(rx + 85, y), Width = 200 };
            Controls.Add(new Label { Text = "Categoria:", Location = new Point(rx + 295, y + 3), AutoSize = true });
            txtCategory = new TextBox { Location = new Point(rx + 365, y), Width = 100 };

            y += 30;
            Controls.Add(new Label { Text = "Espessura (mm):", Location = new Point(rx, y + 3), AutoSize = true });
            numThickness = new NumericUpDown { Location = new Point(rx + 105, y), Width = 75, DecimalPlaces = 1, Minimum = 0, Maximum = 100 };
            Controls.Add(new Label { Text = "Perfil Laser:", Location = new Point(rx + 195, y + 3), AutoSize = true });
            txtLaserTag = new TextBox { Location = new Point(rx + 275, y), Width = 190 };

            // Group Engraving
            GroupBox gbEng = new GroupBox { Text = "Parâmetros de Gravação", Location = new Point(rx, y + 34), Size = new Size(465, 130) };
            gbEng.Controls.Add(new Label { Text = "Velocidade (mm/min):", Location = new Point(12, 26), AutoSize = true });
            numEngSpeed = new NumericUpDown { Location = new Point(145, 23), Width = 80, Minimum = 1, Maximum = 50000, Increment = 100 };

            gbEng.Controls.Add(new Label { Text = "Potência (%):", Location = new Point(240, 26), AutoSize = true });
            numEngMinPower = new NumericUpDown { Location = new Point(325, 23), Width = 55, Minimum = 0, Maximum = 100 };
            gbEng.Controls.Add(new Label { Text = "a", Location = new Point(385, 26), AutoSize = true });
            numEngMaxPower = new NumericUpDown { Location = new Point(400, 23), Width = 55, Minimum = 1, Maximum = 100 };

            gbEng.Controls.Add(new Label { Text = "Modo Laser:", Location = new Point(12, 58), AutoSize = true });
            cbEngMode = new ComboBox { Location = new Point(145, 55), Width = 80, DropDownStyle = ComboBoxStyle.DropDownList };
            cbEngMode.Items.AddRange(new object[] { "M4", "M3" });

            gbEng.Controls.Add(new Label { Text = "Qualidade (l/mm):", Location = new Point(240, 58), AutoSize = true });
            numEngQuality = new NumericUpDown { Location = new Point(375, 55), Width = 80, DecimalPlaces = 1, Minimum = 1, Maximum = 20, Value = 8 };

            gbEng.Controls.Add(new Label { Text = "Ferramenta Imagem:", Location = new Point(12, 92), AutoSize = true });
            cbEngTool = new ComboBox { Location = new Point(145, 89), Width = 180, DropDownStyle = ComboBoxStyle.DropDownList };
            foreach (ImageProcessor.Tool t in Enum.GetValues(typeof(ImageProcessor.Tool)))
                cbEngTool.Items.Add(t.ToString());

            gbEng.Controls.AddRange(new Control[] { numEngSpeed, numEngMinPower, numEngMaxPower, cbEngMode, numEngQuality, cbEngTool });

            // Group Cutting
            GroupBox gbCut = new GroupBox { Text = "Parâmetros de Corte", Location = new Point(rx, y + 172), Size = new Size(465, 130) };
            gbCut.Controls.Add(new Label { Text = "Velocidade (mm/min):", Location = new Point(12, 26), AutoSize = true });
            numCutSpeed = new NumericUpDown { Location = new Point(145, 23), Width = 80, Minimum = 1, Maximum = 50000, Increment = 20 };

            gbCut.Controls.Add(new Label { Text = "Potência (%):", Location = new Point(240, 26), AutoSize = true });
            numCutPower = new NumericUpDown { Location = new Point(375, 23), Width = 80, Minimum = 0, Maximum = 100 };

            gbCut.Controls.Add(new Label { Text = "Passadas:", Location = new Point(12, 58), AutoSize = true });
            numCutPasses = new NumericUpDown { Location = new Point(145, 55), Width = 80, Minimum = 0, Maximum = 99 };

            gbCut.Controls.Add(new Label { Text = "Modo Laser:", Location = new Point(240, 58), AutoSize = true });
            cbCutMode = new ComboBox { Location = new Point(375, 55), Width = 80, DropDownStyle = ComboBoxStyle.DropDownList };
            cbCutMode.Items.AddRange(new object[] { "M3", "M4" });

            gbCut.Controls.Add(new Label { Text = "Passo Z (mm):", Location = new Point(12, 92), AutoSize = true });
            numCutZStep = new NumericUpDown { Location = new Point(145, 89), Width = 80, DecimalPlaces = 2, Increment = 0.5m, Minimum = 0, Maximum = 20 };

            chkCutAir = new CheckBox { Text = "Air Assist (M8/M9)", Location = new Point(240, 91), AutoSize = true };

            gbCut.Controls.AddRange(new Control[] { numCutSpeed, numCutPower, numCutPasses, cbCutMode, numCutZStep, chkCutAir });

            // Notes
            Controls.Add(new Label { Text = "Observações / Dicas:", Location = new Point(rx, y + 310), AutoSize = true });
            txtNotes = new TextBox { Location = new Point(rx, y + 330), Size = new Size(465, 65), Multiline = true, ScrollBars = ScrollBars.Vertical };

            // Bottom buttons
            int by = 478;
            btnNew = new Button { Text = "Novo", Location = new Point(14, by), Size = new Size(76, 30), FlatStyle = FlatStyle.Flat };
            btnNew.Click += BtnNew_Click;

            btnDuplicate = new Button { Text = "Duplicar", Location = new Point(96, by), Size = new Size(80, 30), FlatStyle = FlatStyle.Flat };
            btnDuplicate.Click += BtnDuplicate_Click;

            btnDelete = new Button { Text = "Excluir", Location = new Point(182, by), Size = new Size(72, 30), FlatStyle = FlatStyle.Flat };
            btnDelete.Click += BtnDelete_Click;

            btnImport = new Button { Text = "Importar", Location = new Point(270, by), Size = new Size(84, 30), FlatStyle = FlatStyle.Flat };
            btnImport.Click += BtnImport_Click;

            btnExport = new Button { Text = "Exportar", Location = new Point(360, by), Size = new Size(84, 30), FlatStyle = FlatStyle.Flat };
            btnExport.Click += BtnExport_Click;

            btnSave = new Button { Text = "Salvar Preset", Location = new Point(530, by), Size = new Size(110, 30), FlatStyle = FlatStyle.Flat };
            btnSave.Click += BtnSave_Click;

            btnClose = new Button { Text = "Fechar", Location = new Point(646, by), Size = new Size(88, 30), FlatStyle = FlatStyle.Flat, DialogResult = DialogResult.OK };

            Controls.AddRange(new Control[]
            {
                txtSearch, lstMaterials, txtName, txtCategory, numThickness, txtLaserTag,
                gbEng, gbCut, txtNotes,
                btnNew, btnDuplicate, btnDelete, btnImport, btnExport, btnSave, btnClose
            });
            CancelButton = btnClose;
        }

        private void ApplyTheme()
        {
            BackColor = ColorScheme.FormBackColor;
            ForeColor = ColorScheme.FormForeColor;
            ThemeMgr.SetTheme(this, true);

            btnSave.BackColor = ColorScheme.PressedButtons;
            btnSave.ForeColor = Color.White;

            Button[] secondary = new[] { btnNew, btnDuplicate, btnDelete, btnImport, btnExport, btnClose };
            foreach (Button b in secondary)
            {
                b.BackColor = ColorScheme.FormButtonsColor;
                b.ForeColor = ColorScheme.FormForeColor;
            }
        }

        private void RefreshList(string selectId = null)
        {
            mCurrentList = mLibrary.Search(txtSearch.Text);
            lstMaterials.BeginUpdate();
            lstMaterials.Items.Clear();
            int idxToSelect = 0;
            for (int i = 0; i < mCurrentList.Count; i++)
            {
                lstMaterials.Items.Add(mCurrentList[i]);
                if (!string.IsNullOrEmpty(selectId) && string.Equals(mCurrentList[i].Id, selectId, StringComparison.OrdinalIgnoreCase))
                    idxToSelect = i;
            }
            lstMaterials.EndUpdate();

            if (lstMaterials.Items.Count > 0)
                lstMaterials.SelectedIndex = idxToSelect;
        }

        private void LstMaterials_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (lstMaterials.SelectedIndex < 0 || lstMaterials.SelectedIndex >= mCurrentList.Count)
                return;

            BindPreset(mCurrentList[lstMaterials.SelectedIndex]);
        }

        private void BindPreset(AiMaterialPreset p)
        {
            mSelected = p.Clone();
            lblSourceBadge.Text = p.IsFromMaterialDb
                ? "Origem: MaterialDB do LaserGRBL (duplique para editar como preset IA)"
                : "Origem: Biblioteca IA Editável";

            txtName.Text = p.Name;
            txtCategory.Text = p.Category;
            numThickness.Value = (decimal)Math.Max(0, Math.Min(100, p.ThicknessMm));
            txtLaserTag.Text = p.LaserProfileTag;

            numEngSpeed.Value = Math.Max(1, Math.Min(50000, p.EngraveSpeedMmMin));
            numEngMinPower.Value = Math.Max(0, Math.Min(100, p.EngraveMinPowerPercent));
            numEngMaxPower.Value = Math.Max(1, Math.Min(100, p.EngraveMaxPowerPercent));
            cbEngMode.SelectedItem = p.EngraveLaserMode == "M3" ? "M3" : "M4";
            cbEngTool.SelectedItem = p.EngraveTool.ToString();
            numEngQuality.Value = (decimal)Math.Max(1.0, Math.Min(20.0, p.QualityLinesPerMm));

            numCutSpeed.Value = Math.Max(1, Math.Min(50000, p.CutSpeedMmMin));
            numCutPower.Value = Math.Max(0, Math.Min(100, p.CutPowerPercent));
            numCutPasses.Value = Math.Max(0, Math.Min(99, p.CutPasses));
            cbCutMode.SelectedItem = p.CutLaserMode == "M4" ? "M4" : "M3";
            numCutZStep.Value = (decimal)Math.Max(0, Math.Min(20, p.CutZStepMm));
            chkCutAir.Checked = p.CutAirAssist;

            txtNotes.Text = p.Notes ?? string.Empty;
            btnDelete.Enabled = !p.IsFromMaterialDb;
        }

        private AiMaterialPreset ReadEditorFields(bool newId)
        {
            AiMaterialPreset p = mSelected != null && !newId ? mSelected.Clone() : new AiMaterialPreset();
            if (newId || p.IsFromMaterialDb)
                p.Id = Guid.NewGuid().ToString("N");

            p.IsFromMaterialDb = false;
            p.Name = txtName.Text.Trim();
            p.Category = txtCategory.Text.Trim();
            p.ThicknessMm = (double)numThickness.Value;
            p.LaserProfileTag = txtLaserTag.Text.Trim();

            p.EngraveSpeedMmMin = (int)numEngSpeed.Value;
            p.EngraveMinPowerPercent = (int)numEngMinPower.Value;
            p.EngraveMaxPowerPercent = (int)numEngMaxPower.Value;
            p.EngraveLaserMode = Convert.ToString(cbEngMode.SelectedItem) ?? "M4";
            ImageProcessor.Tool t;
            if (Enum.TryParse<ImageProcessor.Tool>(Convert.ToString(cbEngTool.SelectedItem), out t))
                p.EngraveTool = t;
            p.QualityLinesPerMm = (double)numEngQuality.Value;

            p.CutSpeedMmMin = (int)numCutSpeed.Value;
            p.CutPowerPercent = (int)numCutPower.Value;
            p.CutPasses = (int)numCutPasses.Value;
            p.CutLaserMode = Convert.ToString(cbCutMode.SelectedItem) ?? "M3";
            p.CutZStepMm = (double)numCutZStep.Value;
            p.CutAirAssist = chkCutAir.Checked;
            p.Notes = txtNotes.Text.Trim();
            p.ValidateAndClamp();
            return p;
        }

        private void BtnNew_Click(object sender, EventArgs e)
        {
            BindPreset(new AiMaterialPreset { Name = "Novo Material", Category = "Madeira", ThicknessMm = 3.0 });
        }

        private void BtnDuplicate_Click(object sender, EventArgs e)
        {
            AiMaterialPreset copy = ReadEditorFields(true);
            copy.Name = copy.Name + " (Cópia)";
            AiMaterialPreset saved = mLibrary.Upsert(copy);
            RefreshList(saved.Id);
        }

        private void BtnSave_Click(object sender, EventArgs e)
        {
            AiMaterialPreset edited = ReadEditorFields(false);
            AiMaterialPreset saved = mLibrary.Upsert(edited);
            RefreshList(saved.Id);
        }

        private void BtnDelete_Click(object sender, EventArgs e)
        {
            if (mSelected == null || mSelected.IsFromMaterialDb)
                return;

            if (MessageBox.Show(this, "Excluir o preset '" + mSelected.Name + "'?", "Materiais IA", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                mLibrary.Delete(mSelected.Id);
                RefreshList();
            }
        }

        private void BtnImport_Click(object sender, EventArgs e)
        {
            using (OpenFileDialog ofd = new OpenFileDialog { Filter = "JSON Materiais (*.json)|*.json" })
            {
                if (ofd.ShowDialog(this) == DialogResult.OK)
                {
                    int n = mLibrary.ImportJson(File.ReadAllText(ofd.FileName, Encoding.UTF8));
                    RefreshList();
                    MessageBox.Show(this, n + " material(is) importado(s).", "Importar Materiais", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
        }

        private void BtnExport_Click(object sender, EventArgs e)
        {
            using (SaveFileDialog sfd = new SaveFileDialog { Filter = "JSON Materiais (*.json)|*.json", FileName = "AiMaterials.json" })
            {
                if (sfd.ShowDialog(this) == DialogResult.OK)
                {
                    File.WriteAllText(sfd.FileName, mLibrary.ExportJson(), Encoding.UTF8);
                    MessageBox.Show(this, "Materiais exportados com sucesso.", "Exportar Materiais", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
        }
    }
}
