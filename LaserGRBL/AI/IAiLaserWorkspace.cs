using LaserGRBL.LightBurn;
using System;

namespace LaserGRBL.AI
{
    public enum AiMachineActionType
    {
        Home = 0,
        Unlock = 1,
        GoOrigin = 2,
        GoCenter = 3
    }

    public interface IAiLaserWorkspace
    {
        bool IsConnected { get; }
        bool CanSendFile { get; }
        string MachineStatusText { get; }
        double BedWidthMm { get; }
        double BedHeightMm { get; }
        bool EnforceBedLimits { get; }
        int MaxPwm { get; }
        int MaxSpeedMmMin { get; }

        GrblFile LoadedFile { get; }
        string ActiveImagePath { get; }
        AiRasterJobSnapshot ActiveImageSnapshot { get; }

        void SetActiveImage(string imagePath, AiRasterJobSnapshot snapshot);
        AiImageBuildResult ConfigureImageEngraving(AiRasterJobSnapshot request, bool preserveCutAround = true);
        void ApplyCutAround(CutAroundConfig config);
        void DisableCutAround();
        void PositionJob(double? moveToX, double? moveToY, bool centerOnTarget, double? translateDx, double? translateDy, double? rotateDeg, bool resetToOrigin);
        void LoadGeneratedGCode(string gcode, string jobName);

        void ExecuteFramingGCode(string gcode);
        void RunProgram();
        void ExecuteMachineAction(AiMachineActionType action);
    }
}
