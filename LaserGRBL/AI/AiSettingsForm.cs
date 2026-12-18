using LaserGRBL.UserControls;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace LaserGRBL.AI
{
    public class AiSettingsForm : Form
    {
        private readonly AiSettings mWorking;
        private readonly IAiProviderClient mClient;
        private CancellationTokenSource mCts;

        private TabControl tabs;
        private ComboBox cbProvider;
        private ComboBox cbBasePreset;
        private TextBox txtBaseUrl;
        private TextBox txtApiKey;
        private Button btnToggleKey;
        private ComboBox cbModel;
        private Button btnFetchModels;
        private Button btnTestConnection;
        private CheckBox chkVision;
        private NumericUpDown numTemperature;
        private Label lblStatus;

        private TextBox txtMachineName;
        private ComboBox cbLaserType;
        private NumericUpDown numWatts;
        private CheckBox chkAirAssist;
        private NumericUpDown numFrameSpeed;
        private NumericUpDown numFramePower;
        private NumericUpDown numFrameLoops;

        private Button btnSave;
        private Button btnCancel;

        private bool mSuppressEvents = false;

        public AiSettings ResultingSettings { get; private set; }

        public AiSettingsForm(AiSettings currentSettings, IAiProviderClient client = null)
        {
            mWorking = (currentSettings ?? AiSettings.Load()).Clone();
            mClient = client ?? new AiProviderClient();
            InitializeComponent();
            ApplyTheme();
            BindFromSettings();
        }

        public static bool ShowSettingsDialog(IWin32Window owner, AiSettings currentSettings, out AiSettings updated)
        {
            using (AiSettingsForm f = new AiSettingsForm(currentSettings))
            {
                if (f.ShowDialog(owner) == DialogResult.OK)
                {
                    updated = f.ResultingSettings;
                    return true;
                }
            }
            updated = currentSettings;
            return false;
        }

        private void InitializeComponent()
        {
            Text = "Configurações de Inteligência Artificial e Perfil do Laser";
            Size = new Size(560, 470);
            MinimumSize = new Size(540, 450);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            ShowIcon = false;

            tabs = new TabControl();
            tabs.Location = new Point(12, 12);
            tabs.Size = new Size(520, 365);

            TabPage tabApi = new TabPage("Provedor e Modelo de IA");
            TabPage tabLaser = new TabPage("Perfil do Laser e Enquadramento");
            tabs.TabPages.Add(tabApi);
            tabs.TabPages.Add(tabLaser);

            // --- Tab 1: API & Model ---
            int y = 18;
            tabApi.Controls.Add(new Label { Text = "Provedor de IA:", Location = new Point(14, y + 3), AutoSize = true });
            cbProvider = new ComboBox
            {
                Location = new Point(145, y),
                Width = 345,
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            cbProvider.Items.Add("OpenAI (GPT-4o / GPT-4.1)");
            cbProvider.Items.Add("Google Gemini");
            cbProvider.Items.Add("Anthropic Claude");
            cbProvider.Items.Add("Compatível com OpenAI (OpenRouter / Groq / Ollama / LM Studio)");
            cbProvider.SelectedIndexChanged += CbProvider_SelectedIndexChanged;
            tabApi.Controls.Add(cbProvider);

            y += 34;
            tabApi.Controls.Add(new Label { Text = "Preset Endpoint:", Location = new Point(14, y + 3), AutoSize = true });
            cbBasePreset = new ComboBox
            {
                Location = new Point(145, y),
                Width = 345,
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            cbBasePreset.Items.Add("OpenRouter (https://openrouter.ai/api/v1)");
            cbBasePreset.Items.Add("Groq (https://api.groq.com/openai/v1)");
            cbBasePreset.Items.Add("Ollama Local (http://localhost:11434/v1)");
            cbBasePreset.Items.Add("LM Studio Local (http://localhost:1234/v1)");
            cbBasePreset.Items.Add("Customizado");
            cbBasePreset.SelectedIndexChanged += CbBasePreset_SelectedIndexChanged;
            tabApi.Controls.Add(cbBasePreset);

            y += 34;
            tabApi.Controls.Add(new Label { Text = "URL Base API:", Location = new Point(14, y + 3), AutoSize = true });
            txtBaseUrl = new TextBox { Location = new Point(145, y), Width = 345 };
            tabApi.Controls.Add(txtBaseUrl);

            y += 34;
            tabApi.Controls.Add(new Label { Text = "Chave de API:", Location = new Point(14, y + 3), AutoSize = true });
            txtApiKey = new TextBox { Location = new Point(145, y), Width = 280, UseSystemPasswordChar = true };
            btnToggleKey = new Button { Text = "👁", Location = new Point(430, y - 1), Width = 60, Height = 24, FlatStyle = FlatStyle.Flat };
            btnToggleKey.Click += (s, e) => txtApiKey.UseSystemPasswordChar = !txtApiKey.UseSystemPasswordChar;
            tabApi.Controls.Add(txtApiKey);
            tabApi.Controls.Add(btnToggleKey);

            y += 36;
            tabApi.Controls.Add(new Label { Text = "Modelo:", Location = new Point(14, y + 3), AutoSize = true });
            cbModel = new ComboBox { Location = new Point(145, y), Width = 215, DropDownStyle = ComboBoxStyle.DropDown };
            btnFetchModels = new Button { Text = "🔄 Buscar Modelos", Location = new Point(366, y - 1), Width = 124, Height = 25, FlatStyle = FlatStyle.Flat };
            btnFetchModels.Click += BtnFetchModels_Click;
            tabApi.Controls.Add(cbModel);
            tabApi.Controls.Add(btnFetchModels);

            y += 36;
            tabApi.Controls.Add(new Label { Text = "Criatividade (Temp):", Location = new Point(14, y + 3), AutoSize = true });
            numTemperature = new NumericUpDown
            {
                Location = new Point(145, y),
                Width = 80,
                DecimalPlaces = 2,
                Increment = 0.1m,
                Minimum = 0.0m,
                Maximum = 1.5m,
                Value = 0.2m
            };
            tabApi.Controls.Add(numTemperature);

            chkVision = new CheckBox
            {
                Text = "Enviar miniatura da imagem para análise visual (Visão)",
                Location = new Point(14, y + 34),
                AutoSize = true
            };
            tabApi.Controls.Add(chkVision);

            y += 66;
            btnTestConnection = new Button { Text = "✔ Testar Conexão com API", Location = new Point(14, y), Width = 200, Height = 30, FlatStyle = FlatStyle.Flat };
            btnTestConnection.Click += BtnTestConnection_Click;
            tabApi.Controls.Add(btnTestConnection);

            lblStatus = new Label
            {
                Location = new Point(14, y + 36),
                Size = new Size(478, 44),
                Text = "As chaves são salvas criptografadas localmente para o usuário atual do Windows (DPAPI)."
            };
            tabApi.Controls.Add(lblStatus);

            // --- Tab 2: Machine Profile ---
            int ly = 20;
            tabLaser.Controls.Add(new Label { Text = "Nome da Máquina:", Location = new Point(16, ly + 3), AutoSize = true });
            txtMachineName = new TextBox { Location = new Point(195, ly), Width = 290 };
            tabLaser.Controls.Add(txtMachineName);

            ly += 36;
            tabLaser.Controls.Add(new Label { Text = "Tipo de Laser:", Location = new Point(16, ly + 3), AutoSize = true });
            cbLaserType = new ComboBox { Location = new Point(195, ly), Width = 180, DropDownStyle = ComboBoxStyle.DropDownList };
            cbLaserType.Items.Add("Diodo (Azul)");
            cbLaserType.Items.Add("CO2");
            cbLaserType.Items.Add("Fibra");
            cbLaserType.Items.Add("Infravermelho");
            tabLaser.Controls.Add(cbLaserType);

            ly += 36;
            tabLaser.Controls.Add(new Label { Text = "Potência Óptica (Watts):", Location = new Point(16, ly + 3), AutoSize = true });
            numWatts = new NumericUpDown { Location = new Point(195, ly), Width = 100, DecimalPlaces = 1, Minimum = 0.5m, Maximum = 500m, Value = 10m };
            tabLaser.Controls.Add(numWatts);

            ly += 34;
            chkAirAssist = new CheckBox { Text = "Máquina possui Air Assist controlável (M8/M9)", Location = new Point(16, ly), AutoSize = true };
            tabLaser.Controls.Add(chkAirAssist);

            ly += 38;
            tabLaser.Controls.Add(new Label { Text = "Velocidade Padrão Framing (mm/min):", Location = new Point(16, ly + 3), AutoSize = true });
            numFrameSpeed = new NumericUpDown { Location = new Point(250, ly), Width = 90, Minimum = 100, Maximum = 10000, Increment = 100, Value = 2000 };
            tabLaser.Controls.Add(numFrameSpeed);

            ly += 34;
            tabLaser.Controls.Add(new Label { Text = "Potência Guia Mira Framing (S):", Location = new Point(16, ly + 3), AutoSize = true });
            numFramePower = new NumericUpDown { Location = new Point(250, ly), Width = 90, Minimum = 0, Maximum = 50, Value = 2 };
            tabLaser.Controls.Add(numFramePower);

            ly += 34;
            tabLaser.Controls.Add(new Label { Text = "Voltas Padrão Framing:", Location = new Point(16, ly + 3), AutoSize = true });
            numFrameLoops = new NumericUpDown { Location = new Point(250, ly), Width = 90, Minimum = 1, Maximum = 10, Value = 1 };
            tabLaser.Controls.Add(numFrameLoops);

            // --- Footer buttons ---
            btnSave = new Button { Text = "Salvar", Location = new Point(342, 388), Size = new Size(92, 32), FlatStyle = FlatStyle.Flat };
            btnSave.Click += BtnSave_Click;
            btnCancel = new Button { Text = "Cancelar", Location = new Point(440, 388), Size = new Size(92, 32), FlatStyle = FlatStyle.Flat, DialogResult = DialogResult.Cancel };

            Controls.Add(tabs);
            Controls.Add(btnSave);
            Controls.Add(btnCancel);
            AcceptButton = btnSave;
            CancelButton = btnCancel;
            FormClosing += (s, e) => { if (mCts != null) mCts.Cancel(); };
        }

        private void ApplyTheme()
        {
            BackColor = ColorScheme.FormBackColor;
            ForeColor = ColorScheme.FormForeColor;
            ThemeMgr.SetTheme(this, true);

            foreach (TabPage tp in tabs.TabPages)
            {
                tp.BackColor = ColorScheme.FormBackColor;
                tp.ForeColor = ColorScheme.FormForeColor;
            }

            btnSave.BackColor = ColorScheme.PressedButtons;
            btnSave.ForeColor = Color.White;
            btnCancel.BackColor = ColorScheme.FormButtonsColor;
            btnCancel.ForeColor = ColorScheme.FormForeColor;
            btnFetchModels.BackColor = ColorScheme.FormButtonsColor;
            btnFetchModels.ForeColor = ColorScheme.FormForeColor;
            btnTestConnection.BackColor = ColorScheme.FormButtonsColor;
            btnTestConnection.ForeColor = ColorScheme.FormForeColor;
            btnToggleKey.BackColor = ColorScheme.FormButtonsColor;
            btnToggleKey.ForeColor = ColorScheme.FormForeColor;
        }

        private void BindFromSettings()
        {
            mSuppressEvents = true;
            try
            {
                cbProvider.SelectedIndex = (int)mWorking.Provider;
                LoadProviderFields(mWorking.Provider);

                chkVision.Checked = mWorking.AllowImageVision;
                numTemperature.Value = (decimal)Math.Max(0.0, Math.Min(1.5, mWorking.Temperature));

                AiMachineProfile mp = mWorking.MachineProfile ?? new AiMachineProfile();
                txtMachineName.Text = mp.MachineName;
                cbLaserType.SelectedIndex = (int)mp.LaserType;
                numWatts.Value = (decimal)Math.Max(0.5, Math.Min(500.0, mp.OpticalPowerWatts));
                chkAirAssist.Checked = mp.HasAirAssist;
                numFrameSpeed.Value = Math.Max(100, Math.Min(10000, mp.DefaultFramingSpeed));
                numFramePower.Value = Math.Max(0, Math.Min(50, mp.DefaultFramingPowerS));
                numFrameLoops.Value = Math.Max(1, Math.Min(10, mp.DefaultFramingLoops));
            }
            finally
            {
                mSuppressEvents = false;
            }
        }

        private void LoadProviderFields(AiProviderType provider)
        {
            bool isCompat = provider == AiProviderType.OpenAICompatible;
            cbBasePreset.Enabled = isCompat;
            txtBaseUrl.Enabled = isCompat;
            txtBaseUrl.Text = isCompat ? mWorking.CustomBaseUrl : AiSettings.GetDefaultBaseUrl(provider);

            if (isCompat)
            {
                string u = (mWorking.CustomBaseUrl ?? string.Empty).ToLowerInvariant();
                if (u.Contains("openrouter")) cbBasePreset.SelectedIndex = 0;
                else if (u.Contains("groq")) cbBasePreset.SelectedIndex = 1;
                else if (u.Contains("11434")) cbBasePreset.SelectedIndex = 2;
                else if (u.Contains("1234")) cbBasePreset.SelectedIndex = 3;
                else cbBasePreset.SelectedIndex = 4;
            }
            else
            {
                cbBasePreset.SelectedIndex = 4;
            }

            txtApiKey.Text = mWorking.GetApiKey(provider);
            PopulateModelCombo(AiSettings.GetFallbackModels(provider), mWorking.GetSelectedModel(provider));
        }

        private void PopulateModelCombo(List<AiModelInfo> models, string selectedModel)
        {
            cbModel.Items.Clear();
            foreach (AiModelInfo m in models)
                cbModel.Items.Add(m.Id);

            if (!string.IsNullOrWhiteSpace(selectedModel))
            {
                if (!cbModel.Items.Contains(selectedModel))
                    cbModel.Items.Insert(0, selectedModel);
                cbModel.Text = selectedModel;
            }
            else if (cbModel.Items.Count > 0)
            {
                cbModel.SelectedIndex = 0;
            }
        }

        private void PersistCurrentProviderInputsToWorking()
        {
            mWorking.Provider = (AiProviderType)Math.Max(0, cbProvider.SelectedIndex);
            if (mWorking.Provider == AiProviderType.OpenAICompatible)
                mWorking.CustomBaseUrl = txtBaseUrl.Text.Trim();

            mWorking.SetApiKey(txtApiKey.Text, mWorking.Provider);
            mWorking.SetSelectedModel(cbModel.Text.Trim(), mWorking.Provider);
            mWorking.Temperature = (double)numTemperature.Value;
            mWorking.AllowImageVision = chkVision.Checked;

            if (mWorking.MachineProfile == null)
                mWorking.MachineProfile = new AiMachineProfile();
            mWorking.MachineProfile.MachineName = txtMachineName.Text.Trim();
            mWorking.MachineProfile.LaserType = (AiLaserType)Math.Max(0, cbLaserType.SelectedIndex);
            mWorking.MachineProfile.OpticalPowerWatts = (double)numWatts.Value;
            mWorking.MachineProfile.HasAirAssist = chkAirAssist.Checked;
            mWorking.MachineProfile.DefaultFramingSpeed = (int)numFrameSpeed.Value;
            mWorking.MachineProfile.DefaultFramingPowerS = (int)numFramePower.Value;
            mWorking.MachineProfile.DefaultFramingLoops = (int)numFrameLoops.Value;
            mWorking.ValidateAndClamp();
        }

        private void CbProvider_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (mSuppressEvents) return;

            mSuppressEvents = true;
            try
            {
                // Save previous inputs before switching view
                mWorking.SetApiKey(txtApiKey.Text, mWorking.Provider);
                mWorking.SetSelectedModel(cbModel.Text.Trim(), mWorking.Provider);
                if (mWorking.Provider == AiProviderType.OpenAICompatible)
                    mWorking.CustomBaseUrl = txtBaseUrl.Text.Trim();

                AiProviderType next = (AiProviderType)Math.Max(0, cbProvider.SelectedIndex);
                mWorking.Provider = next;
                LoadProviderFields(next);
            }
            finally
            {
                mSuppressEvents = false;
            }
        }

        private void CbBasePreset_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (mSuppressEvents || cbProvider.SelectedIndex != (int)AiProviderType.OpenAICompatible)
                return;

            switch (cbBasePreset.SelectedIndex)
            {
                case 0: txtBaseUrl.Text = "https://openrouter.ai/api/v1"; break;
                case 1: txtBaseUrl.Text = "https://api.groq.com/openai/v1"; break;
                case 2: txtBaseUrl.Text = "http://localhost:11434/v1"; break;
                case 3: txtBaseUrl.Text = "http://localhost:1234/v1"; break;
            }
        }

        private async void BtnFetchModels_Click(object sender, EventArgs e)
        {
            PersistCurrentProviderInputsToWorking();
            SetBusy(true, "Buscando modelos disponíveis...");

            try
            {
                mCts = new CancellationTokenSource();
                List<AiModelInfo> models = await mClient.ListModelsAsync(mWorking, mCts.Token);
                PopulateModelCombo(models, cbModel.Text.Trim());
                lblStatus.Text = string.Format("{0} modelo(s) carregado(s) de {1}.", models.Count, mWorking.Provider);
            }
            catch (Exception ex)
            {
                lblStatus.Text = ex.Message;
                MessageBox.Show(this, ex.Message, "Buscar Modelos", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                SetBusy(false, null);
            }
        }

        private async void BtnTestConnection_Click(object sender, EventArgs e)
        {
            PersistCurrentProviderInputsToWorking();
            SetBusy(true, "Testando conexão com " + mWorking.Provider + "...");

            try
            {
                mCts = new CancellationTokenSource();
                string msg = await mClient.TestConnectionAsync(mWorking, mCts.Token);
                lblStatus.Text = msg;
                MessageBox.Show(this, msg, "Teste de Conexão IA", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                lblStatus.Text = ex.Message;
                MessageBox.Show(this, ex.Message, "Falha na Conexão IA", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                SetBusy(false, null);
            }
        }

        private void BtnSave_Click(object sender, EventArgs e)
        {
            PersistCurrentProviderInputsToWorking();
            mWorking.Save();
            ResultingSettings = mWorking.Clone();
            DialogResult = DialogResult.OK;
            Close();
        }

        private void SetBusy(bool busy, string statusText)
        {
            btnFetchModels.Enabled = !busy;
            btnTestConnection.Enabled = !busy;
            btnSave.Enabled = !busy;
            if (!string.IsNullOrEmpty(statusText))
                lblStatus.Text = statusText;
        }
    }
}
