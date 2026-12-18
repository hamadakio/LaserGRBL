using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace LaserGRBL.AI
{
    public class AiTurnResult
    {
        public string AssistantText { get; set; } = string.Empty;
        public List<string> ExecutedToolSummaries { get; set; } = new List<string>();
        public AiPendingAction PendingAction { get; set; }
    }

    public class AiAgentService
    {
        private const int MaxToolIterationsPerTurn = 8;

        private readonly IAiProviderClient mClient;
        private readonly IAiLaserWorkspace mWorkspace;
        private readonly AiMaterialLibrary mMaterials;
        private readonly AiSettings mSettings;
        private readonly AiSafetyGate mSafetyGate;
        private readonly AiToolExecutor mExecutor;
        private readonly List<AiMessage> mHistory = new List<AiMessage>();
        private readonly List<AiToolDefinition> mTools = AiToolDefinitions.GetAll();
        private bool mVisionSentForCurrentImage = false;
        private string mLastVisionImagePath = null;

        public AiPendingAction PendingAction { get; private set; }

        public event Action<AiPendingAction> PendingActionChanged;
        public event Action<string> ToolActivityLogged;

        public AiAgentService(
            IAiProviderClient client,
            IAiLaserWorkspace workspace,
            AiMaterialLibrary materials,
            AiSettings settings,
            AiSafetyGate safetyGate = null)
        {
            if (client == null) throw new ArgumentNullException("client");
            if (workspace == null) throw new ArgumentNullException("workspace");
            if (materials == null) throw new ArgumentNullException("materials");
            if (settings == null) throw new ArgumentNullException("settings");

            mClient = client;
            mWorkspace = workspace;
            mMaterials = materials;
            mSettings = settings;
            mSafetyGate = safetyGate ?? new AiSafetyGate();
            mExecutor = new AiToolExecutor(mWorkspace, mMaterials, mSettings, mSafetyGate);
        }

        public void ResetConversation()
        {
            mHistory.Clear();
            mVisionSentForCurrentImage = false;
            mLastVisionImagePath = null;
            SetPendingAction(null);
        }

        public void NotifyImageChanged(string newImagePath)
        {
            if (!string.Equals(mLastVisionImagePath, newImagePath, StringComparison.OrdinalIgnoreCase))
            {
                mVisionSentForCurrentImage = false;
                mLastVisionImagePath = newImagePath;
            }
        }

        private void SetPendingAction(AiPendingAction action)
        {
            PendingAction = action;
            if (PendingActionChanged != null)
                PendingActionChanged(action);
        }

        public async Task<AiTurnResult> SendUserMessageAsync(string userText, bool includeVision, CancellationToken ct)
        {
            string trimmed = (userText ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(trimmed))
                return new AiTurnResult();

            if (PendingAction != null)
            {
                if (IsAffirmativeReply(trimmed))
                    return await ConfirmPendingActionAsync(ct).ConfigureAwait(false);

                if (IsNegativeReply(trimmed))
                {
                    CancelPendingAction();
                    string cancelMsg = "Ação cancelada. O trabalho permanece configurado apenas no preview da mesa. Diga o que deseja ajustar.";
                    mHistory.Add(AiMessage.User(trimmed));
                    mHistory.Add(AiMessage.Assistant(cancelMsg));
                    return new AiTurnResult { AssistantText = cancelMsg };
                }

                // New unrelated instruction supersedes stale pending confirmation
                SetPendingAction(null);
            }

            string imageBase64 = null;
            if (includeVision && mSettings.AllowImageVision && !string.IsNullOrWhiteSpace(mWorkspace.ActiveImagePath) && File.Exists(mWorkspace.ActiveImagePath))
            {
                if (!mVisionSentForCurrentImage || !string.Equals(mLastVisionImagePath, mWorkspace.ActiveImagePath, StringComparison.OrdinalIgnoreCase))
                {
                    imageBase64 = AiImageJobBuilder.CreateVisionThumbnailBase64(mWorkspace.ActiveImagePath, mSettings.MaxVisionImagePx);
                    if (!string.IsNullOrEmpty(imageBase64))
                    {
                        mVisionSentForCurrentImage = true;
                        mLastVisionImagePath = mWorkspace.ActiveImagePath;
                    }
                }
            }

            mHistory.Add(AiMessage.User(trimmed, imageBase64, "image/jpeg"));
            return await RunAgentLoopAsync(ct).ConfigureAwait(false);
        }

        public async Task<AiTurnResult> ConfirmPendingActionAsync(CancellationToken ct)
        {
            AiPendingAction action = PendingAction;
            if (action == null)
                return new AiTurnResult { AssistantText = "Não há nenhuma ação física pendente de confirmação." };

            SetPendingAction(null);

            AiSafetyExecutionResult execRes = mSafetyGate.ExecuteConfirmed(action, mWorkspace);
            if (!execRes.Success)
            {
                string failMsg = "Não foi possível executar: " + execRes.Message;
                mHistory.Add(AiMessage.User("Sim, confirmo."));
                mHistory.Add(AiMessage.Assistant(failMsg));
                return new AiTurnResult
                {
                    AssistantText = failMsg,
                    ExecutedToolSummaries = new List<string> { "Bloqueio de segurança: " + execRes.Message }
                };
            }

            List<string> summaries = new List<string> { execRes.Message };

            if (action.ActionType == AiPhysicalActionType.Framing)
            {
                // Inform the AI that framing finished so it naturally offers to start the job (request_start_job)
                mHistory.Add(AiMessage.User("Sim, pode mostrar a área."));
                mHistory.Add(AiMessage.User("[SISTEMA: Enquadramento (framing) executado com sucesso na mesa. Pergunte ao usuário se o alinhamento está correto e chame request_start_job para oferecer iniciar a gravação e/ou corte.]"));
                AiTurnResult followUp = await RunAgentLoopAsync(ct).ConfigureAwait(false);
                followUp.ExecutedToolSummaries.InsertRange(0, summaries);
                return followUp;
            }

            string doneText = action.ActionType == AiPhysicalActionType.StartJob
                ? "Execução iniciada na máquina! Acompanhe o progresso na barra de status e tenha sempre supervisão durante o corte/gravação."
                : "Comando executado na máquina: " + execRes.Message;

            mHistory.Add(AiMessage.User("Sim, pode iniciar."));
            mHistory.Add(AiMessage.Assistant(doneText));

            return new AiTurnResult
            {
                AssistantText = doneText,
                ExecutedToolSummaries = summaries
            };
        }

        public void CancelPendingAction()
        {
            SetPendingAction(null);
        }

        private async Task<AiTurnResult> RunAgentLoopAsync(CancellationToken ct)
        {
            AiTurnResult turn = new AiTurnResult();

            for (int step = 0; step < MaxToolIterationsPerTurn; step++)
            {
                ct.ThrowIfCancellationRequested();

                List<AiMessage> payload = BuildPayloadMessages();
                AiChatResponse response = await mClient.ChatAsync(mSettings, payload, mTools, ct).ConfigureAwait(false);

                if (response.ToolCalls == null || response.ToolCalls.Count == 0)
                {
                    string reply = response.Text ?? string.Empty;
                    mHistory.Add(AiMessage.Assistant(reply, null, response.ProviderOrigin, response.RawProviderParts));
                    turn.AssistantText = reply;
                    turn.PendingAction = PendingAction;
                    return turn;
                }

                mHistory.Add(AiMessage.Assistant(response.Text, response.ToolCalls, response.ProviderOrigin, response.RawProviderParts));

                foreach (AiToolCall tc in response.ToolCalls)
                {
                    AiToolExecutionOutcome outcome = mExecutor.Execute(tc);
                    if (!string.IsNullOrWhiteSpace(outcome.HumanSummary))
                    {
                        turn.ExecutedToolSummaries.Add(outcome.HumanSummary);
                        if (ToolActivityLogged != null)
                            ToolActivityLogged(outcome.HumanSummary);
                    }

                    if (outcome.PendingAction != null)
                        SetPendingAction(outcome.PendingAction);

                    mHistory.Add(AiMessage.ToolResult(tc.Id, tc.Name, outcome.ResultJson));
                }
            }

            string fallback = "Concluí as configurações solicitadas na mesa. Veja o resumo e confirme se deseja prosseguir.";
            mHistory.Add(AiMessage.Assistant(fallback));
            turn.AssistantText = fallback;
            turn.PendingAction = PendingAction;
            return turn;
        }

        private List<AiMessage> BuildPayloadMessages()
        {
            List<AiMessage> list = new List<AiMessage>();
            list.Add(AiMessage.System(BuildSystemPrompt()));

            // Trim very old messages while keeping tool-call/result coherence
            int maxHistory = 30;
            int startIndex = Math.Max(0, mHistory.Count - maxHistory);
            while (startIndex < mHistory.Count && mHistory[startIndex].Role != "user")
                startIndex++;

            for (int i = startIndex; i < mHistory.Count; i++)
                list.Add(mHistory[i]);

            return list;
        }

        private string BuildSystemPrompt()
        {
            AiMachineProfile mp = mSettings.MachineProfile ?? new AiMachineProfile();
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("Você é o Assistente Inteligente integrado ao LaserGRBL. Responda sempre em português do Brasil, de forma clara, objetiva e segura.");
            sb.AppendLine();
            sb.AppendLine("PERFIL DO LASER E MESA:");
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "- Máquina: {0} | Tipo: {1} | Potência óptica: {2:0.#} W | Air Assist: {3}",
                mp.MachineName, mp.LaserType, mp.OpticalPowerWatts, mp.HasAirAssist ? "Sim" : "Não"));
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "- Área útil da mesa: {0:0} x {1:0} mm | MaxPWM (S máximo): {2} | Conectado: {3} ({4})",
                mWorkspace.BedWidthMm, mWorkspace.BedHeightMm, mWorkspace.MaxPwm, mWorkspace.IsConnected ? "Sim" : "Não", mWorkspace.MachineStatusText));

            if (!string.IsNullOrWhiteSpace(mWorkspace.ActiveImagePath) && File.Exists(mWorkspace.ActiveImagePath))
            {
                var px = AiImageJobBuilder.GetImagePixelDimensions(mWorkspace.ActiveImagePath);
                sb.AppendLine(string.Format("- Imagem ativa selecionada: {0} ({1}x{2} px)",
                    Path.GetFileName(mWorkspace.ActiveImagePath), px.Width, px.Height));
            }
            else
            {
                sb.AppendLine("- Nenhuma imagem raster carregada no momento.");
            }

            sb.AppendLine();
            sb.AppendLine("REGRAS OPERACIONAIS E DE SEGURANÇA:");
            sb.AppendLine("1. Quando o usuário citar um material (ex: 'MDF 3mm', 'compensado', 'acrílico', 'couro'), chame 'list_materials' primeiro para consultar os parâmetros recomendados, e adapte ou use exatamente os valores informados pelo usuário se ele especificar velocidades/potências.");
            sb.AppendLine("2. Para gravar uma imagem e cortar em volta dela: primeiro chame 'configure_image_engraving' (ex: M4 para gravação, velocidade e potência adequadas) e depois 'configure_cut_around' (ex: Rectangle com margin_mm=0 quando quiser 'do tamanho da imagem', ou margem positiva quando quiser folga, modo M3 para corte).");
            sb.AppendLine("3. Explique claramente ao usuário que a ordem de execução configurada é: 1º Gravação interna → 2º Corte em volta.");
            sb.AppendLine("4. NUNCA execute movimento físico ou gravação por conta própria. Após configurar um trabalho na mesa, chame 'request_framing' para oferecer mostrar a área na mesa e aguarde o usuário confirmar.");
            sb.AppendLine("5. Só chame 'request_start_job' depois que o usuário pedir para iniciar ou depois que o framing for concluído.");
            sb.AppendLine("6. Sempre informe avisos se o trabalho ultrapassar a mesa ou se o laser estiver desconectado.");

            return sb.ToString();
        }

        private static bool IsAffirmativeReply(string text)
        {
            string norm = text.Trim().ToLowerInvariant().TrimEnd('.', '!', '?');
            return norm == "sim"
                || norm == "s"
                || norm == "ok"
                || norm == "pode"
                || norm == "pode sim"
                || norm == "pode mostrar"
                || norm == "pode comecar"
                || norm == "pode começar"
                || norm == "pode iniciar"
                || norm == "confirmo"
                || norm == "confirmar"
                || norm == "vai"
                || norm == "manda"
                || norm == "executar";
        }

        private static bool IsNegativeReply(string text)
        {
            string norm = text.Trim().ToLowerInvariant().TrimEnd('.', '!', '?');
            return norm == "nao"
                || norm == "não"
                || norm == "n"
                || norm == "cancelar"
                || norm == "cancela"
                || norm == "parar"
                || norm == "abortar"
                || norm == "nao agora"
                || norm == "não agora";
        }
    }
}
