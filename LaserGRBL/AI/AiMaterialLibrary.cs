using LaserGRBL.PSHelper;
using LaserGRBL.RasterConverter;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace LaserGRBL.AI
{
    public class AiMaterialLibrary
    {
        private readonly string mFilePath;
        private readonly bool mIncludeMaterialDb;
        private readonly List<AiMaterialPreset> mPresets = new List<AiMaterialPreset>();
        private readonly List<AiMaterialPreset> mDbReferencePresets = new List<AiMaterialPreset>();

        public string FilePath { get { return mFilePath; } }

        public AiMaterialLibrary(string customFilePath = null, bool includeMaterialDb = true)
        {
            mFilePath = string.IsNullOrWhiteSpace(customFilePath)
                ? Path.Combine(GrblCore.DataPath, "AiMaterials.json")
                : customFilePath;
            mIncludeMaterialDb = includeMaterialDb;

            Load();
        }

        public void Load()
        {
            mPresets.Clear();
            mDbReferencePresets.Clear();

            if (File.Exists(mFilePath))
            {
                try
                {
                    string json = File.ReadAllText(mFilePath, Encoding.UTF8);
                    List<AiMaterialPreset> loaded = ParsePresetsJson(json);
                    foreach (AiMaterialPreset p in loaded)
                    {
                        p.IsFromMaterialDb = false;
                        p.ValidateAndClamp();
                        mPresets.Add(p);
                    }
                }
                catch
                {
                }
            }

            if (mPresets.Count == 0)
            {
                SeedStarterPresets();
                Save();
            }

            if (mIncludeMaterialDb)
                LoadFromMaterialDb();
        }

        public void Save()
        {
            try
            {
                string dir = Path.GetDirectoryName(mFilePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                string json = ExportJson();
                File.WriteAllText(mFilePath, json, Encoding.UTF8);
            }
            catch
            {
            }
        }

        public IReadOnlyList<AiMaterialPreset> GetEditablePresets()
        {
            return mPresets.Select(p => p.Clone()).ToList();
        }

        public List<AiMaterialPreset> GetAllPresets()
        {
            List<AiMaterialPreset> combined = new List<AiMaterialPreset>();
            foreach (AiMaterialPreset p in mPresets)
                combined.Add(p.Clone());
            foreach (AiMaterialPreset p in mDbReferencePresets)
                combined.Add(p.Clone());
            return combined;
        }

        public List<AiMaterialPreset> Search(string query)
        {
            List<AiMaterialPreset> all = GetAllPresets();
            if (string.IsNullOrWhiteSpace(query))
                return all;

            string normQuery = NormalizeQuery(query);
            string[] tokens = normQuery.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);

            List<KeyValuePair<int, AiMaterialPreset>> scored = new List<KeyValuePair<int, AiMaterialPreset>>();
            foreach (AiMaterialPreset item in all)
            {
                string hay = NormalizeQuery(string.Format(
                    CultureInfo.InvariantCulture,
                    "{0} {1} {2}mm {3} {4}",
                    item.Name,
                    item.Category,
                    item.ThicknessMm,
                    item.LaserProfileTag,
                    item.Notes));

                int score = 0;
                if (hay.Contains(normQuery))
                    score += 10;

                foreach (string token in tokens)
                {
                    if (hay.Contains(token))
                        score += 3;
                }

                if (score > 0)
                {
                    if (!item.IsFromMaterialDb) score += 1; // Prefer editable presets when tied
                    scored.Add(new KeyValuePair<int, AiMaterialPreset>(score, item));
                }
            }

            return scored
                .OrderByDescending(kv => kv.Key)
                .ThenBy(kv => kv.Value.Name, StringComparer.OrdinalIgnoreCase)
                .Select(kv => kv.Value)
                .ToList();
        }

        public AiMaterialPreset Upsert(AiMaterialPreset preset)
        {
            if (preset == null)
                throw new ArgumentNullException("preset");

            AiMaterialPreset copy = preset.Clone();
            copy.IsFromMaterialDb = false;
            copy.ValidateAndClamp();

            int idx = mPresets.FindIndex(p => string.Equals(p.Id, copy.Id, StringComparison.OrdinalIgnoreCase));
            if (idx < 0)
                idx = mPresets.FindIndex(p => string.Equals(p.Name, copy.Name, StringComparison.OrdinalIgnoreCase));

            if (idx >= 0)
            {
                copy.Id = mPresets[idx].Id;
                mPresets[idx] = copy;
            }
            else
            {
                mPresets.Add(copy);
            }

            Save();
            return copy.Clone();
        }

        public bool Delete(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
                return false;

            int removed = mPresets.RemoveAll(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
            if (removed > 0)
            {
                Save();
                return true;
            }
            return false;
        }

        public string ExportJson()
        {
            List<object> list = new List<object>();
            foreach (AiMaterialPreset p in mPresets)
            {
                Dictionary<string, object> d = new Dictionary<string, object>();
                d["Id"] = p.Id;
                d["Name"] = p.Name;
                d["Category"] = p.Category;
                d["ThicknessMm"] = p.ThicknessMm;
                d["LaserProfileTag"] = p.LaserProfileTag;
                d["EngraveSpeedMmMin"] = p.EngraveSpeedMmMin;
                d["EngraveMinPowerPercent"] = p.EngraveMinPowerPercent;
                d["EngraveMaxPowerPercent"] = p.EngraveMaxPowerPercent;
                d["EngraveLaserMode"] = p.EngraveLaserMode;
                d["EngraveTool"] = (int)p.EngraveTool;
                d["QualityLinesPerMm"] = p.QualityLinesPerMm;
                d["CutSpeedMmMin"] = p.CutSpeedMmMin;
                d["CutPowerPercent"] = p.CutPowerPercent;
                d["CutPasses"] = p.CutPasses;
                d["CutLaserMode"] = p.CutLaserMode;
                d["CutAirAssist"] = p.CutAirAssist;
                d["CutZStepMm"] = p.CutZStepMm;
                d["Notes"] = p.Notes ?? string.Empty;
                list.Add(d);
            }

            return AiJsonHelper.Serialize(new Dictionary<string, object> { { "materials", list } });
        }

        public int ImportJson(string json, bool replaceExisting = false)
        {
            List<AiMaterialPreset> parsed = ParsePresetsJson(json);
            if (replaceExisting)
                mPresets.Clear();

            int count = 0;
            foreach (AiMaterialPreset p in parsed)
            {
                p.IsFromMaterialDb = false;
                p.ValidateAndClamp();
                int idx = mPresets.FindIndex(x => string.Equals(x.Name, p.Name, StringComparison.OrdinalIgnoreCase));
                if (idx >= 0)
                    mPresets[idx] = p;
                else
                    mPresets.Add(p);
                count++;
            }

            Save();
            return count;
        }

        private static List<AiMaterialPreset> ParsePresetsJson(string json)
        {
            List<AiMaterialPreset> result = new List<AiMaterialPreset>();
            if (string.IsNullOrWhiteSpace(json))
                return result;

            Dictionary<string, object> root = AiJsonHelper.DeserializeDict(json);
            List<object> list = AiJsonHelper.GetList(root, "materials");
            if (list == null)
            {
                object raw = AiJsonHelper.DeserializeObject(json);
                object[] arr = raw as object[];
                if (arr != null)
                    list = new List<object>(arr);
            }

            if (list == null)
                return result;

            foreach (object obj in list)
            {
                Dictionary<string, object> d = obj as Dictionary<string, object>;
                if (d == null) continue;

                AiMaterialPreset p = new AiMaterialPreset
                {
                    Id = AiJsonHelper.GetString(d, "Id", Guid.NewGuid().ToString("N")),
                    Name = AiJsonHelper.GetString(d, "Name", "Material"),
                    Category = AiJsonHelper.GetString(d, "Category", "Outro"),
                    ThicknessMm = AiJsonHelper.GetDouble(d, "ThicknessMm", 0.0),
                    LaserProfileTag = AiJsonHelper.GetString(d, "LaserProfileTag", "Diodo 10W"),
                    EngraveSpeedMmMin = AiJsonHelper.GetInt(d, "EngraveSpeedMmMin", 3000),
                    EngraveMinPowerPercent = AiJsonHelper.GetInt(d, "EngraveMinPowerPercent", 0),
                    EngraveMaxPowerPercent = AiJsonHelper.GetInt(d, "EngraveMaxPowerPercent", 45),
                    EngraveLaserMode = AiJsonHelper.GetString(d, "EngraveLaserMode", "M4"),
                    QualityLinesPerMm = AiJsonHelper.GetDouble(d, "QualityLinesPerMm", 8.0),
                    CutSpeedMmMin = AiJsonHelper.GetInt(d, "CutSpeedMmMin", 200),
                    CutPowerPercent = AiJsonHelper.GetInt(d, "CutPowerPercent", 95),
                    CutPasses = AiJsonHelper.GetInt(d, "CutPasses", 1),
                    CutLaserMode = AiJsonHelper.GetString(d, "CutLaserMode", "M3"),
                    CutAirAssist = AiJsonHelper.GetBool(d, "CutAirAssist", false),
                    CutZStepMm = AiJsonHelper.GetDouble(d, "CutZStepMm", 0.0),
                    Notes = AiJsonHelper.GetString(d, "Notes", string.Empty)
                };

                int toolVal = AiJsonHelper.GetInt(d, "EngraveTool", (int)ImageProcessor.Tool.Line2Line);
                if (Enum.IsDefined(typeof(ImageProcessor.Tool), toolVal))
                    p.EngraveTool = (ImageProcessor.Tool)toolVal;

                result.Add(p);
            }

            return result;
        }

        private void SeedStarterPresets()
        {
            mPresets.AddRange(new[]
            {
                new AiMaterialPreset
                {
                    Id = "mdf-3mm",
                    Name = "MDF 3mm",
                    Category = "Madeira",
                    ThicknessMm = 3.0,
                    LaserProfileTag = "Diodo 10W",
                    EngraveSpeedMmMin = 4000,
                    EngraveMinPowerPercent = 0,
                    EngraveMaxPowerPercent = 40,
                    EngraveLaserMode = "M4",
                    EngraveTool = ImageProcessor.Tool.Line2Line,
                    QualityLinesPerMm = 8.0,
                    CutSpeedMmMin = 180,
                    CutPowerPercent = 98,
                    CutPasses = 1,
                    CutLaserMode = "M3",
                    CutAirAssist = true,
                    Notes = "Gravar antes de cortar. Foco na superfície para gravação; ar comprimido melhora a borda do corte."
                },
                new AiMaterialPreset
                {
                    Id = "mdf-6mm",
                    Name = "MDF 6mm",
                    Category = "Madeira",
                    ThicknessMm = 6.0,
                    LaserProfileTag = "Diodo 10W",
                    EngraveSpeedMmMin = 3500,
                    EngraveMinPowerPercent = 0,
                    EngraveMaxPowerPercent = 45,
                    EngraveLaserMode = "M4",
                    EngraveTool = ImageProcessor.Tool.Line2Line,
                    QualityLinesPerMm = 8.0,
                    CutSpeedMmMin = 120,
                    CutPowerPercent = 100,
                    CutPasses = 3,
                    CutLaserMode = "M3",
                    CutAirAssist = true,
                    CutZStepMm = 1.5,
                    Notes = "Múltiplas passadas com air assist reduzem carbonização."
                },
                new AiMaterialPreset
                {
                    Id = "compensado-3mm",
                    Name = "Compensado 3mm",
                    Category = "Madeira",
                    ThicknessMm = 3.0,
                    LaserProfileTag = "Diodo 10W",
                    EngraveSpeedMmMin = 3800,
                    EngraveMinPowerPercent = 0,
                    EngraveMaxPowerPercent = 35,
                    EngraveLaserMode = "M4",
                    EngraveTool = ImageProcessor.Tool.Line2Line,
                    QualityLinesPerMm = 8.0,
                    CutSpeedMmMin = 240,
                    CutPowerPercent = 95,
                    CutPasses = 1,
                    CutLaserMode = "M3",
                    CutAirAssist = true,
                    Notes = "Se houver nós ou cola mais densa na lâmina, usar 2 passadas."
                },
                new AiMaterialPreset
                {
                    Id = "compensado-4mm",
                    Name = "Compensado 4mm",
                    Category = "Madeira",
                    ThicknessMm = 4.0,
                    LaserProfileTag = "Diodo 10W",
                    EngraveSpeedMmMin = 3500,
                    EngraveMinPowerPercent = 0,
                    EngraveMaxPowerPercent = 38,
                    EngraveLaserMode = "M4",
                    EngraveTool = ImageProcessor.Tool.Line2Line,
                    QualityLinesPerMm = 8.0,
                    CutSpeedMmMin = 180,
                    CutPowerPercent = 98,
                    CutPasses = 2,
                    CutLaserMode = "M3",
                    CutAirAssist = true,
                    Notes = "Ajustar foco no meio da espessura para corte limpo."
                },
                new AiMaterialPreset
                {
                    Id = "acrilico-preto-3mm",
                    Name = "Acrílico Preto 3mm",
                    Category = "Acrílico",
                    ThicknessMm = 3.0,
                    LaserProfileTag = "Diodo 10W",
                    EngraveSpeedMmMin = 3000,
                    EngraveMinPowerPercent = 0,
                    EngraveMaxPowerPercent = 30,
                    EngraveLaserMode = "M4",
                    EngraveTool = ImageProcessor.Tool.Line2Line,
                    QualityLinesPerMm = 9.0,
                    CutSpeedMmMin = 150,
                    CutPowerPercent = 100,
                    CutPasses = 2,
                    CutLaserMode = "M3",
                    CutAirAssist = true,
                    Notes = "Diodo azul não corta acrílico transparente sem máscara; ideal para acrílico opaco escuro."
                },
                new AiMaterialPreset
                {
                    Id = "couro-2mm",
                    Name = "Couro 2mm",
                    Category = "Couro",
                    ThicknessMm = 2.0,
                    LaserProfileTag = "Diodo 10W",
                    EngraveSpeedMmMin = 3200,
                    EngraveMinPowerPercent = 0,
                    EngraveMaxPowerPercent = 28,
                    EngraveLaserMode = "M4",
                    EngraveTool = ImageProcessor.Tool.Dithering,
                    QualityLinesPerMm = 8.0,
                    CutSpeedMmMin = 320,
                    CutPowerPercent = 85,
                    CutPasses = 1,
                    CutLaserMode = "M3",
                    CutAirAssist = true,
                    Notes = "Requer exaustão adequada."
                },
                new AiMaterialPreset
                {
                    Id = "papelao-2mm",
                    Name = "Papelão 2mm",
                    Category = "Papel",
                    ThicknessMm = 2.0,
                    LaserProfileTag = "Diodo 10W",
                    EngraveSpeedMmMin = 4800,
                    EngraveMinPowerPercent = 0,
                    EngraveMaxPowerPercent = 20,
                    EngraveLaserMode = "M4",
                    EngraveTool = ImageProcessor.Tool.Line2Line,
                    QualityLinesPerMm = 6.0,
                    CutSpeedMmMin = 600,
                    CutPowerPercent = 75,
                    CutPasses = 1,
                    CutLaserMode = "M3",
                    CutAirAssist = true,
                    Notes = "Nunca deixar sem supervisão (risco de chama em papelão)."
                },
                new AiMaterialPreset
                {
                    Id = "papel-kraft",
                    Name = "Papel Kraft 250g",
                    Category = "Papel",
                    ThicknessMm = 0.4,
                    LaserProfileTag = "Diodo 10W",
                    EngraveSpeedMmMin = 4500,
                    EngraveMinPowerPercent = 0,
                    EngraveMaxPowerPercent = 18,
                    EngraveLaserMode = "M4",
                    EngraveTool = ImageProcessor.Tool.Line2Line,
                    QualityLinesPerMm = 7.0,
                    CutSpeedMmMin = 1000,
                    CutPowerPercent = 55,
                    CutPasses = 1,
                    CutLaserMode = "M3",
                    CutAirAssist = true,
                    Notes = "Usar air assist baixo para não deslocar a folha."
                },
                new AiMaterialPreset
                {
                    Id = "aluminio-anodizado",
                    Name = "Alumínio Anodizado",
                    Category = "Metal",
                    ThicknessMm = 1.0,
                    LaserProfileTag = "Diodo 10W",
                    EngraveSpeedMmMin = 1500,
                    EngraveMinPowerPercent = 0,
                    EngraveMaxPowerPercent = 85,
                    EngraveLaserMode = "M4",
                    EngraveTool = ImageProcessor.Tool.Line2Line,
                    QualityLinesPerMm = 10.0,
                    CutSpeedMmMin = 100,
                    CutPowerPercent = 100,
                    CutPasses = 0,
                    CutLaserMode = "M3",
                    CutAirAssist = false,
                    Notes = "Apenas gravação superficial (remove anodização). Laser de diodo não corta metal."
                },
                new AiMaterialPreset
                {
                    Id = "ardosia",
                    Name = "Ardósia / Pedra",
                    Category = "Pedra",
                    ThicknessMm = 5.0,
                    LaserProfileTag = "Diodo 10W",
                    EngraveSpeedMmMin = 2200,
                    EngraveMinPowerPercent = 0,
                    EngraveMaxPowerPercent = 65,
                    EngraveLaserMode = "M4",
                    EngraveTool = ImageProcessor.Tool.Dithering,
                    QualityLinesPerMm = 8.0,
                    CutSpeedMmMin = 100,
                    CutPowerPercent = 100,
                    CutPasses = 0,
                    CutLaserMode = "M3",
                    CutAirAssist = false,
                    Notes = "Apenas gravação. Em pedra escura, o efeito fica claro e nítido."
                }
            });
        }

        private void LoadFromMaterialDb()
        {
            try
            {
                MaterialDB db = GrblCore.MaterialDB;
                if (db == null || db.Materials == null)
                    return;

                foreach (MaterialDB.MaterialsRow row in db.Materials)
                {
                    if (!row.Visible)
                        continue;

                    string action = row.Action ?? string.Empty;
                    bool isCut = action.IndexOf("cut", StringComparison.OrdinalIgnoreCase) >= 0
                              || action.IndexOf("cort", StringComparison.OrdinalIgnoreCase) >= 0;

                    AiMaterialPreset p = new AiMaterialPreset
                    {
                        Id = "db-" + row.id.ToString("N"),
                        Name = string.Format("{0} ({1}) - {2}", row.Material, row.Thickness, row.Action),
                        Category = "MaterialDB",
                        ThicknessMm = ParseThickness(row.Thickness),
                        LaserProfileTag = row.Model ?? "MaterialDB",
                        EngraveSpeedMmMin = isCut ? 3000 : row.Speed,
                        EngraveMaxPowerPercent = isCut ? 40 : row.Power,
                        CutSpeedMmMin = isCut ? row.Speed : 200,
                        CutPowerPercent = isCut ? row.Power : 90,
                        CutPasses = isCut ? Math.Max(1, row.Cycles) : 1,
                        Notes = row.Remarks ?? string.Empty,
                        IsFromMaterialDb = true
                    };
                    p.ValidateAndClamp();
                    mDbReferencePresets.Add(p);
                }
            }
            catch
            {
            }
        }

        private static double ParseThickness(string thickness)
        {
            if (string.IsNullOrWhiteSpace(thickness))
                return 0.0;

            StringBuilder digits = new StringBuilder();
            foreach (char c in thickness)
            {
                if (char.IsDigit(c) || c == '.' || c == ',')
                    digits.Append(c == ',' ? '.' : c);
            }

            double val;
            if (double.TryParse(digits.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out val))
                return val;

            return 0.0;
        }

        private static string NormalizeQuery(string input)
        {
            if (string.IsNullOrWhiteSpace(input))
                return string.Empty;

            string decomposed = input.ToLowerInvariant().Normalize(NormalizationForm.FormD);
            StringBuilder sb = new StringBuilder(decomposed.Length);
            foreach (char ch in decomposed)
            {
                UnicodeCategory cat = CharUnicodeInfo.GetUnicodeCategory(ch);
                if (cat != UnicodeCategory.NonSpacingMark)
                    sb.Append(char.IsLetterOrDigit(ch) ? ch : ' ');
            }

            string normalized = sb.ToString();
            // Common Brazilian Portuguese laser user typos / synonyms
            normalized = normalized.Replace("mds", "mdf");
            normalized = normalized.Replace("madeira mdf", "mdf");
            normalized = normalized.Replace(" mm", "mm");
            return normalized;
        }
    }
}
