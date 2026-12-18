using LaserGRBL.LightBurn;
using LaserGRBL.RasterConverter;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;

namespace LaserGRBL.AI
{
    public class AiToolExecutionOutcome
    {
        public string ResultJson { get; set; }
        public string HumanSummary { get; set; }
        public AiPendingAction PendingAction { get; set; }
    }

    public class AiToolExecutor
    {
        private readonly IAiLaserWorkspace mWorkspace;
        private readonly AiMaterialLibrary mMaterials;
        private readonly AiSettings mSettings;
        private readonly AiSafetyGate mSafetyGate;

        public AiToolExecutor(IAiLaserWorkspace workspace, AiMaterialLibrary materials, AiSettings settings, AiSafetyGate safetyGate = null)
        {
            if (workspace == null) throw new ArgumentNullException("workspace");
            if (materials == null) throw new ArgumentNullException("materials");
            if (settings == null) throw new ArgumentNullException("settings");

            mWorkspace = workspace;
            mMaterials = materials;
            mSettings = settings;
            mSafetyGate = safetyGate ?? new AiSafetyGate();
        }

        public AiToolExecutionOutcome Execute(AiToolCall call)
        {
            if (call == null || string.IsNullOrWhiteSpace(call.Name))
                return Error("Chamada de ferramenta inválida.");

            Dictionary<string, object> args = call.Arguments ?? new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

            try
            {
                switch (call.Name)
                {
                    case "get_workspace_state":
                        return GetWorkspaceState();
                    case "list_materials":
                        return ListMaterials(args);
                    case "save_material_preset":
                        return SaveMaterialPreset(args);
                    case "configure_image_engraving":
                        return ConfigureImageEngraving(args);
                    case "configure_cut_around":
                        return ConfigureCutAround(args);
                    case "position_job":
                        return PositionJob(args);
                    case "create_quick_shape":
                        return CreateQuickShape(args);
                    case "create_material_test_grid":
                        return CreateMaterialTestGrid(args);
                    case "request_framing":
                        return RequestFraming(args);
                    case "request_start_job":
                        return RequestStartJob();
                    case "request_machine_action":
                        return RequestMachineAction(args);
                    default:
                        return Error("Ferramenta desconhecida: " + call.Name);
                }
            }
            catch (Exception ex)
            {
                return Error(ex.Message);
            }
        }

        private AiToolExecutionOutcome GetWorkspaceState()
        {
            Dictionary<string, object> state = new Dictionary<string, object>();
            state["isConnected"] = mWorkspace.IsConnected;
            state["canSendFile"] = mWorkspace.CanSendFile;
            state["machineStatus"] = mWorkspace.MachineStatusText;
            state["bedWidthMm"] = mWorkspace.BedWidthMm;
            state["bedHeightMm"] = mWorkspace.BedHeightMm;
            state["enforceBedLimits"] = mWorkspace.EnforceBedLimits;
            state["maxPwm"] = mWorkspace.MaxPwm;
            state["maxSpeedMmMin"] = mWorkspace.MaxSpeedMmMin;

            AiMachineProfile mp = mSettings.MachineProfile ?? new AiMachineProfile();
            state["laserProfile"] = new Dictionary<string, object>
            {
                { "machineName", mp.MachineName },
                { "laserType", mp.LaserType.ToString() },
                { "opticalPowerWatts", mp.OpticalPowerWatts },
                { "hasAirAssist", mp.HasAirAssist }
            };

            string imgPath = mWorkspace.ActiveImagePath;
            bool hasImage = !string.IsNullOrWhiteSpace(imgPath) && File.Exists(imgPath);
            Size imgPx = hasImage ? AiImageJobBuilder.GetImagePixelDimensions(imgPath) : Size.Empty;
            state["hasActiveImage"] = hasImage;
            state["activeImageName"] = hasImage ? Path.GetFileName(imgPath) : null;
            state["activeImagePixelWidth"] = imgPx.Width;
            state["activeImagePixelHeight"] = imgPx.Height;

            if (mWorkspace.ActiveImageSnapshot != null)
            {
                AiRasterJobSnapshot snap = mWorkspace.ActiveImageSnapshot;
                state["currentImageConfig"] = new Dictionary<string, object>
                {
                    { "tool", snap.Tool.ToString() },
                    { "speedMmMin", snap.SpeedMmMin },
                    { "minPowerPct", snap.MinPowerPercent },
                    { "maxPowerPct", snap.MaxPowerPercent },
                    { "laserMode", snap.LaserMode },
                    { "widthMm", snap.WidthMm },
                    { "heightMm", snap.HeightMm },
                    { "offsetXMm", snap.OffsetXMm },
                    { "offsetYMm", snap.OffsetYMm },
                    { "qualityLinesPerMm", snap.QualityLinesPerMm }
                };
            }

            GrblFile file = mWorkspace.LoadedFile;
            bool hasJob = file != null && file.Count > 0;
            state["hasLoadedJob"] = hasJob;
            state["jobCommandCount"] = hasJob ? file.Count : 0;

            if (hasJob && file.Range != null && file.Range.DrawingRange.ValidRange)
            {
                var dr = file.Range.DrawingRange;
                double minX = (double)dr.X.Min;
                double maxX = (double)dr.X.Max;
                double minY = (double)dr.Y.Min;
                double maxY = (double)dr.Y.Max;
                state["jobBounds"] = new Dictionary<string, object>
                {
                    { "minX", Math.Round(minX, 2) },
                    { "maxX", Math.Round(maxX, 2) },
                    { "minY", Math.Round(minY, 2) },
                    { "maxY", Math.Round(maxY, 2) },
                    { "widthMm", Math.Round(maxX - minX, 2) },
                    { "heightMm", Math.Round(maxY - minY, 2) },
                    { "exceedsBed", minX < 0 || maxX > mWorkspace.BedWidthMm || minY < 0 || maxY > mWorkspace.BedHeightMm }
                };
            }

            bool hasCut = file != null && file.HasCutAroundEnabled && file.CutAroundConfig != null;
            state["cutAroundEnabled"] = hasCut;
            if (hasCut)
            {
                CutAroundConfig cc = file.CutAroundConfig;
                state["cutAround"] = new Dictionary<string, object>
                {
                    { "shape", cc.Shape.ToString() },
                    { "marginMm", cc.MarginMm },
                    { "cornerRadiusMm", cc.CornerRadiusMm },
                    { "speedMmMin", cc.SpeedMmMin },
                    { "powerPercent", cc.PowerPercent },
                    { "passes", cc.Passes },
                    { "laserMode", cc.GetNormalizedLaserMode() },
                    { "airAssist", cc.AirAssist }
                };
            }

            return new AiToolExecutionOutcome
            {
                ResultJson = AiJsonHelper.Serialize(state),
                HumanSummary = null
            };
        }

        private AiToolExecutionOutcome ListMaterials(Dictionary<string, object> args)
        {
            string query = AiJsonHelper.GetString(args, "query", string.Empty);
            List<AiMaterialPreset> matches = mMaterials.Search(query);

            List<object> items = new List<object>();
            int limit = Math.Min(matches.Count, 20);
            for (int i = 0; i < limit; i++)
            {
                AiMaterialPreset p = matches[i];
                items.Add(new Dictionary<string, object>
                {
                    { "id", p.Id },
                    { "name", p.Name },
                    { "category", p.Category },
                    { "thicknessMm", p.ThicknessMm },
                    { "laserProfile", p.LaserProfileTag },
                    { "engraveSpeedMmMin", p.EngraveSpeedMmMin },
                    { "engraveMinPowerPct", p.EngraveMinPowerPercent },
                    { "engraveMaxPowerPct", p.EngraveMaxPowerPercent },
                    { "engraveMode", p.EngraveLaserMode },
                    { "engraveTool", p.EngraveTool.ToString() },
                    { "qualityLinesPerMm", p.QualityLinesPerMm },
                    { "cutSpeedMmMin", p.CutSpeedMmMin },
                    { "cutPowerPct", p.CutPowerPercent },
                    { "cutPasses", p.CutPasses },
                    { "cutMode", p.CutLaserMode },
                    { "cutAirAssist", p.CutAirAssist },
                    { "notes", p.Notes },
                    { "fromMaterialDb", p.IsFromMaterialDb }
                });
            }

            Dictionary<string, object> resp = new Dictionary<string, object>
            {
                { "count", items.Count },
                { "materials", items }
            };

            return new AiToolExecutionOutcome
            {
                ResultJson = AiJsonHelper.Serialize(resp),
                HumanSummary = "Consultei " + items.Count + " material(is) na biblioteca."
            };
        }

        private AiToolExecutionOutcome SaveMaterialPreset(Dictionary<string, object> args)
        {
            string name = AiJsonHelper.GetString(args, "name", string.Empty);
            if (string.IsNullOrWhiteSpace(name))
                return Error("Informe o nome do material para salvar.");

            List<AiMaterialPreset> existing = mMaterials.Search(name);
            AiMaterialPreset basePreset = existing.Find(x => !x.IsFromMaterialDb && string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase));
            AiMaterialPreset preset = basePreset != null ? basePreset.Clone() : new AiMaterialPreset { Name = name };

            preset.Category = AiJsonHelper.GetString(args, "category", preset.Category);
            preset.ThicknessMm = AiJsonHelper.GetDouble(args, "thickness_mm", preset.ThicknessMm);
            preset.LaserProfileTag = mSettings.MachineProfile != null ? mSettings.MachineProfile.MachineName : preset.LaserProfileTag;
            preset.EngraveSpeedMmMin = AiJsonHelper.GetInt(args, "engrave_speed", preset.EngraveSpeedMmMin);
            preset.EngraveMaxPowerPercent = AiJsonHelper.GetInt(args, "engrave_max_power_pct", preset.EngraveMaxPowerPercent);
            preset.EngraveMinPowerPercent = AiJsonHelper.GetInt(args, "engrave_min_power_pct", preset.EngraveMinPowerPercent);
            preset.EngraveLaserMode = AiJsonHelper.GetString(args, "engrave_mode", preset.EngraveLaserMode);
            preset.CutSpeedMmMin = AiJsonHelper.GetInt(args, "cut_speed", preset.CutSpeedMmMin);
            preset.CutPowerPercent = AiJsonHelper.GetInt(args, "cut_power_pct", preset.CutPowerPercent);
            preset.CutPasses = AiJsonHelper.GetInt(args, "cut_passes", preset.CutPasses);
            preset.CutAirAssist = AiJsonHelper.GetBool(args, "cut_air_assist", preset.CutAirAssist);
            preset.Notes = AiJsonHelper.GetString(args, "notes", preset.Notes);

            AiMaterialPreset saved = mMaterials.Upsert(preset);
            return new AiToolExecutionOutcome
            {
                ResultJson = AiJsonHelper.Serialize(new Dictionary<string, object> { { "status", "saved" }, { "id", saved.Id }, { "name", saved.Name } }),
                HumanSummary = string.Format("Material '{0}' salvo na biblioteca (Gravação: {1} mm/min @ {2}%, Corte: {3} mm/min @ {4}%).", saved.Name, saved.EngraveSpeedMmMin, saved.EngraveMaxPowerPercent, saved.CutSpeedMmMin, saved.CutPowerPercent)
            };
        }

        private AiToolExecutionOutcome ConfigureImageEngraving(Dictionary<string, object> args)
        {
            if (string.IsNullOrWhiteSpace(mWorkspace.ActiveImagePath) || !File.Exists(mWorkspace.ActiveImagePath))
                return Error("Nenhuma imagem está selecionada no momento. Peça ao usuário para abrir ou arrastar uma imagem primeiro.");

            AiRasterJobSnapshot prev = mWorkspace.ActiveImageSnapshot != null
                ? mWorkspace.ActiveImageSnapshot.Clone()
                : new AiRasterJobSnapshot();

            prev.ImagePath = mWorkspace.ActiveImagePath;
            prev.SpeedMmMin = Math.Max(1, Math.Min(mWorkspace.MaxSpeedMmMin, AiJsonHelper.GetInt(args, "speed_mm_min", prev.SpeedMmMin)));
            prev.BorderSpeedMmMin = prev.SpeedMmMin;
            prev.MaxPowerPercent = Math.Max(1, Math.Min(100, AiJsonHelper.GetInt(args, "max_power_pct", prev.MaxPowerPercent)));
            prev.MinPowerPercent = Math.Max(0, Math.Min(prev.MaxPowerPercent, AiJsonHelper.GetInt(args, "min_power_pct", prev.MinPowerPercent)));
            prev.LaserMode = AiJsonHelper.GetString(args, "laser_mode", prev.LaserMode);

            string toolStr = AiJsonHelper.GetString(args, "tool", prev.Tool.ToString());
            ImageProcessor.Tool parsedTool;
            if (Enum.TryParse<ImageProcessor.Tool>(toolStr, true, out parsedTool))
                prev.Tool = parsedTool;

            double? q = AiJsonHelper.GetNullableDouble(args, "quality_lines_mm");
            if (q.HasValue) prev.QualityLinesPerMm = q.Value;

            double? w = AiJsonHelper.GetNullableDouble(args, "width_mm");
            double? h = AiJsonHelper.GetNullableDouble(args, "height_mm");
            if (w.HasValue && h.HasValue)
            {
                prev.WidthMm = w.Value;
                prev.HeightMm = h.Value;
            }
            else if (w.HasValue)
            {
                prev.WidthMm = w.Value;
                prev.HeightMm = 0; // recalc proportional height
            }
            else if (h.HasValue)
            {
                prev.WidthMm = 0; // recalc proportional width
                prev.HeightMm = h.Value;
            }

            double? ox = AiJsonHelper.GetNullableDouble(args, "offset_x_mm");
            double? oy = AiJsonHelper.GetNullableDouble(args, "offset_y_mm");
            if (ox.HasValue) prev.OffsetXMm = ox.Value;
            if (oy.HasValue) prev.OffsetYMm = oy.Value;

            int? bright = AiJsonHelper.GetNullableInt(args, "brightness");
            if (bright.HasValue) prev.Brightness = bright.Value;
            int? contrast = AiJsonHelper.GetNullableInt(args, "contrast");
            if (contrast.HasValue) prev.Contrast = contrast.Value;

            bool preserveCut = AiJsonHelper.GetBool(args, "preserve_cut_around", true);
            AiImageBuildResult res = mWorkspace.ConfigureImageEngraving(prev, preserveCut);

            Dictionary<string, object> payload = new Dictionary<string, object>
            {
                { "status", "engraving_configured" },
                { "tool", res.AppliedSnapshot.Tool.ToString() },
                { "speedMmMin", res.AppliedSnapshot.SpeedMmMin },
                { "minPowerPct", res.AppliedSnapshot.MinPowerPercent },
                { "maxPowerPct", res.AppliedSnapshot.MaxPowerPercent },
                { "laserMode", res.AppliedSnapshot.LaserMode },
                { "widthMm", Math.Round(res.WidthMm, 2) },
                { "heightMm", Math.Round(res.HeightMm, 2) },
                { "commandCount", res.CommandCount }
            };

            return new AiToolExecutionOutcome
            {
                ResultJson = AiJsonHelper.Serialize(payload),
                HumanSummary = string.Format(
                    CultureInfo.InvariantCulture,
                    "Gravação configurada na mesa: {0}, {1} mm/min, potência {2}%, modo {3}, tamanho {4:0.1}×{5:0.1} mm.",
                    res.AppliedSnapshot.Tool,
                    res.AppliedSnapshot.SpeedMmMin,
                    res.AppliedSnapshot.MaxPowerPercent,
                    res.AppliedSnapshot.LaserMode,
                    res.WidthMm,
                    res.HeightMm)
            };
        }

        private AiToolExecutionOutcome ConfigureCutAround(Dictionary<string, object> args)
        {
            if (mWorkspace.LoadedFile == null || mWorkspace.LoadedFile.Count == 0)
                return Error("Não há gravação/trabalho carregado na mesa para adicionar corte em volta. Configure a gravação da imagem primeiro.");

            bool enabled = AiJsonHelper.GetBool(args, "enabled", true);
            if (!enabled)
            {
                mWorkspace.DisableCutAround();
                return new AiToolExecutionOutcome
                {
                    ResultJson = AiJsonHelper.Serialize(new Dictionary<string, object> { { "status", "cut_around_disabled" } }),
                    HumanSummary = "Corte em volta desabilitado; mantida apenas a gravação."
                };
            }

            CutAroundConfig cfg = mWorkspace.LoadedFile.CutAroundConfig != null
                ? mWorkspace.LoadedFile.CutAroundConfig.Clone()
                : new CutAroundConfig();

            cfg.Enabled = true;

            string shapeStr = AiJsonHelper.GetString(args, "shape", cfg.Shape.ToString());
            CutAroundShape shape;
            if (Enum.TryParse<CutAroundShape>(shapeStr, true, out shape))
                cfg.Shape = shape;

            cfg.MarginMm = AiJsonHelper.GetDouble(args, "margin_mm", cfg.MarginMm);
            cfg.CornerRadiusMm = AiJsonHelper.GetDouble(args, "corner_radius_mm", cfg.CornerRadiusMm);
            cfg.SpeedMmMin = Math.Min(mWorkspace.MaxSpeedMmMin, AiJsonHelper.GetInt(args, "speed_mm_min", cfg.SpeedMmMin));
            cfg.PowerPercent = AiJsonHelper.GetInt(args, "power_pct", cfg.PowerPercent);
            cfg.Passes = AiJsonHelper.GetInt(args, "passes", cfg.Passes);
            cfg.LaserMode = AiJsonHelper.GetString(args, "laser_mode", string.IsNullOrWhiteSpace(cfg.LaserMode) ? "M3" : cfg.LaserMode);
            cfg.ZStepMm = AiJsonHelper.GetDouble(args, "z_step_mm", cfg.ZStepMm);
            cfg.AirAssist = AiJsonHelper.GetBool(args, "air_assist", cfg.AirAssist);
            cfg.ValidateAndClamp();

            mWorkspace.ApplyCutAround(cfg);

            var dr = mWorkspace.LoadedFile.Range.DrawingRange;
            Dictionary<string, object> payload = new Dictionary<string, object>
            {
                { "status", "cut_around_applied" },
                { "executionOrder", "EngravingFirst_ThenCutAround" },
                { "shape", cfg.Shape.ToString() },
                { "marginMm", cfg.MarginMm },
                { "speedMmMin", cfg.SpeedMmMin },
                { "powerPercent", cfg.PowerPercent },
                { "passes", cfg.Passes },
                { "laserMode", cfg.GetNormalizedLaserMode() },
                { "airAssist", cfg.AirAssist },
                { "totalWidthMm", dr.ValidRange ? Math.Round((double)dr.Width, 2) : 0.0 },
                { "totalHeightMm", dr.ValidRange ? Math.Round((double)dr.Height, 2) : 0.0 },
                { "totalCommands", mWorkspace.LoadedFile.Count }
            };

            return new AiToolExecutionOutcome
            {
                ResultJson = AiJsonHelper.Serialize(payload),
                HumanSummary = string.Format(
                    CultureInfo.InvariantCulture,
                    "Corte em volta configurado ({0}, margem {1:0.#} mm, {2} mm/min, {3}%, {4} passada(s)). Ordem garantida: 1º Gravação → 2º Corte.",
                    cfg.Shape, cfg.MarginMm, cfg.SpeedMmMin, cfg.PowerPercent, cfg.Passes)
            };
        }

        private AiToolExecutionOutcome PositionJob(Dictionary<string, object> args)
        {
            if (mWorkspace.LoadedFile == null || mWorkspace.LoadedFile.Count == 0)
                return Error("Nenhum trabalho carregado na mesa para reposicionar.");

            bool centerOnBed = AiJsonHelper.GetBool(args, "center_on_bed", false);
            bool resetToOrigin = AiJsonHelper.GetBool(args, "reset_to_origin", false);
            double? moveX = AiJsonHelper.GetNullableDouble(args, "move_to_x_mm");
            double? moveY = AiJsonHelper.GetNullableDouble(args, "move_to_y_mm");
            double? dx = AiJsonHelper.GetNullableDouble(args, "translate_dx_mm");
            double? dy = AiJsonHelper.GetNullableDouble(args, "translate_dy_mm");
            double? rot = AiJsonHelper.GetNullableDouble(args, "rotate_deg");

            bool centerFlag = false;
            if (centerOnBed)
            {
                moveX = mWorkspace.BedWidthMm / 2.0;
                moveY = mWorkspace.BedHeightMm / 2.0;
                centerFlag = true;
            }

            mWorkspace.PositionJob(moveX, moveY, centerFlag, dx, dy, rot, resetToOrigin);

            var dr = mWorkspace.LoadedFile.Range.DrawingRange;
            Dictionary<string, object> payload = new Dictionary<string, object>
            {
                { "status", "positioned" },
                { "minX", dr.ValidRange ? Math.Round((double)dr.X.Min, 2) : 0.0 },
                { "maxX", dr.ValidRange ? Math.Round((double)dr.X.Max, 2) : 0.0 },
                { "minY", dr.ValidRange ? Math.Round((double)dr.Y.Min, 2) : 0.0 },
                { "maxY", dr.ValidRange ? Math.Round((double)dr.Y.Max, 2) : 0.0 }
            };

            return new AiToolExecutionOutcome
            {
                ResultJson = AiJsonHelper.Serialize(payload),
                HumanSummary = centerOnBed
                    ? "Trabalho centralizado na mesa (" + mWorkspace.BedWidthMm + "×" + mWorkspace.BedHeightMm + " mm)."
                    : "Posição do trabalho atualizada na mesa."
            };
        }

        private AiToolExecutionOutcome CreateQuickShape(Dictionary<string, object> args)
        {
            string shapeStr = AiJsonHelper.GetString(args, "shape", "Rectangle");
            ShapeType shapeType;
            if (!Enum.TryParse<ShapeType>(shapeStr, true, out shapeType))
                shapeType = ShapeType.Rectangle;

            QuickShapeConfig cfg = new QuickShapeConfig
            {
                Type = shapeType,
                Width = Math.Max(1.0, AiJsonHelper.GetDouble(args, "width_mm", 50.0)),
                Height = Math.Max(1.0, AiJsonHelper.GetDouble(args, "height_mm", 30.0)),
                Diameter = Math.Max(1.0, AiJsonHelper.GetDouble(args, "diameter_mm", 40.0)),
                Radius = Math.Max(1.0, AiJsonHelper.GetDouble(args, "radius_mm", 25.0)),
                Sides = Math.Max(3, AiJsonHelper.GetInt(args, "sides", 6)),
                TextString = AiJsonHelper.GetString(args, "text", "LASER"),
                Speed = Math.Max(1, Math.Min(mWorkspace.MaxSpeedMmMin, AiJsonHelper.GetInt(args, "speed_mm_min", 600))),
                PowerPct = Math.Max(1, Math.Min(100, AiJsonHelper.GetInt(args, "power_pct", 80))),
                Passes = Math.Max(1, Math.Min(50, AiJsonHelper.GetInt(args, "passes", 1))),
                MaxPwm = mWorkspace.MaxPwm,
                LaserMode = AiJsonHelper.GetString(args, "laser_mode", "M3"),
                AirAssist = false
            };

            string gcode = QuickShapesGenerator.GenerateGCode(cfg);
            mWorkspace.LoadGeneratedGCode(gcode, "QuickShape_" + cfg.Type);

            return new AiToolExecutionOutcome
            {
                ResultJson = AiJsonHelper.Serialize(new Dictionary<string, object>
                {
                    { "status", "quick_shape_created" },
                    { "shape", cfg.Type.ToString() },
                    { "speedMmMin", cfg.Speed },
                    { "powerPct", cfg.PowerPct },
                    { "passes", cfg.Passes }
                }),
                HumanSummary = string.Format("Forma rápida {0} gerada na mesa ({1} mm/min @ {2}%, {3} passada(s)).", cfg.Type, cfg.Speed, cfg.PowerPct, cfg.Passes)
            };
        }

        private AiToolExecutionOutcome CreateMaterialTestGrid(Dictionary<string, object> args)
        {
            string mode = AiJsonHelper.GetString(args, "mode", "Fill");
            mode = mode.Equals("Line", StringComparison.OrdinalIgnoreCase) ? "Line" : "Fill";

            MaterialTestConfig cfg = new MaterialTestConfig
            {
                Title = AiJsonHelper.GetString(args, "title", "TESTE MATERIAL"),
                Mode = mode,
                Columns = Math.Max(2, Math.Min(10, AiJsonHelper.GetInt(args, "columns", 5))),
                Rows = Math.Max(2, Math.Min(10, AiJsonHelper.GetInt(args, "rows", 5))),
                MinSpeed = Math.Max(50, AiJsonHelper.GetInt(args, "min_speed", mode == "Line" ? 100 : 1000)),
                MaxSpeed = Math.Max(100, AiJsonHelper.GetInt(args, "max_speed", mode == "Line" ? 600 : 5000)),
                MinPowerPct = Math.Max(5, Math.Min(100, AiJsonHelper.GetInt(args, "min_power_pct", 20))),
                MaxPowerPct = Math.Max(10, Math.Min(100, AiJsonHelper.GetInt(args, "max_power_pct", 100))),
                Passes = Math.Max(1, Math.Min(20, AiJsonHelper.GetInt(args, "passes", 1))),
                MaxPwm = mWorkspace.MaxPwm,
                LabelPowerS = Math.Max(10, (int)Math.Round(mWorkspace.MaxPwm * 0.25))
            };

            if (cfg.MaxSpeed < cfg.MinSpeed) cfg.MaxSpeed = cfg.MinSpeed + 100;
            if (cfg.MaxPowerPct < cfg.MinPowerPct) cfg.MaxPowerPct = cfg.MinPowerPct;

            string gcode = MaterialTestGenerator.GenerateGCode(cfg);
            mWorkspace.LoadGeneratedGCode(gcode, "MaterialTest_" + cfg.Mode);

            return new AiToolExecutionOutcome
            {
                ResultJson = AiJsonHelper.Serialize(new Dictionary<string, object>
                {
                    { "status", "material_test_created" },
                    { "mode", cfg.Mode },
                    { "grid", cfg.Columns + "x" + cfg.Rows },
                    { "speedRange", cfg.MinSpeed + ".." + cfg.MaxSpeed },
                    { "powerRange", cfg.MinPowerPct + "%.." + cfg.MaxPowerPct + "%" }
                }),
                HumanSummary = string.Format("Grade de teste {0} ({1}×{2}) gerada na mesa.", cfg.Mode, cfg.Columns, cfg.Rows)
            };
        }

        private AiToolExecutionOutcome RequestFraming(Dictionary<string, object> args)
        {
            string mode = AiJsonHelper.GetString(args, "mode", "BoundingBox");
            int? speed = AiJsonHelper.GetNullableInt(args, "speed_mm_min");
            int? powerS = AiJsonHelper.GetNullableInt(args, "guide_power_s");
            int? loops = AiJsonHelper.GetNullableInt(args, "loops");

            AiPendingAction pending = mSafetyGate.CreateFramingAction(mWorkspace, mSettings, mode, speed, powerS, loops);
            return new AiToolExecutionOutcome
            {
                PendingAction = pending,
                ResultJson = AiJsonHelper.Serialize(new Dictionary<string, object>
                {
                    { "status", "awaiting_user_confirmation" },
                    { "actionType", "Framing" },
                    { "actionId", pending.Id },
                    { "summary", pending.Summary },
                    { "warnings", pending.Warnings },
                    { "instruction", "Pergunte explicitamente ao usuário se ele confirma mostrar a área na mesa antes de executar." }
                }),
                HumanSummary = null
            };
        }

        private AiToolExecutionOutcome RequestStartJob()
        {
            AiPendingAction pending = mSafetyGate.CreateStartJobAction(mWorkspace);
            return new AiToolExecutionOutcome
            {
                PendingAction = pending,
                ResultJson = AiJsonHelper.Serialize(new Dictionary<string, object>
                {
                    { "status", "awaiting_user_confirmation" },
                    { "actionType", "StartJob" },
                    { "actionId", pending.Id },
                    { "summary", pending.Summary },
                    { "warnings", pending.Warnings },
                    { "instruction", "Pergunte explicitamente ao usuário se ele confirma iniciar a gravação/corte na máquina." }
                }),
                HumanSummary = null
            };
        }

        private AiToolExecutionOutcome RequestMachineAction(Dictionary<string, object> args)
        {
            string actionStr = AiJsonHelper.GetString(args, "action", "GoOrigin");
            AiMachineActionType ma;
            if (!Enum.TryParse<AiMachineActionType>(actionStr, true, out ma))
                ma = AiMachineActionType.GoOrigin;

            AiPendingAction pending = mSafetyGate.CreateMachineAction(mWorkspace, ma);
            return new AiToolExecutionOutcome
            {
                PendingAction = pending,
                ResultJson = AiJsonHelper.Serialize(new Dictionary<string, object>
                {
                    { "status", "awaiting_user_confirmation" },
                    { "actionType", "MachineAction" },
                    { "machineAction", ma.ToString() },
                    { "actionId", pending.Id },
                    { "summary", pending.Summary },
                    { "warnings", pending.Warnings }
                }),
                HumanSummary = null
            };
        }

        private static AiToolExecutionOutcome Error(string message)
        {
            return new AiToolExecutionOutcome
            {
                ResultJson = AiJsonHelper.Serialize(new Dictionary<string, object>
                {
                    { "status", "error" },
                    { "error", message ?? "Erro desconhecido." }
                }),
                HumanSummary = "Aviso: " + message
            };
        }
    }
}
