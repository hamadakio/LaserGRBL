using LaserGRBL.LightBurn;
using System;
using System.Globalization;
using System.Windows.Forms;

namespace LaserGRBL.AI
{
    public class GrblCoreWorkspaceAdapter : IAiLaserWorkspace
    {
        private readonly GrblCore mCore;
        private readonly Form mParentForm;

        public GrblCoreWorkspaceAdapter(GrblCore core, Form parentForm)
        {
            if (core == null)
                throw new ArgumentNullException("core");

            mCore = core;
            mParentForm = parentForm;
        }

        public bool IsConnected { get { return mCore.IsConnected; } }
        public bool CanSendFile { get { return mCore.CanSendFile; } }
        public string MachineStatusText { get { return GrblCore.TranslateEnum(mCore.MachineStatus); } }

        public double BedWidthMm
        {
            get
            {
                float w = mCore.MachineBedWidth.Value;
                if (w > 0) return w;
                return GrblCore.Configuration != null ? (double)GrblCore.Configuration.TableWidth : 300.0;
            }
        }

        public double BedHeightMm
        {
            get
            {
                float h = mCore.MachineBedHeight.Value;
                if (h > 0) return h;
                return GrblCore.Configuration != null ? (double)GrblCore.Configuration.TableHeight : 300.0;
            }
        }

        public bool EnforceBedLimits { get { return mCore.EnforceBedLimits.Value; } }
        public int MaxPwm { get { return GrblCore.Configuration != null ? Math.Max(1, (int)GrblCore.Configuration.MaxPWM) : 1000; } }
        public int MaxSpeedMmMin { get { return GrblCore.Configuration != null ? Math.Max(100, (int)GrblCore.Configuration.MaxRateX) : 20000; } }

        public GrblFile LoadedFile { get { return mCore.LoadedFile; } }
        public string ActiveImagePath { get { return mCore.ActiveRasterImagePath; } }
        public AiRasterJobSnapshot ActiveImageSnapshot { get { return mCore.ActiveRasterSnapshot; } }

        private void RunOnUi(Action action)
        {
            if (action == null) return;

            Form target = mParentForm ?? FormsHelper.MainForm;
            if (target != null && !target.IsDisposed && target.InvokeRequired)
                target.Invoke(action);
            else
                action();
        }

        private T RunOnUi<T>(Func<T> func)
        {
            Form target = mParentForm ?? FormsHelper.MainForm;
            if (target != null && !target.IsDisposed && target.InvokeRequired)
                return (T)target.Invoke(func);

            return func();
        }

        public void SetActiveImage(string imagePath, AiRasterJobSnapshot snapshot)
        {
            RunOnUi(() => mCore.SetActiveRasterImage(imagePath, snapshot));
        }

        public AiImageBuildResult ConfigureImageEngraving(AiRasterJobSnapshot request, bool preserveCutAround = true)
        {
            return RunOnUi(() =>
            {
                string path = (request != null && !string.IsNullOrWhiteSpace(request.ImagePath))
                    ? request.ImagePath
                    : mCore.ActiveRasterImagePath;

                AiImageBuildResult res = AiImageJobBuilder.BuildEngravingFromImage(
                    path,
                    request,
                    mCore.LoadedFile,
                    mCore,
                    MaxPwm,
                    preserveCutAround);

                mCore.SetActiveRasterImage(path, res.AppliedSnapshot);
                return res;
            });
        }

        public void ApplyCutAround(CutAroundConfig config)
        {
            RunOnUi(() =>
            {
                mCore.ApplyCutAround(config);
            });
        }

        public void DisableCutAround()
        {
            RunOnUi(() =>
            {
                mCore.DisableCutAround();
            });
        }

        public void PositionJob(double? moveToX, double? moveToY, bool centerOnTarget, double? translateDx, double? translateDy, double? rotateDeg, bool resetToOrigin)
        {
            RunOnUi(() =>
            {
                if (mCore.LoadedFile == null || mCore.LoadedFile.Count == 0)
                    return;

                if (rotateDeg.HasValue && Math.Abs(rotateDeg.Value) > 0.01)
                    mCore.RotateLoadedFile((decimal)rotateDeg.Value);

                if (resetToOrigin)
                    mCore.ResetLoadedFilePosition();

                if (moveToX.HasValue || moveToY.HasValue)
                {
                    double curX = mCore.LoadedFile.Range.DrawingRange.ValidRange ? (double)mCore.LoadedFile.Range.DrawingRange.X.Min : 0.0;
                    double curY = mCore.LoadedFile.Range.DrawingRange.ValidRange ? (double)mCore.LoadedFile.Range.DrawingRange.Y.Min : 0.0;
                    decimal tx = (decimal)(moveToX ?? curX);
                    decimal ty = (decimal)(moveToY ?? curY);
                    mCore.MoveLoadedFileTo(tx, ty, centerOnTarget);
                }

                if (translateDx.HasValue || translateDy.HasValue)
                    mCore.TranslateLoadedFile((decimal)(translateDx ?? 0.0), (decimal)(translateDy ?? 0.0));
            });
        }

        public void LoadGeneratedGCode(string gcode, string jobName)
        {
            RunOnUi(() =>
            {
                if (mCore.LoadedFile == null) return;
                string[] lines = (gcode ?? string.Empty).Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
                mCore.LoadedFile.LoadCommands(lines, string.IsNullOrWhiteSpace(jobName) ? "AiGenerated" : jobName, false);
            });
        }

        public void ExecuteFramingGCode(string gcode)
        {
            RunOnUi(() => mCore.ExecuteFramingGCode(gcode));
        }

        public void RunProgram()
        {
            RunOnUi(() => mCore.RunProgram(mParentForm ?? FormsHelper.MainForm));
        }

        public void ExecuteMachineAction(AiMachineActionType action)
        {
            RunOnUi(() =>
            {
                if (!mCore.IsConnected) return;

                switch (action)
                {
                    case AiMachineActionType.Home:
                        mCore.GrblHoming();
                        break;
                    case AiMachineActionType.Unlock:
                        mCore.GrblUnlock();
                        break;
                    case AiMachineActionType.GoCenter:
                        if (mCore.LoadedFile != null && mCore.LoadedFile.Range != null && mCore.LoadedFile.Range.DrawingRange.ValidRange)
                        {
                            double cx = (double)(mCore.LoadedFile.Range.DrawingRange.X.Min + mCore.LoadedFile.Range.DrawingRange.Width / 2m);
                            double cy = (double)(mCore.LoadedFile.Range.DrawingRange.Y.Min + mCore.LoadedFile.Range.DrawingRange.Height / 2m);
                            mCore.ExecuteCustomCode(string.Format(CultureInfo.InvariantCulture, "G90\nM5 S0\nG0 X{0:0.000} Y{1:0.000}", cx, cy));
                        }
                        break;
                    default:
                        mCore.ExecuteCustomCode("G90\nM5 S0\nG0 X0 Y0");
                        break;
                }
            });
        }
    }
}
