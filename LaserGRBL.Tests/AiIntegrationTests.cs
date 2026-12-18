using LaserGRBL.AI;
using LaserGRBL.LightBurn;
using LaserGRBL.RasterConverter;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xunit;

namespace LaserGRBL.Tests
{
    public class AiIntegrationTests
    {
        #region Test Helpers & Fakes

        private class MockHttpHandler : HttpMessageHandler
        {
            private readonly Func<HttpRequestMessage, string, HttpResponseMessage> mResponder;
            public List<string> RequestUrls { get; private set; } = new List<string>();
            public List<string> RequestBodies { get; private set; } = new List<string>();
            public List<HttpRequestMessage> Requests { get; private set; } = new List<HttpRequestMessage>();

            public MockHttpHandler(Func<HttpRequestMessage, string, HttpResponseMessage> responder)
            {
                mResponder = responder;
            }

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                string body = request.Content != null ? await request.Content.ReadAsStringAsync().ConfigureAwait(false) : string.Empty;
                Requests.Add(request);
                RequestUrls.Add(request.RequestUri.ToString());
                RequestBodies.Add(body);
                return mResponder(request, body);
            }
        }

        private class FakeAiClient : IAiProviderClient
        {
            private readonly Queue<Func<IList<AiMessage>, AiChatResponse>> mScript = new Queue<Func<IList<AiMessage>, AiChatResponse>>();
            public List<List<AiMessage>> CapturedConversations { get; private set; } = new List<List<AiMessage>>();

            public void Enqueue(Func<IList<AiMessage>, AiChatResponse> handler)
            {
                mScript.Enqueue(handler);
            }

            public Task<AiChatResponse> ChatAsync(AiSettings settings, IList<AiMessage> messages, IList<AiToolDefinition> tools, CancellationToken ct)
            {
                CapturedConversations.Add(new List<AiMessage>(messages));
                if (mScript.Count == 0)
                    return Task.FromResult(new AiChatResponse { Text = "Sem respostas simuladas restantes." });

                AiChatResponse resp = mScript.Dequeue()(messages);
                return Task.FromResult(resp);
            }

            public Task<List<AiModelInfo>> ListModelsAsync(AiSettings settings, CancellationToken ct)
            {
                return Task.FromResult(AiSettings.GetFallbackModels(settings.Provider));
            }

            public Task<string> TestConnectionAsync(AiSettings settings, CancellationToken ct)
            {
                return Task.FromResult("OK");
            }
        }

        private class InMemoryLaserWorkspace : IAiLaserWorkspace
        {
            public bool IsConnected { get; set; } = true;
            public bool CanSendFile { get; set; } = true;
            public string MachineStatusText { get; set; } = "Idle";
            public double BedWidthMm { get; set; } = 300.0;
            public double BedHeightMm { get; set; } = 300.0;
            public bool EnforceBedLimits { get; set; } = true;
            public int MaxPwm { get; set; } = 1000;
            public int MaxSpeedMmMin { get; set; } = 10000;

            public GrblFile LoadedFile { get; private set; } = new GrblFile();
            public string ActiveImagePath { get; private set; }
            public AiRasterJobSnapshot ActiveImageSnapshot { get; private set; }

            public List<string> ExecutedFramingGCodes { get; private set; } = new List<string>();
            public int RunProgramCount { get; private set; } = 0;
            public List<AiMachineActionType> ExecutedMachineActions { get; private set; } = new List<AiMachineActionType>();

            public void SetActiveImage(string imagePath, AiRasterJobSnapshot snapshot)
            {
                ActiveImagePath = imagePath;
                if (snapshot != null) ActiveImageSnapshot = snapshot;
            }

            public AiImageBuildResult ConfigureImageEngraving(AiRasterJobSnapshot request, bool preserveCutAround = true)
            {
                string path = (request != null && !string.IsNullOrWhiteSpace(request.ImagePath)) ? request.ImagePath : ActiveImagePath;
                AiImageBuildResult res = AiImageJobBuilder.BuildEngravingFromImage(path, request, LoadedFile, null, MaxPwm, preserveCutAround);
                ActiveImagePath = path;
                ActiveImageSnapshot = res.AppliedSnapshot;
                return res;
            }

            public void ApplyCutAround(CutAroundConfig config)
            {
                LoadedFile.ApplyCutAround(config, new CutMachineOptions { MaxPWM = MaxPwm, HardwarePwm = true });
            }

            public void DisableCutAround()
            {
                LoadedFile.DisableCutAround();
            }

            public void PositionJob(double? moveToX, double? moveToY, bool centerOnTarget, double? translateDx, double? translateDy, double? rotateDeg, bool resetToOrigin)
            {
                if (rotateDeg.HasValue && Math.Abs(rotateDeg.Value) > 0.01)
                    LoadedFile.Rotate((decimal)rotateDeg.Value);
                if (resetToOrigin)
                    LoadedFile.ResetToOrigin();
                if (moveToX.HasValue || moveToY.HasValue)
                    LoadedFile.MoveTo((decimal)(moveToX ?? 0), (decimal)(moveToY ?? 0), centerOnTarget);
                if (translateDx.HasValue || translateDy.HasValue)
                    LoadedFile.Translate((decimal)(translateDx ?? 0), (decimal)(translateDy ?? 0));
            }

            public void LoadGeneratedGCode(string gcode, string jobName)
            {
                string[] lines = (gcode ?? string.Empty).Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
                LoadedFile.LoadCommands(lines, jobName, false);
            }

            public void ExecuteFramingGCode(string gcode)
            {
                ExecutedFramingGCodes.Add(gcode);
            }

            public void RunProgram()
            {
                RunProgramCount++;
            }

            public void ExecuteMachineAction(AiMachineActionType action)
            {
                ExecutedMachineActions.Add(action);
            }
        }

        private static string CreateTempHighContrastImage(int width = 60, int height = 40)
        {
            string path = Path.Combine(Path.GetTempPath(), "lasergrbl_ai_test_" + Guid.NewGuid().ToString("N") + ".png");
            using (Bitmap bmp = new Bitmap(width, height))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.White);
                using (SolidBrush br = new SolidBrush(Color.Black))
                {
                    g.FillRectangle(br, 8, 6, width - 16, height - 12);
                }
                bmp.Save(path, ImageFormat.Png);
            }
            return path;
        }

        private static HttpResponseMessage JsonResponse(string json, HttpStatusCode status = HttpStatusCode.OK)
        {
            return new HttpResponseMessage(status)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
        }

        #endregion

        [Fact]
        public void SecretStore_ProtectAndUnprotect_RoundTripsAndHandlesInvalidInputs()
        {
            string secret = "sk-test-lasergrbl-1234567890";
            string encrypted = AiSecretStore.Protect(secret);

            Assert.False(string.IsNullOrWhiteSpace(encrypted));
            Assert.NotEqual(secret, encrypted);
            Assert.Equal(secret, AiSecretStore.Unprotect(encrypted));
            Assert.Equal(string.Empty, AiSecretStore.Protect(string.Empty));
            Assert.Equal(string.Empty, AiSecretStore.Unprotect("not-valid-base64!!!"));
        }

        [Fact]
        public void AiSettings_JsonRoundTrip_PreservesProviderKeysModelsAndLaserProfile()
        {
            AiSettings s = new AiSettings();
            s.Provider = AiProviderType.Gemini;
            s.SetApiKey("AIzaSyFakeSecretKey123", AiProviderType.Gemini);
            s.SetSelectedModel("gemini-2.5-pro", AiProviderType.Gemini);
            s.AllowImageVision = false;
            s.MachineProfile.MachineName = "Sculpfun S30 Pro";
            s.MachineProfile.LaserType = AiLaserType.Diode;
            s.MachineProfile.OpticalPowerWatts = 20.0;
            s.MachineProfile.HasAirAssist = true;
            s.MachineProfile.DefaultFramingSpeed = 2500;

            string json = s.ToJson();
            Assert.DoesNotContain("AIzaSyFakeSecretKey123", json); // Never stored in plaintext

            AiSettings restored = AiSettings.FromJson(json);
            Assert.Equal(AiProviderType.Gemini, restored.Provider);
            Assert.Equal("AIzaSyFakeSecretKey123", restored.GetApiKey(AiProviderType.Gemini));
            Assert.Equal("gemini-2.5-pro", restored.GetSelectedModel(AiProviderType.Gemini));
            Assert.False(restored.AllowImageVision);
            Assert.Equal("Sculpfun S30 Pro", restored.MachineProfile.MachineName);
            Assert.Equal(20.0, restored.MachineProfile.OpticalPowerWatts);
            Assert.True(restored.MachineProfile.HasAirAssist);
            Assert.Equal(2500, restored.MachineProfile.DefaultFramingSpeed);
        }

        [Fact]
        public async Task ProviderClient_OpenAi_ChatToolCallsVisionAndListModels()
        {
            MockHttpHandler handler = new MockHttpHandler((req, body) =>
            {
                if (req.Method == HttpMethod.Get && req.RequestUri.AbsolutePath.EndsWith("/models"))
                {
                    return JsonResponse("{\"data\":[{\"id\":\"gpt-4o-mini\"},{\"id\":\"text-embedding-3-small\"},{\"id\":\"gpt-4o\"}]}");
                }

                return JsonResponse(@"{
                    ""choices"": [{
                        ""finish_reason"": ""tool_calls"",
                        ""message"": {
                            ""role"": ""assistant"",
                            ""content"": null,
                            ""tool_calls"": [{
                                ""id"": ""call_1"",
                                ""type"": ""function"",
                                ""function"": { ""name"": ""list_materials"", ""arguments"": ""{\""query\"":\""MDF 3mm\""}"" }
                            }]
                        }
                    }],
                    ""usage"": { ""prompt_tokens"": 50, ""completion_tokens"": 15 }
                }");
            });

            AiSettings settings = new AiSettings { Provider = AiProviderType.OpenAI };
            settings.SetApiKey("sk-openai-test");
            settings.SetSelectedModel("gpt-4o-mini");

            AiProviderClient client = new AiProviderClient(handler);
            List<AiModelInfo> models = await client.ListModelsAsync(settings, CancellationToken.None);
            Assert.Equal(2, models.Count); // embedding filtered out
            Assert.Contains(models, m => m.Id == "gpt-4o-mini" && m.SupportsVision);

            List<AiMessage> msgs = new List<AiMessage>
            {
                AiMessage.System("Sys"),
                AiMessage.User("Cortar MDF 3mm", "AQID", "image/jpeg")
            };
            AiChatResponse resp = await client.ChatAsync(settings, msgs, AiToolDefinitions.GetAll(), CancellationToken.None);

            Assert.Single(resp.ToolCalls);
            Assert.Equal("list_materials", resp.ToolCalls[0].Name);
            Assert.Equal("MDF 3mm", AiJsonHelper.GetString(resp.ToolCalls[0].Arguments, "query"));
            Assert.Contains("image_url", handler.RequestBodies[1]);
            Assert.Equal("Bearer sk-openai-test", handler.Requests[1].Headers.Authorization.ToString());
        }

        [Fact]
        public async Task ProviderClient_Gemini_ChatFunctionCallHeaderAndListModels()
        {
            MockHttpHandler handler = new MockHttpHandler((req, body) =>
            {
                if (req.Method == HttpMethod.Get)
                {
                    return JsonResponse(@"{
                        ""models"": [
                            { ""name"": ""models/gemini-2.5-flash"", ""displayName"": ""Gemini 2.5 Flash"", ""supportedGenerationMethods"": [""generateContent""] },
                            { ""name"": ""models/embedding-001"", ""displayName"": ""Embedding"", ""supportedGenerationMethods"": [""embedContent""] }
                        ]
                    }");
                }

                return JsonResponse(@"{
                    ""candidates"": [{
                        ""finishReason"": ""STOP"",
                        ""content"": {
                            ""parts"": [
                                { ""text"": ""Configurando corte..."" },
                                { ""functionCall"": { ""name"": ""configure_cut_around"", ""args"": { ""enabled"": true, ""speed_mm_min"": 180, ""power_pct"": 98 } } }
                            ]
                        }
                    }]
                }");
            });

            AiSettings settings = new AiSettings { Provider = AiProviderType.Gemini };
            settings.SetApiKey("AIzaGeminiTestKey");
            settings.SetSelectedModel("gemini-2.5-flash");

            AiProviderClient client = new AiProviderClient(handler);
            List<AiModelInfo> models = await client.ListModelsAsync(settings, CancellationToken.None);
            Assert.Single(models);
            Assert.Equal("gemini-2.5-flash", models[0].Id);
            Assert.True(handler.Requests[0].Headers.Contains("x-goog-api-key"));
            Assert.DoesNotContain("AIzaGeminiTestKey", handler.RequestUrls[0]);

            List<AiMessage> msgs = new List<AiMessage>
            {
                AiMessage.System("Sys"),
                AiMessage.User("Analisar imagem", "AQID", "image/jpeg")
            };
            AiChatResponse resp = await client.ChatAsync(settings, msgs, AiToolDefinitions.GetAll(), CancellationToken.None);
            Assert.Contains("Configurando corte", resp.Text);
            Assert.Single(resp.ToolCalls);
            Assert.Equal("configure_cut_around", resp.ToolCalls[0].Name);
            Assert.Equal(180, AiJsonHelper.GetInt(resp.ToolCalls[0].Arguments, "speed_mm_min"));
            Assert.Contains("inlineData", handler.RequestBodies[1]);
        }

        [Fact]
        public async Task ProviderClient_Gemini_PreservesThoughtSignatureAndGroupsParallelFunctionResponses()
        {
            int callIndex = 0;
            MockHttpHandler handler = new MockHttpHandler((req, body) =>
            {
                callIndex++;
                if (callIndex == 1)
                {
                    return JsonResponse(@"{
                        ""candidates"": [{
                            ""finishReason"": ""STOP"",
                            ""content"": {
                                ""parts"": [
                                    { ""thought"": true, ""text"": ""Internal thinking trace should stay hidden."" },
                                    { ""functionCall"": { ""name"": ""get_workspace_state"", ""args"": {} }, ""thoughtSignature"": ""sig_abc_123"" },
                                    { ""functionCall"": { ""name"": ""list_materials"", ""args"": { ""query"": ""MDF 3mm"" } } }
                                ]
                            }
                        }]
                    }");
                }

                return JsonResponse(@"{
                    ""candidates"": [{
                        ""finishReason"": ""STOP"",
                        ""content"": {
                            ""parts"": [{ ""text"": ""Encontrei o MDF 3mm!"" }]
                        }
                    }]
                }");
            });

            AiSettings settings = new AiSettings { Provider = AiProviderType.Gemini };
            settings.SetApiKey("AIzaGeminiTestKey");
            settings.SetSelectedModel("gemini-2.5-flash");

            AiProviderClient client = new AiProviderClient(handler);
            List<AiMessage> msgs = new List<AiMessage>
            {
                AiMessage.System("Sys"),
                AiMessage.User("MDF 3mm")
            };

            AiChatResponse turn1 = await client.ChatAsync(settings, msgs, AiToolDefinitions.GetAll(), CancellationToken.None);
            Assert.Equal(string.Empty, turn1.Text); // internal thought text excluded from visible output
            Assert.Equal(2, turn1.ToolCalls.Count);
            Assert.Equal("sig_abc_123", turn1.ToolCalls[0].ThoughtSignature);

            // Replay assistant turn + 2 consecutive tool results into Turn 2
            msgs.Add(AiMessage.Assistant(turn1.Text, turn1.ToolCalls, turn1.ProviderOrigin, turn1.RawProviderParts));
            msgs.Add(AiMessage.ToolResult(turn1.ToolCalls[0].Id, turn1.ToolCalls[0].Name, "{\"bedWidthMm\":300}"));
            msgs.Add(AiMessage.ToolResult(turn1.ToolCalls[1].Id, turn1.ToolCalls[1].Name, "{\"count\":1}"));

            AiChatResponse turn2 = await client.ChatAsync(settings, msgs, AiToolDefinitions.GetAll(), CancellationToken.None);
            Assert.Equal("Encontrei o MDF 3mm!", turn2.Text);

            string secondRequestBody = handler.RequestBodies[1];
            Assert.Contains("thoughtSignature", secondRequestBody);
            Assert.Contains("sig_abc_123", secondRequestBody);

            // Verify both functionResponse parts are grouped inside a single user turn in contents
            Dictionary<string, object> sentPayload = AiJsonHelper.DeserializeDict(secondRequestBody);
            List<object> sentContents = AiJsonHelper.GetList(sentPayload, "contents");
            Assert.Equal(3, sentContents.Count); // [user prompt, model tool calls, user grouped tool responses]
            Dictionary<string, object> groupedToolTurn = sentContents[2] as Dictionary<string, object>;
            Assert.Equal("user", AiJsonHelper.GetString(groupedToolTurn, "role"));
            List<object> groupedParts = AiJsonHelper.GetList(groupedToolTurn, "parts");
            Assert.Equal(2, groupedParts.Count);
        }

        [Fact]
        public async Task ProviderClient_Anthropic_ChatToolUseAndHeaders()
        {
            MockHttpHandler handler = new MockHttpHandler((req, body) =>
            {
                if (req.Method == HttpMethod.Get)
                {
                    return JsonResponse("{\"data\":[{\"id\":\"claude-sonnet-4-20250514\",\"display_name\":\"Claude Sonnet 4\"}]}");
                }

                return JsonResponse(@"{
                    ""stop_reason"": ""tool_use"",
                    ""content"": [
                        { ""type"": ""text"", ""text"": ""Vou buscar os materiais."" },
                        { ""type"": ""tool_use"", ""id"": ""toolu_1"", ""name"": ""list_materials"", ""input"": { ""query"": ""MDF"" } }
                    ]
                }");
            });

            AiSettings settings = new AiSettings { Provider = AiProviderType.Anthropic };
            settings.SetApiKey("sk-ant-test");
            settings.SetSelectedModel("claude-sonnet-4-20250514");

            AiProviderClient client = new AiProviderClient(handler);
            List<AiModelInfo> models = await client.ListModelsAsync(settings, CancellationToken.None);
            Assert.Single(models);

            AiChatResponse resp = await client.ChatAsync(
                settings,
                new List<AiMessage> { AiMessage.System("Sys"), AiMessage.User("MDF 3mm") },
                AiToolDefinitions.GetAll(),
                CancellationToken.None);

            Assert.Single(resp.ToolCalls);
            Assert.Equal("list_materials", resp.ToolCalls[0].Name);
            Assert.Equal("sk-ant-test", handler.Requests[1].Headers.GetValues("x-api-key").First());
            Assert.Equal("2023-06-01", handler.Requests[1].Headers.GetValues("anthropic-version").First());
        }

        [Fact]
        public async Task ProviderClient_OpenAICompatibleLocalhost_AllowsEmptyKeyAndMapsErrors()
        {
            MockHttpHandler handler = new MockHttpHandler((req, body) =>
            {
                if (req.RequestUri.AbsolutePath.EndsWith("/models"))
                    return JsonResponse("{\"data\":[{\"id\":\"qwen2.5:14b\"}]}");

                return JsonResponse("{\"error\":{\"message\":\"Unauthorized\"}}", HttpStatusCode.Unauthorized);
            });

            AiSettings localSettings = new AiSettings
            {
                Provider = AiProviderType.OpenAICompatible,
                CustomBaseUrl = "http://localhost:11434/v1"
            };

            AiProviderClient client = new AiProviderClient(handler);
            List<AiModelInfo> models = await client.ListModelsAsync(localSettings, CancellationToken.None);
            Assert.Single(models);
            Assert.Equal("qwen2.5:14b", models[0].Id);

            AiProviderException ex = await Assert.ThrowsAsync<AiProviderException>(async () =>
                await client.ChatAsync(localSettings, new List<AiMessage> { AiMessage.User("Oi") }, null, CancellationToken.None));
            Assert.Equal(HttpStatusCode.Unauthorized, ex.StatusCode);
            Assert.Contains("Chave de API inválida", ex.Message);
        }

        [Fact]
        public void MaterialLibrary_StarterPresets_SearchNormalizesTyposAndPersistsCrud()
        {
            string tempJson = Path.Combine(Path.GetTempPath(), "aimat_" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                AiMaterialLibrary lib = new AiMaterialLibrary(tempJson, includeMaterialDb: false);
                List<AiMaterialPreset> mdfMatches = lib.Search("mds 3mm"); // typo normalization: mds -> mdf
                Assert.NotEmpty(mdfMatches);
                Assert.Equal("MDF 3mm", mdfMatches[0].Name);
                Assert.Equal(4000, mdfMatches[0].EngraveSpeedMmMin);
                Assert.Equal(180, mdfMatches[0].CutSpeedMmMin);
                Assert.Equal(98, mdfMatches[0].CutPowerPercent);

                AiMaterialPreset custom = lib.Upsert(new AiMaterialPreset
                {
                    Name = "Bambu 4mm",
                    Category = "Madeira",
                    ThicknessMm = 4.0,
                    EngraveSpeedMmMin = 3200,
                    EngraveMaxPowerPercent = 35,
                    CutSpeedMmMin = 210,
                    CutPowerPercent = 90,
                    CutPasses = 2
                });

                AiMaterialLibrary reloaded = new AiMaterialLibrary(tempJson, includeMaterialDb: false);
                List<AiMaterialPreset> bambu = reloaded.Search("Bambu");
                Assert.Single(bambu);
                Assert.Equal(210, bambu[0].CutSpeedMmMin);

                Assert.True(reloaded.Delete(custom.Id));
                Assert.Empty(reloaded.Search("Bambu"));
            }
            finally
            {
                if (File.Exists(tempJson)) File.Delete(tempJson);
            }
        }

        [Fact]
        public void ImageJobBuilder_EngravePlusCutAround_ProducesEngravingFirstThenCutWithExpectedParameters()
        {
            string imgPath = CreateTempHighContrastImage(60, 40);
            try
            {
                GrblFile file = new GrblFile();
                AiRasterJobSnapshot snap = new AiRasterJobSnapshot
                {
                    ImagePath = imgPath,
                    Tool = ImageProcessor.Tool.Line2Line,
                    Direction = ImageProcessor.Direction.Horizontal,
                    QualityLinesPerMm = 5.0,
                    SpeedMmMin = 4000,
                    MinPowerPercent = 0,
                    MaxPowerPercent = 40,
                    LaserMode = "M4",
                    WidthMm = 30.0,
                    HeightMm = 0.0 // proportional: 20 mm
                };

                AiImageBuildResult build = AiImageJobBuilder.BuildEngravingFromImage(imgPath, snap, file, null, 1000, false);
                Assert.True(file.Count > 0);
                Assert.Equal(30.0, build.AppliedSnapshot.WidthMm, 1);
                Assert.Equal(20.0, build.AppliedSnapshot.HeightMm, 1);

                CutAroundConfig cutCfg = new CutAroundConfig
                {
                    Enabled = true,
                    Shape = CutAroundShape.Rectangle,
                    MarginMm = 0.0,
                    SpeedMmMin = 180,
                    PowerPercent = 98,
                    Passes = 1,
                    LaserMode = "M3"
                };
                file.ApplyCutAround(cutCfg, new CutMachineOptions { MaxPWM = 1000, HardwarePwm = true });

                Assert.True(file.HasCutAroundEnabled);
                List<string> lines = file.Commands.Select(c => c.Command).ToList();

                int engraveIdx = lines.FindIndex(l => l.Contains("F4000") || l.Contains("S400"));
                int cutIdx = lines.FindIndex(l => l.Contains("F180") && l.Contains("S980"));
                if (cutIdx < 0)
                    cutIdx = lines.FindIndex(l => l.Contains("S980"));

                Assert.True(engraveIdx >= 0, "Expected engraving speed/power commands (F4000 / S400).");
                Assert.True(cutIdx > engraveIdx, "Cut-around commands (F180 / S980) must appear AFTER engraving commands.");
                Assert.Contains(lines, l => l.Contains("F180"));
                Assert.Contains(lines, l => l.Contains("S980"));
            }
            finally
            {
                if (File.Exists(imgPath)) File.Delete(imgPath);
            }
        }

        [Fact]
        public async Task AgentService_Mdf3mmWorkflow_RequiresTwoStageConfirmationForFramingAndStartJob()
        {
            string imgPath = CreateTempHighContrastImage(50, 50);
            string tempMatPath = Path.Combine(Path.GetTempPath(), "aimat_e2e_" + Guid.NewGuid().ToString("N") + ".json");

            try
            {
                InMemoryLaserWorkspace ws = new InMemoryLaserWorkspace();
                ws.SetActiveImage(imgPath, null);

                AiSettings settings = new AiSettings { Provider = AiProviderType.OpenAI, AllowImageVision = true };
                settings.SetApiKey("sk-fake");
                AiMaterialLibrary lib = new AiMaterialLibrary(tempMatPath, includeMaterialDb: false);
                FakeAiClient fakeClient = new FakeAiClient();

                // Turn 1 Step 1: Model calls list_materials
                fakeClient.Enqueue(_ => new AiChatResponse
                {
                    ToolCalls = new List<AiToolCall>
                    {
                        new AiToolCall
                        {
                            Id = "tc1",
                            Name = "list_materials",
                            Arguments = new Dictionary<string, object> { { "query", "MDF 3mm" } }
                        }
                    }
                });
                // Turn 1 Step 2: Model configures engraving (4000 mm/min, 40%) and cut-around (180 mm/min, 98%) and requests framing
                fakeClient.Enqueue(_ => new AiChatResponse
                {
                    ToolCalls = new List<AiToolCall>
                    {
                        new AiToolCall
                        {
                            Id = "tc2",
                            Name = "configure_image_engraving",
                            Arguments = new Dictionary<string, object>
                            {
                                { "speed_mm_min", 4000 },
                                { "max_power_pct", 40 },
                                { "laser_mode", "M4" },
                                { "width_mm", 30.0 },
                                { "quality_lines_mm", 5.0 }
                            }
                        },
                        new AiToolCall
                        {
                            Id = "tc3",
                            Name = "configure_cut_around",
                            Arguments = new Dictionary<string, object>
                            {
                                { "enabled", true },
                                { "shape", "Rectangle" },
                                { "margin_mm", 0.0 },
                                { "speed_mm_min", 180 },
                                { "power_pct", 98 },
                                { "passes", 1 },
                                { "laser_mode", "M3" }
                            }
                        },
                        new AiToolCall
                        {
                            Id = "tc4",
                            Name = "request_framing",
                            Arguments = new Dictionary<string, object> { { "mode", "BoundingBox" } }
                        }
                    }
                });
                // Turn 1 Step 3: Model responds asking user if it can show the area
                fakeClient.Enqueue(_ => new AiChatResponse
                {
                    Text = "Configurei a gravação a 4000 mm/min (40%) e o corte em volta a 180 mm/min (98%). Posso mostrar a área na mesa?"
                });

                // Turn 2 (after user confirms framing): Model receives framing result and calls request_start_job
                fakeClient.Enqueue(_ => new AiChatResponse
                {
                    ToolCalls = new List<AiToolCall>
                    {
                        new AiToolCall { Id = "tc5", Name = "request_start_job", Arguments = new Dictionary<string, object>() }
                    }
                });
                fakeClient.Enqueue(_ => new AiChatResponse
                {
                    Text = "Área exibida! Posso começar a gravação e o corte agora?"
                });

                AiAgentService agent = new AiAgentService(fakeClient, ws, lib, settings);

                // --- TURN 1 ---
                AiTurnResult turn1 = await agent.SendUserMessageAsync(
                    "Vou usar um painel de mdf de 3mm, quero cortar em volta e gravar o conteudo dentro.",
                    true,
                    CancellationToken.None);

                Assert.NotNull(turn1.PendingAction);
                Assert.Equal(AiPhysicalActionType.Framing, turn1.PendingAction.ActionType);
                Assert.Empty(ws.ExecutedFramingGCodes); // Safety: NO physical movement yet!
                Assert.Equal(0, ws.RunProgramCount);      // Safety: job NOT started!
                Assert.True(ws.LoadedFile.HasCutAroundEnabled);
                Assert.Equal(180, ws.LoadedFile.CutAroundConfig.SpeedMmMin);
                Assert.Equal(98, ws.LoadedFile.CutAroundConfig.PowerPercent);
                Assert.Equal(4000, ws.ActiveImageSnapshot.SpeedMmMin);
                Assert.Equal(40, ws.ActiveImageSnapshot.MaxPowerPercent);

                // --- TURN 2: User replies "sim" to confirm framing ---
                AiTurnResult turn2 = await agent.SendUserMessageAsync("sim", true, CancellationToken.None);
                Assert.Single(ws.ExecutedFramingGCodes);
                Assert.Contains("G1 X", ws.ExecutedFramingGCodes[0]);
                Assert.Equal(0, ws.RunProgramCount); // Still NOT started — awaiting Stage 2 confirmation!
                Assert.NotNull(turn2.PendingAction);
                Assert.Equal(AiPhysicalActionType.StartJob, turn2.PendingAction.ActionType);

                // --- TURN 3: User clicks Confirm Start Job ---
                AiTurnResult turn3 = await agent.ConfirmPendingActionAsync(CancellationToken.None);
                Assert.Equal(1, ws.RunProgramCount);
                Assert.Null(agent.PendingAction);
                Assert.Contains("iniciada", turn3.AssistantText.ToLowerInvariant());
            }
            finally
            {
                if (File.Exists(imgPath)) File.Delete(imgPath);
                if (File.Exists(tempMatPath)) File.Delete(tempMatPath);
            }
        }

        [Fact]
        public async Task SafetyGate_DisconnectedOrCancelled_BlocksPhysicalExecution()
        {
            InMemoryLaserWorkspace ws = new InMemoryLaserWorkspace { IsConnected = false, CanSendFile = false };
            ws.LoadGeneratedGCode("G0 X0 Y0\nM3 S500\nG1 X10 Y10 F1000\nM5 S0", "sample");

            AiSafetyGate gate = new AiSafetyGate();
            AiPendingAction framing = gate.CreateFramingAction(ws, new AiSettings(), "BoundingBox", 2000, 2, 1);
            Assert.Contains(framing.Warnings, w => w.Contains("desconectada") || w.Contains("não está conectada"));

            AiSafetyExecutionResult res = gate.ExecuteConfirmed(framing, ws);
            Assert.False(res.Success);
            Assert.Empty(ws.ExecutedFramingGCodes);

            // Cancel flow in AgentService
            FakeAiClient fakeClient = new FakeAiClient();
            fakeClient.Enqueue(_ => new AiChatResponse
            {
                ToolCalls = new List<AiToolCall>
                {
                    new AiToolCall { Id = "t1", Name = "request_start_job", Arguments = new Dictionary<string, object>() }
                }
            });
            fakeClient.Enqueue(_ => new AiChatResponse { Text = "Posso iniciar?" });

            string tempMatPath = Path.Combine(Path.GetTempPath(), "aimat_cancel_" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                ws.IsConnected = true;
                ws.CanSendFile = true;
                AiAgentService agent = new AiAgentService(fakeClient, ws, new AiMaterialLibrary(tempMatPath, false), new AiSettings());
                await agent.SendUserMessageAsync("Inicie", false, CancellationToken.None);
                Assert.NotNull(agent.PendingAction);

                AiTurnResult cancelTurn = await agent.SendUserMessageAsync("não", false, CancellationToken.None);
                Assert.Null(agent.PendingAction);
                Assert.Equal(0, ws.RunProgramCount);
                Assert.Contains("cancelada", cancelTurn.AssistantText.ToLowerInvariant());
            }
            finally
            {
                if (File.Exists(tempMatPath)) File.Delete(tempMatPath);
            }
        }

        [Fact]
        public void AiUiControls_InstantiateAndRenderHeadless_AcrossDarkAndLightThemes()
        {
            ColorScheme.Scheme prev = ColorScheme.CurrentScheme;
            string tempMatPath = Path.Combine(Path.GetTempPath(), "aimat_ui_" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                foreach (ColorScheme.Scheme scheme in new[] { ColorScheme.Scheme.MaterialDark, ColorScheme.Scheme.MaterialLight })
                {
                    ColorScheme.CurrentScheme = scheme;

                    using (AiAssistantPanel panel = new AiAssistantPanel())
                    using (Bitmap bmpPanel = new Bitmap(340, 600))
                    {
                        panel.Size = new Size(340, 600);
                        panel.OnColorChange();
                        panel.DrawToBitmap(bmpPanel, new Rectangle(0, 0, 340, 600));
                    }

                    using (AiSettingsForm settingsForm = new AiSettingsForm(new AiSettings(), new FakeAiClient()))
                    using (Bitmap bmpSettings = new Bitmap(560, 470))
                    {
                        settingsForm.DrawToBitmap(bmpSettings, new Rectangle(0, 0, 560, 470));
                    }

                    AiMaterialLibrary lib = new AiMaterialLibrary(tempMatPath, false);
                    using (AiMaterialsForm matForm = new AiMaterialsForm(lib))
                    using (Bitmap bmpMat = new Bitmap(760, 560))
                    {
                        matForm.DrawToBitmap(bmpMat, new Rectangle(0, 0, 760, 560));
                    }
                }
            }
            finally
            {
                ColorScheme.CurrentScheme = prev;
                if (File.Exists(tempMatPath)) File.Delete(tempMatPath);
            }
        }
    }
}
