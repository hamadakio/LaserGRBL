using LaserGRBL.RasterConverter;
using System;
using System.Collections.Generic;

namespace LaserGRBL.AI
{
    public enum AiProviderType
    {
        OpenAI = 0,
        Gemini = 1,
        Anthropic = 2,
        OpenAICompatible = 3
    }

    public enum AiLaserType
    {
        Diode = 0,
        CO2 = 1,
        Fiber = 2,
        Infrared = 3
    }

    public class AiMachineProfile
    {
        public string MachineName { get; set; } = "Laser Diodo 10W";
        public AiLaserType LaserType { get; set; } = AiLaserType.Diode;
        public double OpticalPowerWatts { get; set; } = 10.0;
        public bool HasAirAssist { get; set; } = false;
        public int DefaultFramingSpeed { get; set; } = 2000;
        public int DefaultFramingPowerS { get; set; } = 2;
        public int DefaultFramingLoops { get; set; } = 1;

        public AiMachineProfile Clone()
        {
            return new AiMachineProfile
            {
                MachineName = MachineName,
                LaserType = LaserType,
                OpticalPowerWatts = OpticalPowerWatts,
                HasAirAssist = HasAirAssist,
                DefaultFramingSpeed = DefaultFramingSpeed,
                DefaultFramingPowerS = DefaultFramingPowerS,
                DefaultFramingLoops = DefaultFramingLoops
            };
        }

        public void ValidateAndClamp()
        {
            if (string.IsNullOrWhiteSpace(MachineName))
                MachineName = "Laser GRBL";

            if (!Enum.IsDefined(typeof(AiLaserType), LaserType))
                LaserType = AiLaserType.Diode;

            if (double.IsNaN(OpticalPowerWatts) || double.IsInfinity(OpticalPowerWatts) || OpticalPowerWatts <= 0.1)
                OpticalPowerWatts = 10.0;

            if (DefaultFramingSpeed < 100)
                DefaultFramingSpeed = 100;
            else if (DefaultFramingSpeed > 20000)
                DefaultFramingSpeed = 20000;

            if (DefaultFramingPowerS < 0)
                DefaultFramingPowerS = 0;
            else if (DefaultFramingPowerS > 100)
                DefaultFramingPowerS = 100;

            if (DefaultFramingLoops < 1)
                DefaultFramingLoops = 1;
            else if (DefaultFramingLoops > 20)
                DefaultFramingLoops = 20;
        }
    }

    public class AiRasterJobSnapshot
    {
        public string ImagePath { get; set; }
        public ImageProcessor.Tool Tool { get; set; } = ImageProcessor.Tool.Line2Line;
        public ImageProcessor.Direction Direction { get; set; } = ImageProcessor.Direction.Horizontal;
        public ImageTransform.DitheringMode DitheringMode { get; set; } = ImageTransform.DitheringMode.FloydSteinberg;
        public double QualityLinesPerMm { get; set; } = 8.0;
        public int SpeedMmMin { get; set; } = 3000;
        public int BorderSpeedMmMin { get; set; } = 1000;
        public int MinPowerPercent { get; set; } = 0;
        public int MaxPowerPercent { get; set; } = 50;
        public string LaserMode { get; set; } = "M4";
        public double WidthMm { get; set; } = 80.0;
        public double HeightMm { get; set; } = 0.0; // 0 = auto aspect ratio
        public double OffsetXMm { get; set; } = 0.0;
        public double OffsetYMm { get; set; } = 0.0;
        public int Brightness { get; set; } = 100;
        public int Contrast { get; set; } = 100;
        public bool WhiteClip { get; set; } = false;

        public AiRasterJobSnapshot Clone()
        {
            return (AiRasterJobSnapshot)MemberwiseClone();
        }
    }

    public class AiSettings
    {
        private const string SettingsKey = "AI.SettingsJson";

        public AiProviderType Provider { get; set; } = AiProviderType.OpenAI;
        public Dictionary<string, string> EncryptedApiKeys { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> SelectedModels { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public string CustomBaseUrl { get; set; } = "https://openrouter.ai/api/v1";
        public double Temperature { get; set; } = 0.2;
        public bool AllowImageVision { get; set; } = true;
        public int MaxVisionImagePx { get; set; } = 512;
        public int RequestTimeoutSeconds { get; set; } = 90;
        public AiMachineProfile MachineProfile { get; set; } = new AiMachineProfile();

        public string GetApiKey(AiProviderType? provider = null)
        {
            AiProviderType target = provider ?? Provider;
            string key = target.ToString();
            string enc;
            if (EncryptedApiKeys != null && EncryptedApiKeys.TryGetValue(key, out enc))
                return AiSecretStore.Unprotect(enc);

            return string.Empty;
        }

        public void SetApiKey(string plainApiKey, AiProviderType? provider = null)
        {
            if (EncryptedApiKeys == null)
                EncryptedApiKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            AiProviderType target = provider ?? Provider;
            string key = target.ToString();
            if (string.IsNullOrWhiteSpace(plainApiKey))
                EncryptedApiKeys[key] = string.Empty;
            else
                EncryptedApiKeys[key] = AiSecretStore.Protect(plainApiKey.Trim());
        }

        public string GetSelectedModel(AiProviderType? provider = null)
        {
            AiProviderType target = provider ?? Provider;
            string key = target.ToString();
            string model;
            if (SelectedModels != null && SelectedModels.TryGetValue(key, out model) && !string.IsNullOrWhiteSpace(model))
                return model.Trim();

            return GetDefaultModel(target);
        }

        public void SetSelectedModel(string modelId, AiProviderType? provider = null)
        {
            if (SelectedModels == null)
                SelectedModels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            AiProviderType target = provider ?? Provider;
            SelectedModels[target.ToString()] = string.IsNullOrWhiteSpace(modelId) ? GetDefaultModel(target) : modelId.Trim();
        }

        public string GetEffectiveBaseUrl(AiProviderType? provider = null)
        {
            AiProviderType target = provider ?? Provider;
            if (target == AiProviderType.OpenAICompatible)
            {
                string custom = string.IsNullOrWhiteSpace(CustomBaseUrl) ? GetDefaultBaseUrl(target) : CustomBaseUrl.Trim();
                return custom.TrimEnd('/');
            }

            return GetDefaultBaseUrl(target);
        }

        public static string GetDefaultBaseUrl(AiProviderType provider)
        {
            switch (provider)
            {
                case AiProviderType.OpenAI:
                    return "https://api.openai.com/v1";
                case AiProviderType.Gemini:
                    return "https://generativelanguage.googleapis.com/v1beta";
                case AiProviderType.Anthropic:
                    return "https://api.anthropic.com/v1";
                case AiProviderType.OpenAICompatible:
                    return "https://openrouter.ai/api/v1";
                default:
                    return "https://api.openai.com/v1";
            }
        }

        public static string GetDefaultModel(AiProviderType provider)
        {
            switch (provider)
            {
                case AiProviderType.OpenAI:
                    return "gpt-4o-mini";
                case AiProviderType.Gemini:
                    return "gemini-2.5-flash";
                case AiProviderType.Anthropic:
                    return "claude-sonnet-4-20250514";
                case AiProviderType.OpenAICompatible:
                    return "openai/gpt-4o-mini";
                default:
                    return "gpt-4o-mini";
            }
        }

        public static List<AiModelInfo> GetFallbackModels(AiProviderType provider)
        {
            List<AiModelInfo> list = new List<AiModelInfo>();
            switch (provider)
            {
                case AiProviderType.OpenAI:
                    list.Add(new AiModelInfo("gpt-4o-mini", "GPT-4o Mini", true));
                    list.Add(new AiModelInfo("gpt-4o", "GPT-4o", true));
                    list.Add(new AiModelInfo("gpt-4.1-mini", "GPT-4.1 Mini", true));
                    list.Add(new AiModelInfo("gpt-4.1", "GPT-4.1", true));
                    break;
                case AiProviderType.Gemini:
                    list.Add(new AiModelInfo("gemini-2.5-flash", "Gemini 2.5 Flash", true));
                    list.Add(new AiModelInfo("gemini-2.5-pro", "Gemini 2.5 Pro", true));
                    list.Add(new AiModelInfo("gemini-2.0-flash", "Gemini 2.0 Flash", true));
                    break;
                case AiProviderType.Anthropic:
                    list.Add(new AiModelInfo("claude-sonnet-4-20250514", "Claude Sonnet 4", true));
                    list.Add(new AiModelInfo("claude-3-7-sonnet-latest", "Claude 3.7 Sonnet", true));
                    list.Add(new AiModelInfo("claude-3-5-haiku-latest", "Claude 3.5 Haiku", true));
                    break;
                case AiProviderType.OpenAICompatible:
                    list.Add(new AiModelInfo("openai/gpt-4o-mini", "openai/gpt-4o-mini", true));
                    list.Add(new AiModelInfo("qwen2.5:14b", "qwen2.5:14b (Ollama)", false));
                    list.Add(new AiModelInfo("llama3.2-vision", "llama3.2-vision (Ollama)", true));
                    break;
            }
            return list;
        }

        public static bool IsLocalEndpoint(string url)
        {
            if (string.IsNullOrWhiteSpace(url))
                return false;

            Uri uri;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out uri))
                return false;

            string host = uri.Host ?? string.Empty;
            return host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
                || host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase)
                || host.Equals("::1", StringComparison.OrdinalIgnoreCase)
                || host.Equals("[::1]", StringComparison.OrdinalIgnoreCase);
        }

        public void ValidateAndClamp()
        {
            if (!Enum.IsDefined(typeof(AiProviderType), Provider))
                Provider = AiProviderType.OpenAI;

            if (EncryptedApiKeys == null)
                EncryptedApiKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            if (SelectedModels == null)
                SelectedModels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            if (string.IsNullOrWhiteSpace(CustomBaseUrl))
                CustomBaseUrl = GetDefaultBaseUrl(AiProviderType.OpenAICompatible);

            if (double.IsNaN(Temperature) || double.IsInfinity(Temperature))
                Temperature = 0.2;
            else if (Temperature < 0.0)
                Temperature = 0.0;
            else if (Temperature > 1.5)
                Temperature = 1.5;

            if (MaxVisionImagePx < 128)
                MaxVisionImagePx = 128;
            else if (MaxVisionImagePx > 1024)
                MaxVisionImagePx = 1024;

            if (RequestTimeoutSeconds < 10)
                RequestTimeoutSeconds = 10;
            else if (RequestTimeoutSeconds > 300)
                RequestTimeoutSeconds = 300;

            if (MachineProfile == null)
                MachineProfile = new AiMachineProfile();

            MachineProfile.ValidateAndClamp();
        }

        public AiSettings Clone()
        {
            AiSettings copy = new AiSettings
            {
                Provider = Provider,
                CustomBaseUrl = CustomBaseUrl,
                Temperature = Temperature,
                AllowImageVision = AllowImageVision,
                MaxVisionImagePx = MaxVisionImagePx,
                RequestTimeoutSeconds = RequestTimeoutSeconds,
                MachineProfile = MachineProfile != null ? MachineProfile.Clone() : new AiMachineProfile(),
                EncryptedApiKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                SelectedModels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            };

            if (EncryptedApiKeys != null)
            {
                foreach (KeyValuePair<string, string> kvp in EncryptedApiKeys)
                    copy.EncryptedApiKeys[kvp.Key] = kvp.Value;
            }

            if (SelectedModels != null)
            {
                foreach (KeyValuePair<string, string> kvp in SelectedModels)
                    copy.SelectedModels[kvp.Key] = kvp.Value;
            }

            return copy;
        }

        public string ToJson()
        {
            ValidateAndClamp();
            Dictionary<string, object> root = new Dictionary<string, object>();
            root["Provider"] = (int)Provider;
            root["EncryptedApiKeys"] = EncryptedApiKeys;
            root["SelectedModels"] = SelectedModels;
            root["CustomBaseUrl"] = CustomBaseUrl;
            root["Temperature"] = Temperature;
            root["AllowImageVision"] = AllowImageVision;
            root["MaxVisionImagePx"] = MaxVisionImagePx;
            root["RequestTimeoutSeconds"] = RequestTimeoutSeconds;

            Dictionary<string, object> mp = new Dictionary<string, object>();
            mp["MachineName"] = MachineProfile.MachineName;
            mp["LaserType"] = (int)MachineProfile.LaserType;
            mp["OpticalPowerWatts"] = MachineProfile.OpticalPowerWatts;
            mp["HasAirAssist"] = MachineProfile.HasAirAssist;
            mp["DefaultFramingSpeed"] = MachineProfile.DefaultFramingSpeed;
            mp["DefaultFramingPowerS"] = MachineProfile.DefaultFramingPowerS;
            mp["DefaultFramingLoops"] = MachineProfile.DefaultFramingLoops;
            root["MachineProfile"] = mp;

            return AiJsonHelper.Serialize(root);
        }

        public static AiSettings FromJson(string json)
        {
            AiSettings s = new AiSettings();
            if (string.IsNullOrWhiteSpace(json))
            {
                s.ValidateAndClamp();
                return s;
            }

            try
            {
                Dictionary<string, object> root = AiJsonHelper.DeserializeDict(json);
                int provVal = AiJsonHelper.GetInt(root, "Provider", 0);
                if (Enum.IsDefined(typeof(AiProviderType), provVal))
                    s.Provider = (AiProviderType)provVal;

                Dictionary<string, object> keys = AiJsonHelper.GetDict(root, "EncryptedApiKeys");
                if (keys != null)
                {
                    foreach (KeyValuePair<string, object> kvp in keys)
                        s.EncryptedApiKeys[kvp.Key] = Convert.ToString(kvp.Value) ?? string.Empty;
                }

                Dictionary<string, object> models = AiJsonHelper.GetDict(root, "SelectedModels");
                if (models != null)
                {
                    foreach (KeyValuePair<string, object> kvp in models)
                        s.SelectedModels[kvp.Key] = Convert.ToString(kvp.Value) ?? string.Empty;
                }

                s.CustomBaseUrl = AiJsonHelper.GetString(root, "CustomBaseUrl", s.CustomBaseUrl);
                s.Temperature = AiJsonHelper.GetDouble(root, "Temperature", s.Temperature);
                s.AllowImageVision = AiJsonHelper.GetBool(root, "AllowImageVision", s.AllowImageVision);
                s.MaxVisionImagePx = AiJsonHelper.GetInt(root, "MaxVisionImagePx", s.MaxVisionImagePx);
                s.RequestTimeoutSeconds = AiJsonHelper.GetInt(root, "RequestTimeoutSeconds", s.RequestTimeoutSeconds);

                Dictionary<string, object> mp = AiJsonHelper.GetDict(root, "MachineProfile");
                if (mp != null)
                {
                    s.MachineProfile.MachineName = AiJsonHelper.GetString(mp, "MachineName", s.MachineProfile.MachineName);
                    int lt = AiJsonHelper.GetInt(mp, "LaserType", 0);
                    if (Enum.IsDefined(typeof(AiLaserType), lt))
                        s.MachineProfile.LaserType = (AiLaserType)lt;
                    s.MachineProfile.OpticalPowerWatts = AiJsonHelper.GetDouble(mp, "OpticalPowerWatts", s.MachineProfile.OpticalPowerWatts);
                    s.MachineProfile.HasAirAssist = AiJsonHelper.GetBool(mp, "HasAirAssist", s.MachineProfile.HasAirAssist);
                    s.MachineProfile.DefaultFramingSpeed = AiJsonHelper.GetInt(mp, "DefaultFramingSpeed", s.MachineProfile.DefaultFramingSpeed);
                    s.MachineProfile.DefaultFramingPowerS = AiJsonHelper.GetInt(mp, "DefaultFramingPowerS", s.MachineProfile.DefaultFramingPowerS);
                    s.MachineProfile.DefaultFramingLoops = AiJsonHelper.GetInt(mp, "DefaultFramingLoops", s.MachineProfile.DefaultFramingLoops);
                }
            }
            catch
            {
                // Return defaults on malformed json
            }

            s.ValidateAndClamp();
            return s;
        }

        public static AiSettings Load()
        {
            string json = Settings.GetObject<string>(SettingsKey, null);
            return FromJson(json);
        }

        public void Save()
        {
            Settings.SetObject(SettingsKey, ToJson(), true);
        }
    }
}
