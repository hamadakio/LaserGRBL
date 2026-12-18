using LaserGRBL.LightBurn;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;

namespace LaserGRBL.AI
{
    public enum AiPhysicalActionType
    {
        Framing = 0,
        StartJob = 1,
        MachineAction = 2
    }

    public class AiPendingAction
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public AiPhysicalActionType ActionType { get; set; }
        public string Title { get; set; } = string.Empty;
        public string Summary { get; set; } = string.Empty;
        public List<string> Warnings { get; set; } = new List<string>();

        // Framing parameters
        public string FramingMode { get; set; } = "BoundingBox";
        public int FramingSpeed { get; set; } = 2000;
        public int FramingPowerS { get; set; } = 2;
        public int FramingLoops { get; set; } = 1;

        // Machine action parameters
        public AiMachineActionType MachineAction { get; set; } = AiMachineActionType.GoOrigin;
        public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    }

    public class AiSafetyExecutionResult
    {
        public bool Success { get; set; }
        public string Message { get; set; } = string.Empty;
        public string GeneratedGCode { get; set; } = string.Empty;
    }

    /// <summary>
    /// Enforces explicit user confirmation before any physical laser movement or job execution.
    /// </summary>
    public class AiSafetyGate
    {
        public AiPendingAction CreateFramingAction(
            IAiLaserWorkspace workspace,
            AiSettings settings,
            string mode,
            int? speedMmMin,
            int? guidePowerS,
            int? loops)
        {
            if (workspace == null)
                throw new ArgumentNullException("workspace");

            AiMachineProfile profile = settings != null && settings.MachineProfile != null
                ? settings.MachineProfile
                : new AiMachineProfile();

            string normMode = (!string.IsNullOrWhiteSpace(mode) && mode.Trim().Equals("RubberBand", StringComparison.OrdinalIgnoreCase))
                ? "RubberBand"
                : "BoundingBox";

            int speed = speedMmMin.HasValue ? Math.Max(100, Math.Min(10000, speedMmMin.Value)) : profile.DefaultFramingSpeed;
            int maxSafeGuideS = Math.Max(1, Math.Min(50, (int)Math.Round(workspace.MaxPwm * 0.05)));
            int powerS = guidePowerS.HasValue ? Math.Max(0, Math.Min(maxSafeGuideS, guidePowerS.Value)) : Math.Min(maxSafeGuideS, profile.DefaultFramingPowerS);
            int loopCount = loops.HasValue ? Math.Max(1, Math.Min(10, loops.Value)) : profile.DefaultFramingLoops;

            AiPendingAction action = new AiPendingAction
            {
                ActionType = AiPhysicalActionType.Framing,
                Title = "Confirmar: Mostrar Área na Mesa (Framing)",
                FramingMode = normMode,
                FramingSpeed = speed,
                FramingPowerS = powerS,
                FramingLoops = loopCount
            };

            if (workspace.LoadedFile != null && workspace.LoadedFile.Range != null && workspace.LoadedFile.Range.DrawingRange.ValidRange)
            {
                var dr = workspace.LoadedFile.Range.DrawingRange;
                action.Summary = string.Format(
                    CultureInfo.InvariantCulture,
                    "Movimentar cabeçote em {0} ({1} volta(s)) a {2} mm/min com mira S{3}. Área: X[{4:0.1}..{5:0.1}] Y[{6:0.1}..{7:0.1}] ({8:0.1} x {9:0.1} mm).",
                    normMode == "RubberBand" ? "Contorno Real" : "Retângulo Envolvente",
                    loopCount,
                    speed,
                    powerS,
                    (double)dr.X.Min, (double)dr.X.Max,
                    (double)dr.Y.Min, (double)dr.Y.Max,
                    (double)dr.Width, (double)dr.Height);

                AppendBedLimitWarnings(workspace, action.Warnings);
            }
            else
            {
                action.Summary = "Não há trabalho válido carregado para enquadrar.";
                action.Warnings.Add("Nenhum G-code válido carregado na mesa.");
            }

            if (!workspace.IsConnected)
                action.Warnings.Add("A máquina não está conectada no momento.");

            return action;
        }

        public AiPendingAction CreateStartJobAction(IAiLaserWorkspace workspace)
        {
            if (workspace == null)
                throw new ArgumentNullException("workspace");

            AiPendingAction action = new AiPendingAction
            {
                ActionType = AiPhysicalActionType.StartJob,
                Title = "Confirmar: Iniciar Gravação / Corte na Máquina"
            };

            if (workspace.LoadedFile != null && workspace.LoadedFile.Count > 0)
            {
                bool hasCut = workspace.LoadedFile.HasCutAroundEnabled && workspace.LoadedFile.CutAroundConfig != null;
                string boundsInfo = "Limites indisponíveis";
                if (workspace.LoadedFile.Range != null && workspace.LoadedFile.Range.DrawingRange.ValidRange)
                {
                    var dr = workspace.LoadedFile.Range.DrawingRange;
                    boundsInfo = string.Format(
                        CultureInfo.InvariantCulture,
                        "Área total: {0:0.1} x {1:0.1} mm (X[{2:0.1}..{3:0.1}], Y[{4:0.1}..{5:0.1}])",
                        (double)dr.Width, (double)dr.Height,
                        (double)dr.X.Min, (double)dr.X.Max,
                        (double)dr.Y.Min, (double)dr.Y.Max);
                }

                string cutDesc = hasCut
                    ? string.Format(
                        CultureInfo.InvariantCulture,
                        "Ordem: 1) Gravação → 2) Corte em volta ({0}, margem {1:0.#} mm, {2} mm/min, {3}%, {4} passada(s)).",
                        workspace.LoadedFile.CutAroundConfig.Shape,
                        workspace.LoadedFile.CutAroundConfig.MarginMm,
                        workspace.LoadedFile.CutAroundConfig.SpeedMmMin,
                        workspace.LoadedFile.CutAroundConfig.PowerPercent,
                        workspace.LoadedFile.CutAroundConfig.Passes)
                    : "Apenas gravação/trabalho principal (corte em volta desabilitado).";

                action.Summary = string.Format(
                    "Iniciar execução real do laser ({0} linhas de G-code). {1} {2}",
                    workspace.LoadedFile.Count,
                    cutDesc,
                    boundsInfo);

                AppendBedLimitWarnings(workspace, action.Warnings);
            }
            else
            {
                action.Summary = "Não há trabalho carregado para iniciar.";
                action.Warnings.Add("Nenhum programa carregado na mesa.");
            }

            if (!workspace.IsConnected)
                action.Warnings.Add("A máquina não está conectada no momento.");
            else if (!workspace.CanSendFile)
                action.Warnings.Add("Status atual da máquina (" + workspace.MachineStatusText + ") não permite iniciar envio agora.");

            return action;
        }

        public AiPendingAction CreateMachineAction(IAiLaserWorkspace workspace, AiMachineActionType machineAction)
        {
            if (workspace == null)
                throw new ArgumentNullException("workspace");

            string desc;
            switch (machineAction)
            {
                case AiMachineActionType.Home:
                    desc = "Executar Homing ($H) para buscar os sensores de origem da máquina.";
                    break;
                case AiMachineActionType.Unlock:
                    desc = "Desbloquear alarme do GRBL ($X).";
                    break;
                case AiMachineActionType.GoCenter:
                    desc = "Mover cabeçote (laser desligado) para o centro da peça atual.";
                    break;
                default:
                    desc = "Mover cabeçote (laser desligado) para a origem X0 Y0.";
                    break;
            }

            AiPendingAction action = new AiPendingAction
            {
                ActionType = AiPhysicalActionType.MachineAction,
                Title = "Confirmar: Comando Físico na Máquina",
                Summary = desc,
                MachineAction = machineAction
            };

            if (!workspace.IsConnected)
                action.Warnings.Add("A máquina não está conectada no momento.");

            return action;
        }

        public AiSafetyExecutionResult ExecuteConfirmed(AiPendingAction action, IAiLaserWorkspace workspace)
        {
            if (action == null)
                return new AiSafetyExecutionResult { Success = false, Message = "Nenhuma ação pendente para confirmar." };

            if (workspace == null)
                return new AiSafetyExecutionResult { Success = false, Message = "Workspace não inicializado." };

            if (!workspace.IsConnected)
                return new AiSafetyExecutionResult { Success = false, Message = "Máquina desconectada. Conecte o laser antes de executar comandos físicos." };

            if (action.ActionType == AiPhysicalActionType.Framing)
            {
                if (workspace.LoadedFile == null || workspace.LoadedFile.Range == null || !workspace.LoadedFile.Range.DrawingRange.ValidRange)
                    return new AiSafetyExecutionResult { Success = false, Message = "Nenhum trabalho válido carregado para mostrar a área." };

                List<PointF> polygon = action.FramingMode == "RubberBand"
                    ? FramingHelper.GetRubberBandHull(workspace.LoadedFile)
                    : FramingHelper.GetBoundingBox(workspace.LoadedFile);

                if (polygon == null || polygon.Count < 2)
                    return new AiSafetyExecutionResult { Success = false, Message = "Não foi possível calcular o polígono de enquadramento." };

                string gcode = FramingHelper.GenerateFramingGCode(
                    polygon,
                    action.FramingSpeed,
                    action.FramingPowerS,
                    action.FramingPowerS > 0,
                    action.FramingLoops);

                workspace.ExecuteFramingGCode(gcode);
                return new AiSafetyExecutionResult
                {
                    Success = true,
                    Message = "Enquadramento (mostrar área) enviado para o laser.",
                    GeneratedGCode = gcode
                };
            }

            if (action.ActionType == AiPhysicalActionType.StartJob)
            {
                if (workspace.LoadedFile == null || workspace.LoadedFile.Count == 0)
                    return new AiSafetyExecutionResult { Success = false, Message = "Nenhum programa carregado para iniciar." };

                if (!workspace.CanSendFile)
                    return new AiSafetyExecutionResult { Success = false, Message = "A máquina não está pronta para iniciar o trabalho (status: " + workspace.MachineStatusText + ")." };

                workspace.RunProgram();
                return new AiSafetyExecutionResult
                {
                    Success = true,
                    Message = "Execução do trabalho iniciada (Gravação → Corte conforme configurado)."
                };
            }

            if (action.ActionType == AiPhysicalActionType.MachineAction)
            {
                workspace.ExecuteMachineAction(action.MachineAction);
                return new AiSafetyExecutionResult
                {
                    Success = true,
                    Message = "Comando de máquina executado: " + action.MachineAction
                };
            }

            return new AiSafetyExecutionResult { Success = false, Message = "Tipo de ação física desconhecido." };
        }

        private static void AppendBedLimitWarnings(IAiLaserWorkspace workspace, List<string> warnings)
        {
            if (workspace.LoadedFile == null || workspace.LoadedFile.Range == null || !workspace.LoadedFile.Range.DrawingRange.ValidRange)
                return;

            var dr = workspace.LoadedFile.Range.DrawingRange;
            double bedW = workspace.BedWidthMm;
            double bedH = workspace.BedHeightMm;

            if ((double)dr.X.Min < 0 || (double)dr.X.Max > bedW || (double)dr.Y.Min < 0 || (double)dr.Y.Max > bedH)
            {
                warnings.Add(string.Format(
                    CultureInfo.InvariantCulture,
                    "ATENÇÃO: O trabalho ({0:0.1}..{1:0.1} x {2:0.1}..{3:0.1} mm) ultrapassa os limites da mesa (0..{4:0} x 0..{5:0} mm).",
                    (double)dr.X.Min, (double)dr.X.Max,
                    (double)dr.Y.Min, (double)dr.Y.Max,
                    bedW, bedH));
            }
        }
    }
}
