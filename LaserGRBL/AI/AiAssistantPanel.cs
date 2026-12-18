using LaserGRBL.UserControls;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace LaserGRBL.AI
{
    public class AiAssistantPanel : UserControl
    {
        private GrblCore mCore;
        private Form mParentForm;
        private AiSettings mSettings;
        private AiMaterialLibrary mMaterials;
        private IAiProviderClient mClient;
        private IAiLaserWorkspace mWorkspace;
        private AiAgentService mAgent;
        private CancellationTokenSource mTurnCts;
        private bool mIsBusy = false;

        private Panel pnlHeader;
        private Label lblTitle;
        private Label lblProviderBadge;
        private Button btnConfig;
        private Button btnMaterials;
        private Button btnClearChat;

        private Panel pnlImageCard;
        private PictureBox pbThumb;
        private Label lblImageName;
        private Label lblImageMeta;
        private Button btnOpenImage;
        private Button btnOpenManual;
        private CheckBox chkVision;

        private FlowLayoutPanel flpChips;
        private RichTextBox rtbChat;

        private Panel pnlConfirm;
        private Label lblConfirmTitle;
        private Label lblConfirmSummary;
        private Label lblConfirmWarnings;
        private Button btnConfirmAction;
        private Button btnCancelAction;

        private Panel pnlFooter;
        private TextBox txtInput;
        private Button btnSend;
        private Label lblStatus;

        public event Action<AiPendingAction> PendingActionChanged;

        public AiAssistantPanel()
        {
            mSettings = AiSettings.Load();
            mMaterials = new AiMaterialLibrary();
            mClient = new AiProviderClient();
            InitializeComponent();
            ApplyTheme();
            AppendWelcomeMessage();
            UpdateHeaderBadge();
            UpdateImageCard();
        }

        public void SetCore(GrblCore core, Form parentForm)
        {
            if (mCore != null)
                mCore.ActiveRasterImageChanged -= OnCoreActiveImageChanged;

            mCore = core;
            mParentForm = parentForm;

            if (mCore != null)
            {
                mCore.ActiveRasterImageChanged += OnCoreActiveImageChanged;
                mWorkspace = new GrblCoreWorkspaceAdapter(mCore, mParentForm);
                RebuildAgent();
            }

            UpdateImageCard();
        }

        public void ConfigureForTest(IAiLaserWorkspace workspace, IAiProviderClient client, AiSettings settings, AiMaterialLibrary library)
        {
            mWorkspace = workspace;
            mClient = client ?? new AiProviderClient();
            mSettings = settings ?? new AiSettings();
            mMaterials = library ?? mMaterials;
            RebuildAgent();
            UpdateHeaderBadge();
            UpdateImageCard();
        }

        private void RebuildAgent()
        {
            if (mWorkspace == null) return;

            if (mAgent != null)
            {
                mAgent.PendingActionChanged -= Agent_PendingActionChanged;
                mAgent.ToolActivityLogged -= Agent_ToolActivityLogged;
            }

            mAgent = new AiAgentService(mClient, mWorkspace, mMaterials, mSettings);
            mAgent.PendingActionChanged += Agent_PendingActionChanged;
            mAgent.ToolActivityLogged += Agent_ToolActivityLogged;
        }

        private void InitializeComponent()
        {
            SuspendLayout();
            Dock = DockStyle.Fill;

            // Header
            pnlHeader = new Panel { Dock = DockStyle.Top, Height = 56, Padding = new Padding(6, 4, 6, 4) };
            lblTitle = new Label
            {
                Text = "✨ Assistente IA",
                Location = new Point(6, 5),
                AutoSize = true,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
            };
            lblProviderBadge = new Label
            {
                Location = new Point(6, 28),
                Size = new Size(165, 20),
                AutoEllipsis = true,
                Font = new Font("Segoe UI", 8f, FontStyle.Regular),
                Cursor = Cursors.Hand
            };
            lblProviderBadge.Click += (s, e) => OpenSettingsDialog();

            btnClearChat = new Button
            {
                Text = "🗑",
                Size = new Size(28, 26),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 8.5f)
            };
            btnClearChat.Click += (s, e) =>
            {
                if (mAgent != null) mAgent.ResetConversation();
                rtbChat.Clear();
                AppendWelcomeMessage();
                UpdateConfirmBanner(null);
            };

            btnMaterials = new Button
            {
                Text = "📚",
                Size = new Size(28, 26),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 8.5f)
            };
            btnMaterials.Click += (s, e) => OpenMaterialsDialog();

            btnConfig = new Button
            {
                Text = "⚙ API",
                Size = new Size(56, 26),
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 8f, FontStyle.Bold)
            };
            btnConfig.Click += (s, e) => OpenSettingsDialog();

            pnlHeader.SizeChanged += (s, e) =>
            {
                int right = pnlHeader.ClientSize.Width - 6;
                btnClearChat.Location = new Point(right - btnClearChat.Width, 6);
                btnMaterials.Location = new Point(btnClearChat.Left - btnMaterials.Width - 4, 6);
                btnConfig.Location = new Point(btnMaterials.Left - btnConfig.Width - 4, 6);
                lblProviderBadge.Width = Math.Max(80, pnlHeader.ClientSize.Width - 12);
            };

            pnlHeader.Controls.AddRange(new Control[] { lblTitle, lblProviderBadge, btnConfig, btnMaterials, btnClearChat });

            // Image card
            pnlImageCard = new Panel { Dock = DockStyle.Top, Height = 74, Padding = new Padding(6) };
            pbThumb = new PictureBox
            {
                Location = new Point(6, 6),
                Size = new Size(44, 44),
                SizeMode = PictureBoxSizeMode.Zoom,
                BorderStyle = BorderStyle.FixedSingle
            };

            lblImageName = new Label
            {
                Location = new Point(56, 6),
                Size = new Size(190, 18),
                AutoEllipsis = true,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold)
            };

            lblImageMeta = new Label
            {
                Location = new Point(56, 25),
                Size = new Size(190, 16),
                AutoEllipsis = true,
                Font = new Font("Segoe UI", 7.8f)
            };

            btnOpenImage = new Button
            {
                Text = "🖼 Imagem",
                Location = new Point(56, 44),
                Size = new Size(76, 24),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 7.8f)
            };
            btnOpenImage.Click += (s, e) => PickImageForAi();

            btnOpenManual = new Button
            {
                Text = "🔧 Manual",
                Location = new Point(136, 44),
                Size = new Size(74, 24),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 7.8f)
            };
            btnOpenManual.Click += (s, e) => OpenManualImageDialog();

            chkVision = new CheckBox
            {
                Text = "Visão",
                Location = new Point(214, 46),
                AutoSize = true,
                Checked = mSettings.AllowImageVision,
                Font = new Font("Segoe UI", 7.8f)
            };
            chkVision.CheckedChanged += (s, e) =>
            {
                mSettings.AllowImageVision = chkVision.Checked;
                mSettings.Save();
            };

            pnlImageCard.SizeChanged += (s, e) =>
            {
                int w = Math.Max(100, pnlImageCard.ClientSize.Width - 64);
                lblImageName.Width = w;
                lblImageMeta.Width = w;
            };

            pnlImageCard.Controls.AddRange(new Control[] { pbThumb, lblImageName, lblImageMeta, btnOpenImage, btnOpenManual, chkVision });

            // Quick prompt chips
            flpChips = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = true,
                Padding = new Padding(4, 2, 4, 4)
            };
            AddQuickChip("MDF 3mm Gravar+Cortar", "Vou usar um painel de MDF de 3mm. Quero cortar em volta do tamanho da imagem a 180 mm/min e 98% de potência e gravar o conteúdo a 4000 mm/min e 40%.");
            AddQuickChip("Mostrar Área", "Mostre a área de trabalho na mesa (framing) para eu conferir.");
            AddQuickChip("Centralizar", "Centralize o trabalho no meio da mesa.");
            AddQuickChip("Teste Material", "Crie uma grade de teste de velocidade e potência para calibrar meu material.");

            // Contextual Confirmation Banner
            pnlConfirm = new Panel
            {
                Dock = DockStyle.Bottom,
                Visible = false,
                Height = 132,
                Padding = new Padding(8)
            };
            lblConfirmTitle = new Label
            {
                Location = new Point(8, 6),
                Size = new Size(240, 18),
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold)
            };
            lblConfirmSummary = new Label
            {
                Location = new Point(8, 25),
                Size = new Size(240, 42),
                Font = new Font("Segoe UI", 8f)
            };
            lblConfirmWarnings = new Label
            {
                Location = new Point(8, 68),
                Size = new Size(240, 22),
                Font = new Font("Segoe UI", 7.8f, FontStyle.Bold)
            };
            btnConfirmAction = new Button
            {
                Text = "✔ Confirmar",
                Location = new Point(8, 94),
                Size = new Size(124, 30),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold)
            };
            btnConfirmAction.Click += async (s, e) => await ConfirmPendingFromUiAsync();

            btnCancelAction = new Button
            {
                Text = "✕ Cancelar",
                Location = new Point(138, 94),
                Size = new Size(92, 30),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 8.5f)
            };
            btnCancelAction.Click += (s, e) =>
            {
                if (mAgent != null) mAgent.CancelPendingAction();
                AppendChatLine("Sistema", "Ação física cancelada pelo usuário.", Color.Gray);
            };

            pnlConfirm.SizeChanged += (s, e) =>
            {
                int w = Math.Max(120, pnlConfirm.ClientSize.Width - 16);
                lblConfirmTitle.Width = w;
                lblConfirmSummary.Width = w;
                lblConfirmWarnings.Width = w;
            };

            pnlConfirm.Controls.AddRange(new Control[] { lblConfirmTitle, lblConfirmSummary, lblConfirmWarnings, btnConfirmAction, btnCancelAction });

            // Input Footer
            pnlFooter = new Panel { Dock = DockStyle.Bottom, Height = 82, Padding = new Padding(6, 4, 6, 4) };
            Panel pnlInputRow = new Panel { Dock = DockStyle.Fill };

            txtInput = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ScrollBars = ScrollBars.Vertical,
                Font = new Font("Segoe UI", 9f)
            };
            txtInput.KeyDown += TxtInput_KeyDown;

            btnSend = new Button
            {
                Text = "Enviar",
                Dock = DockStyle.Right,
                Width = 64,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold)
            };
            btnSend.Click += async (s, e) => await HandleSendOrStopClickAsync();

            pnlInputRow.Controls.Add(txtInput);
            pnlInputRow.Controls.Add(btnSend);
            txtInput.BringToFront();

            lblStatus = new Label
            {
                Dock = DockStyle.Bottom,
                Height = 18,
                Text = "Pronto.",
                Font = new Font("Segoe UI", 7.8f)
            };

            pnlFooter.Controls.Add(pnlInputRow);
            pnlFooter.Controls.Add(lblStatus);

            // Chat transcript (Fill)
            rtbChat = new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                BorderStyle = BorderStyle.None,
                Font = new Font("Segoe UI", 8.8f),
                DetectUrls = false,
                WordWrap = true
            };

            // Add top/bottom panels, then bring rtbChat to front so DockStyle.Fill receives center space
            Controls.Add(rtbChat);
            Controls.Add(pnlConfirm);
            Controls.Add(pnlFooter);
            Controls.Add(flpChips);
            Controls.Add(pnlImageCard);
            Controls.Add(pnlHeader);
            rtbChat.BringToFront();

            ToolTip tt = new ToolTip();
            tt.SetToolTip(btnConfig, "Configurar Provedor, Chave de API, Modelo e Perfil do Laser");
            tt.SetToolTip(btnMaterials, "Gerenciar Biblioteca de Materiais (Gravação e Corte)");
            tt.SetToolTip(btnClearChat, "Limpar conversa e iniciar novo contexto");
            tt.SetToolTip(btnOpenImage, "Selecionar imagem para configurar pela IA");
            tt.SetToolTip(btnOpenManual, "Abrir janela manual clássica de conversão de imagem");
            tt.SetToolTip(chkVision, "Enviar miniatura da imagem para a IA analisar e sugerir modo");

            ResumeLayout(false);
        }

        private void AddQuickChip(string label, string promptText)
        {
            Button chip = new Button
            {
                Text = label,
                AutoSize = true,
                Height = 23,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 7.5f),
                Margin = new Padding(2)
            };
            chip.Click += async (s, e) =>
            {
                if (mIsBusy) return;
                txtInput.Text = promptText;
                await SendCurrentInputAsync();
            };
            flpChips.Controls.Add(chip);
        }

        public void OnColorChange()
        {
            ApplyTheme();
        }

        private void ApplyTheme()
        {
            BackColor = ColorScheme.FormBackColor;
            ForeColor = ColorScheme.FormForeColor;

            pnlHeader.BackColor = ColorScheme.FormBackColor;
            pnlImageCard.BackColor = ColorScheme.LogBackColor;
            flpChips.BackColor = ColorScheme.FormBackColor;
            pnlFooter.BackColor = ColorScheme.FormBackColor;

            rtbChat.BackColor = ColorScheme.LogBackColor;
            rtbChat.ForeColor = ColorScheme.FormForeColor;

            txtInput.BackColor = ColorScheme.LogBackColor;
            txtInput.ForeColor = ColorScheme.FormForeColor;

            lblTitle.ForeColor = ColorScheme.FormForeColor;
            lblProviderBadge.ForeColor = ColorScheme.LinkColor;
            lblImageName.ForeColor = ColorScheme.FormForeColor;
            lblImageMeta.ForeColor = ColorScheme.DisabledButtons;
            lblStatus.ForeColor = ColorScheme.DisabledButtons;

            btnSend.BackColor = ColorScheme.PressedButtons;
            btnSend.ForeColor = Color.White;
            btnSend.FlatAppearance.BorderColor = ColorScheme.PressedButtons;

            Button[] stdButtons = new[] { btnConfig, btnMaterials, btnClearChat, btnOpenImage, btnOpenManual, btnCancelAction };
            foreach (Button b in stdButtons)
            {
                b.BackColor = ColorScheme.FormButtonsColor;
                b.ForeColor = ColorScheme.FormForeColor;
                b.FlatAppearance.BorderColor = ColorScheme.ControlsBorder;
            }

            foreach (Control c in flpChips.Controls)
            {
                Button b = c as Button;
                if (b != null)
                {
                    b.BackColor = ColorScheme.FormButtonsColor;
                    b.ForeColor = ColorScheme.FormForeColor;
                    b.FlatAppearance.BorderColor = ColorScheme.ControlsBorder;
                }
            }

            pnlConfirm.BackColor = ColorScheme.DarkScheme ? Color.FromArgb(45, 52, 66) : Color.FromArgb(232, 240, 254);
            lblConfirmTitle.ForeColor = ColorScheme.FormForeColor;
            lblConfirmSummary.ForeColor = ColorScheme.FormForeColor;
            lblConfirmWarnings.ForeColor = Color.OrangeRed;

            btnConfirmAction.BackColor = Color.FromArgb(34, 139, 34);
            btnConfirmAction.ForeColor = Color.White;
            btnConfirmAction.FlatAppearance.BorderColor = Color.FromArgb(34, 139, 34);
        }

        private void AppendWelcomeMessage()
        {
            AppendChatLine(
                "Assistente IA",
                "Selecione uma imagem (botão 🖼 Imagem ou arraste para cá), configure sua chave em ⚙ API e diga o material e o que deseja gravar/cortar.\n" +
                "Exemplo: \"Vou usar MDF 3mm, corta em volta do tamanho da imagem a 180 mm/min e 98% e grava dentro a 4000 mm/min e 40%.\"",
                ColorScheme.LinkColor);
        }

        public void AttachImageAndFocus(string imagePath)
        {
            if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath))
                return;

            if (mCore != null)
                mCore.SetActiveRasterImage(imagePath, null);
            else if (mWorkspace != null)
                mWorkspace.SetActiveImage(imagePath, null);

            if (mAgent != null)
                mAgent.NotifyImageChanged(imagePath);

            UpdateImageCard();
            AppendChatLine("Sistema", "Imagem anexada: " + Path.GetFileName(imagePath) + ". Descreva o material e como deseja gravar/cortar.", Color.Gray);
            txtInput.Focus();
        }

        public void OpenSettingsDialog()
        {
            AiSettings updated;
            if (AiSettingsForm.ShowSettingsDialog(FindForm(), mSettings, out updated))
            {
                mSettings = updated;
                chkVision.Checked = mSettings.AllowImageVision;
                RebuildAgent();
                UpdateHeaderBadge();
            }
        }

        public void OpenMaterialsDialog()
        {
            AiMaterialsForm.ShowMaterialsDialog(FindForm(), mMaterials);
        }

        private void PickImageForAi()
        {
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Filter = "Imagens|*.bmp;*.png;*.jpg;*.jpeg;*.gif";
                ofd.CheckFileExists = true;
                if (ofd.ShowDialog(FindForm()) == DialogResult.OK)
                    AttachImageAndFocus(ofd.FileName);
            }
        }

        private void OpenManualImageDialog()
        {
            if (mCore == null) return;

            string activePath = mCore.ActiveRasterImagePath;
            if (!string.IsNullOrWhiteSpace(activePath) && File.Exists(activePath))
                mCore.OpenFile(activePath, false);
            else
                mCore.OpenFile(null, false);
        }

        private void OnCoreActiveImageChanged()
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(OnCoreActiveImageChanged));
                return;
            }

            if (mAgent != null && mCore != null)
                mAgent.NotifyImageChanged(mCore.ActiveRasterImagePath);

            UpdateImageCard();
        }

        private void UpdateHeaderBadge()
        {
            string key = mSettings.GetApiKey();
            bool hasKey = !string.IsNullOrWhiteSpace(key) || (mSettings.Provider == AiProviderType.OpenAICompatible && AiSettings.IsLocalEndpoint(mSettings.GetEffectiveBaseUrl()));
            string model = mSettings.GetSelectedModel();
            lblProviderBadge.Text = (hasKey ? "● " : "⚠ Sem chave · ") + mSettings.Provider + " · " + model;
        }

        private void UpdateImageCard()
        {
            string path = mWorkspace != null ? mWorkspace.ActiveImagePath : (mCore != null ? mCore.ActiveRasterImagePath : null);
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
            {
                lblImageName.Text = Path.GetFileName(path);
                Size px = AiImageJobBuilder.GetImagePixelDimensions(path);
                string meta = px.IsEmpty ? "Imagem pronta" : string.Format("{0}×{1} px", px.Width, px.Height);

                if (mWorkspace != null && mWorkspace.LoadedFile != null && mWorkspace.LoadedFile.HasCutAroundEnabled)
                    meta += " · Corte em volta ativo";

                lblImageMeta.Text = meta;

                try
                {
                    Image old = pbThumb.Image;
                    using (Image src = Image.FromFile(path))
                        pbThumb.Image = new Bitmap(src, new Size(44, 44));
                    if (old != null) old.Dispose();
                }
                catch
                {
                }
            }
            else
            {
                lblImageName.Text = "Nenhuma imagem selecionada";
                lblImageMeta.Text = "Clique em 🖼 Imagem ou arraste aqui";
                if (pbThumb.Image != null)
                {
                    pbThumb.Image.Dispose();
                    pbThumb.Image = null;
                }
            }
        }

        private void Agent_ToolActivityLogged(string summary)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action<string>(Agent_ToolActivityLogged), summary);
                return;
            }
            AppendChatLine("Ação", summary, ColorScheme.DarkScheme ? Color.LightGreen : Color.DarkGreen);
            UpdateImageCard();
        }

        private void Agent_PendingActionChanged(AiPendingAction action)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action<AiPendingAction>(Agent_PendingActionChanged), action);
                return;
            }

            UpdateConfirmBanner(action);
            if (PendingActionChanged != null)
                PendingActionChanged(action);
        }

        private void UpdateConfirmBanner(AiPendingAction action)
        {
            if (action == null)
            {
                pnlConfirm.Visible = false;
                return;
            }

            lblConfirmTitle.Text = action.Title;
            lblConfirmSummary.Text = action.Summary;
            lblConfirmWarnings.Text = action.Warnings != null && action.Warnings.Count > 0
                ? string.Join(" | ", action.Warnings)
                : "Pronto para confirmar.";

            if (action.ActionType == AiPhysicalActionType.Framing)
                btnConfirmAction.Text = "▶ Sim, Mostrar Área";
            else if (action.ActionType == AiPhysicalActionType.StartJob)
                btnConfirmAction.Text = "🔥 Sim, Iniciar Trabalho";
            else
                btnConfirmAction.Text = "✔ Sim, Executar";

            pnlConfirm.Visible = true;
        }

        private async void TxtInput_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter && !e.Shift)
            {
                e.SuppressKeyPress = true;
                e.Handled = true;
                await SendCurrentInputAsync();
            }
        }

        private async System.Threading.Tasks.Task HandleSendOrStopClickAsync()
        {
            if (mIsBusy)
            {
                if (mTurnCts != null) mTurnCts.Cancel();
                return;
            }

            await SendCurrentInputAsync();
        }

        private async System.Threading.Tasks.Task SendCurrentInputAsync()
        {
            if (mIsBusy) return;

            string text = txtInput.Text.Trim();
            if (string.IsNullOrEmpty(text))
                return;

            if (mAgent == null)
            {
                AppendChatLine("Sistema", "Workspace não inicializado.", Color.OrangeRed);
                return;
            }

            txtInput.Clear();
            AppendChatLine("Você", text, ColorScheme.DarkScheme ? Color.LightSkyBlue : Color.RoyalBlue);
            SetBusyState(true, "Consultando IA...");

            try
            {
                mTurnCts = new CancellationTokenSource();
                AiTurnResult result = await mAgent.SendUserMessageAsync(text, chkVision.Checked, mTurnCts.Token);
                if (!string.IsNullOrWhiteSpace(result.AssistantText))
                    AppendChatLine("Assistente IA", result.AssistantText, ColorScheme.FormForeColor);

                UpdateImageCard();
            }
            catch (OperationCanceledException)
            {
                AppendChatLine("Sistema", "Solicitação interrompida.", Color.Gray);
            }
            catch (Exception ex)
            {
                AppendChatLine("Erro", ex.Message, Color.OrangeRed);
            }
            finally
            {
                SetBusyState(false, "Pronto.");
            }
        }

        private async System.Threading.Tasks.Task ConfirmPendingFromUiAsync()
        {
            if (mIsBusy || mAgent == null) return;

            SetBusyState(true, "Executando confirmação...");
            try
            {
                mTurnCts = new CancellationTokenSource();
                AiTurnResult result = await mAgent.ConfirmPendingActionAsync(mTurnCts.Token);
                if (!string.IsNullOrWhiteSpace(result.AssistantText))
                    AppendChatLine("Assistente IA", result.AssistantText, ColorScheme.FormForeColor);

                UpdateImageCard();
            }
            catch (Exception ex)
            {
                AppendChatLine("Erro", ex.Message, Color.OrangeRed);
            }
            finally
            {
                SetBusyState(false, "Pronto.");
            }
        }

        private void SetBusyState(bool busy, string status)
        {
            mIsBusy = busy;
            btnSend.Text = busy ? "Parar" : "Enviar";
            btnSend.BackColor = busy ? Color.IndianRed : ColorScheme.PressedButtons;
            lblStatus.Text = status;
            btnConfirmAction.Enabled = !busy;
        }

        private void AppendChatLine(string speaker, string message, Color speakerColor)
        {
            if (rtbChat.IsDisposed) return;

            rtbChat.SelectionStart = rtbChat.TextLength;
            rtbChat.SelectionLength = 0;

            rtbChat.SelectionFont = new Font(rtbChat.Font, FontStyle.Bold);
            rtbChat.SelectionColor = speakerColor;
            rtbChat.AppendText(speaker + ": ");

            rtbChat.SelectionFont = new Font(rtbChat.Font, FontStyle.Regular);
            rtbChat.SelectionColor = ColorScheme.FormForeColor;
            rtbChat.AppendText((message ?? string.Empty).Trim() + Environment.NewLine + Environment.NewLine);

            rtbChat.SelectionStart = rtbChat.TextLength;
            rtbChat.ScrollToCaret();
        }
    }
}
