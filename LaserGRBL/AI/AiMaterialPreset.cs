using LaserGRBL.RasterConverter;
using System;

namespace LaserGRBL.AI
{
    public class AiMaterialPreset
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Name { get; set; } = string.Empty;
        public string Category { get; set; } = "Outro";
        public double ThicknessMm { get; set; } = 0.0;
        public string LaserProfileTag { get; set; } = "Diodo 10W";

        // Engraving settings
        public int EngraveSpeedMmMin { get; set; } = 3000;
        public int EngraveMinPowerPercent { get; set; } = 0;
        public int EngraveMaxPowerPercent { get; set; } = 45;
        public string EngraveLaserMode { get; set; } = "M4";
        public ImageProcessor.Tool EngraveTool { get; set; } = ImageProcessor.Tool.Line2Line;
        public double QualityLinesPerMm { get; set; } = 8.0;

        // Cutting settings
        public int CutSpeedMmMin { get; set; } = 200;
        public int CutPowerPercent { get; set; } = 95;
        public int CutPasses { get; set; } = 1;
        public string CutLaserMode { get; set; } = "M3";
        public bool CutAirAssist { get; set; } = false;
        public double CutZStepMm { get; set; } = 0.0;

        public string Notes { get; set; } = string.Empty;
        public bool IsFromMaterialDb { get; set; } = false;

        public AiMaterialPreset Clone()
        {
            return (AiMaterialPreset)MemberwiseClone();
        }

        public void ValidateAndClamp()
        {
            if (string.IsNullOrWhiteSpace(Id))
                Id = Guid.NewGuid().ToString("N");

            if (string.IsNullOrWhiteSpace(Name))
                Name = "Material sem nome";

            if (string.IsNullOrWhiteSpace(Category))
                Category = "Outro";

            if (double.IsNaN(ThicknessMm) || double.IsInfinity(ThicknessMm) || ThicknessMm < 0)
                ThicknessMm = 0;

            if (EngraveSpeedMmMin < 1) EngraveSpeedMmMin = 1;
            if (EngraveMinPowerPercent < 0) EngraveMinPowerPercent = 0;
            if (EngraveMinPowerPercent > 100) EngraveMinPowerPercent = 100;
            if (EngraveMaxPowerPercent < 1) EngraveMaxPowerPercent = 1;
            if (EngraveMaxPowerPercent > 100) EngraveMaxPowerPercent = 100;
            if (EngraveMinPowerPercent > EngraveMaxPowerPercent) EngraveMinPowerPercent = 0;

            EngraveLaserMode = NormalizeMode(EngraveLaserMode, "M4");

            if (!Enum.IsDefined(typeof(ImageProcessor.Tool), EngraveTool))
                EngraveTool = ImageProcessor.Tool.Line2Line;

            if (double.IsNaN(QualityLinesPerMm) || double.IsInfinity(QualityLinesPerMm) || QualityLinesPerMm < 1)
                QualityLinesPerMm = 8.0;
            else if (QualityLinesPerMm > 50)
                QualityLinesPerMm = 50.0;

            if (CutSpeedMmMin < 1) CutSpeedMmMin = 1;
            if (CutPowerPercent < 0) CutPowerPercent = 0;
            if (CutPowerPercent > 100) CutPowerPercent = 100;
            if (CutPasses < 0) CutPasses = 0;
            if (CutPasses > 99) CutPasses = 99;

            CutLaserMode = NormalizeMode(CutLaserMode, "M3");

            if (double.IsNaN(CutZStepMm) || double.IsInfinity(CutZStepMm) || CutZStepMm < 0)
                CutZStepMm = 0.0;
        }

        private static string NormalizeMode(string mode, string fallback)
        {
            if (string.IsNullOrWhiteSpace(mode))
                return fallback;
            if (mode.Trim().Equals("M4", StringComparison.OrdinalIgnoreCase))
                return "M4";
            if (mode.Trim().Equals("M3", StringComparison.OrdinalIgnoreCase))
                return "M3";
            return fallback;
        }

        public override string ToString()
        {
            return IsFromMaterialDb ? Name + " [MaterialDB]" : Name;
        }
    }
}
