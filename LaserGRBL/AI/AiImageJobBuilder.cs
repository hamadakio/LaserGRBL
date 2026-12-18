using LaserGRBL.LightBurn;
using LaserGRBL.RasterConverter;
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;

namespace LaserGRBL.AI
{
    public class AiImageBuildResult
    {
        public AiRasterJobSnapshot AppliedSnapshot { get; set; }
        public double MinX { get; set; }
        public double MaxX { get; set; }
        public double MinY { get; set; }
        public double MaxY { get; set; }
        public double WidthMm { get { return MaxX - MinX; } }
        public double HeightMm { get { return MaxY - MinY; } }
        public int CommandCount { get; set; }
    }

    public static class AiImageJobBuilder
    {
        public static AiImageBuildResult BuildEngravingFromImage(
            string imagePath,
            AiRasterJobSnapshot request,
            GrblFile targetFile,
            GrblCore core,
            int maxPwm,
            bool preserveExistingCutAround = true)
        {
            if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath))
                throw new FileNotFoundException("Nenhuma imagem válida encontrada para gerar a gravação.", imagePath);

            if (targetFile == null)
                throw new ArgumentNullException("targetFile");

            AiRasterJobSnapshot cfg = (request != null ? request.Clone() : new AiRasterJobSnapshot());
            cfg.ImagePath = imagePath;

            if (maxPwm < 1)
                maxPwm = 1000;

            CutAroundConfig prevCut = null;
            CutMachineOptions prevCutOpts = null;
            if (preserveExistingCutAround && targetFile.HasCutAroundEnabled && targetFile.CutAroundConfig != null)
            {
                prevCut = targetFile.CutAroundConfig.Clone();
                if (core != null)
                    prevCutOpts = new CutMachineOptions
                    {
                        MaxPWM = (int)GrblCore.Configuration.MaxPWM,
                        HardwarePwm = Settings.GetObject("Support Hardware PWM", true),
                        DisableG0FastSkip = Settings.GetObject("Disable G0 fast skip", false),
                        IsSmoothie = core.Type == Firmware.Smoothie
                    };
            }

            ImageProcessor ip = new ImageProcessor(core, imagePath, new Size(400, 400), false);
            try
            {
                ip.Suspend();

                ip.SelectedTool = cfg.Tool;
                ip.LineDirection = GrblFile.RasterFilling(cfg.Direction) ? cfg.Direction : ImageProcessor.Direction.Horizontal;
                ip.FillingDirection = (cfg.Tool == ImageProcessor.Tool.Vectorize)
                    ? cfg.Direction
                    : ImageProcessor.Direction.None;
                ip.DitheringMode = cfg.DitheringMode;

                double q = cfg.QualityLinesPerMm;
                if (double.IsNaN(q) || double.IsInfinity(q) || q < 1.0) q = 8.0;
                if (q > 20.0) q = 20.0;
                cfg.QualityLinesPerMm = q;
                ip.Quality = (decimal)q;
                ip.FillingQuality = (decimal)q;

                ip.Brightness = Math.Max(0, Math.Min(200, cfg.Brightness <= 0 ? 100 : cfg.Brightness));
                ip.Contrast = Math.Max(0, Math.Min(200, cfg.Contrast <= 0 ? 100 : cfg.Contrast));
                ip.WhiteClip = cfg.WhiteClip ? 250 : 0;

                // Compute target physical size preserving aspect ratio
                double targetW = cfg.WidthMm;
                double targetH = cfg.HeightMm;

                if (targetW <= 0.1 && targetH <= 0.1)
                {
                    // Default fit inside 80x80 mm preserving aspect ratio
                    double srcW = Math.Max(1.0, ip.TrueOriginal.Width);
                    double srcH = Math.Max(1.0, ip.TrueOriginal.Height);
                    if (srcW >= srcH)
                    {
                        targetW = 80.0;
                        targetH = ip.WidthToHeight((float)targetW);
                    }
                    else
                    {
                        targetH = 80.0;
                        targetW = ip.HeightToWidht((float)targetH);
                    }
                }
                else if (targetW > 0.1 && targetH <= 0.1)
                {
                    targetH = ip.WidthToHeight((float)targetW);
                }
                else if (targetH > 0.1 && targetW <= 0.1)
                {
                    targetW = ip.HeightToWidht((float)targetH);
                }

                cfg.WidthMm = Math.Round(targetW, 2);
                cfg.HeightMm = Math.Round(targetH, 2);
                ip.TargetSize = new SizeF((float)cfg.WidthMm, (float)cfg.HeightMm);
                ip.TargetOffset = new PointF((float)cfg.OffsetXMm, (float)cfg.OffsetYMm);

                cfg.SpeedMmMin = Math.Max(1, cfg.SpeedMmMin);
                cfg.BorderSpeedMmMin = Math.Max(1, cfg.BorderSpeedMmMin > 0 ? cfg.BorderSpeedMmMin : cfg.SpeedMmMin);
                cfg.MinPowerPercent = Math.Max(0, Math.Min(100, cfg.MinPowerPercent));
                cfg.MaxPowerPercent = Math.Max(1, Math.Min(100, cfg.MaxPowerPercent));
                if (cfg.MinPowerPercent > cfg.MaxPowerPercent)
                    cfg.MinPowerPercent = 0;

                cfg.LaserMode = (!string.IsNullOrWhiteSpace(cfg.LaserMode) && cfg.LaserMode.Trim().Equals("M3", StringComparison.OrdinalIgnoreCase))
                    ? "M3"
                    : "M4";

                ip.MarkSpeed = cfg.SpeedMmMin;
                ip.BorderSpeed = cfg.BorderSpeedMmMin;
                ip.MinPower = (int)Math.Round(cfg.MinPowerPercent / 100.0 * maxPwm);
                ip.MaxPower = Math.Max(1, (int)Math.Round(cfg.MaxPowerPercent / 100.0 * maxPwm));
                ip.LaserOn = cfg.LaserMode;
                ip.LaserOff = "M5";

                ip.GenerateGCodeSync(targetFile);
            }
            finally
            {
                ip.Dispose();
            }

            if (prevCut != null && prevCut.Enabled)
            {
                targetFile.ApplyCutAround(prevCut, prevCutOpts ?? new CutMachineOptions { MaxPWM = maxPwm });
            }

            AiImageBuildResult result = new AiImageBuildResult
            {
                AppliedSnapshot = cfg,
                CommandCount = targetFile.Count
            };

            if (targetFile.Range != null && targetFile.Range.DrawingRange.ValidRange)
            {
                result.MinX = (double)targetFile.Range.DrawingRange.X.Min;
                result.MaxX = (double)targetFile.Range.DrawingRange.X.Max;
                result.MinY = (double)targetFile.Range.DrawingRange.Y.Min;
                result.MaxY = (double)targetFile.Range.DrawingRange.Y.Max;
            }

            return result;
        }

        public static string CreateVisionThumbnailBase64(string imagePath, int maxDimensionPx = 512)
        {
            if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath))
                return null;

            if (maxDimensionPx < 64)
                maxDimensionPx = 64;

            try
            {
                using (Image src = Image.FromFile(imagePath))
                {
                    double scale = Math.Min(1.0, Math.Min((double)maxDimensionPx / src.Width, (double)maxDimensionPx / src.Height));
                    int w = Math.Max(1, (int)Math.Round(src.Width * scale));
                    int h = Math.Max(1, (int)Math.Round(src.Height * scale));

                    using (Bitmap bmp = new Bitmap(w, h))
                    {
                        using (Graphics g = Graphics.FromImage(bmp))
                        {
                            g.Clear(Color.White);
                            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            g.DrawImage(src, 0, 0, w, h);
                        }

                        using (MemoryStream ms = new MemoryStream())
                        {
                            ImageCodecInfo jpegCodec = ImageCodecInfo.GetImageDecoders().FirstOrDefault(c => c.FormatID == ImageFormat.Jpeg.Guid);
                            if (jpegCodec != null)
                            {
                                using (EncoderParameters encParams = new EncoderParameters(1))
                                {
                                    encParams.Param[0] = new EncoderParameter(Encoder.Quality, 80L);
                                    bmp.Save(ms, jpegCodec, encParams);
                                }
                            }
                            else
                            {
                                bmp.Save(ms, ImageFormat.Jpeg);
                            }

                            return Convert.ToBase64String(ms.ToArray());
                        }
                    }
                }
            }
            catch
            {
                return null;
            }
        }

        public static Size GetImagePixelDimensions(string imagePath)
        {
            if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath))
                return Size.Empty;

            try
            {
                using (Image src = Image.FromFile(imagePath))
                    return src.Size;
            }
            catch
            {
                return Size.Empty;
            }
        }
    }
}
