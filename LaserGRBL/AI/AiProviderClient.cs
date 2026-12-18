using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace LaserGRBL.AI
{
    public interface IAiProviderClient
    {
        Task<List<AiModelInfo>> ListModelsAsync(AiSettings settings, CancellationToken ct);
        Task<AiChatResponse> ChatAsync(AiSettings settings, IList<AiMessage> messages, IList<AiToolDefinition> tools, CancellationToken ct);
        Task<string> TestConnectionAsync(AiSettings settings, CancellationToken ct);
    }

    public class AiProviderException : Exception
    {
        public HttpStatusCode? StatusCode { get; private set; }

        public AiProviderException(string message, HttpStatusCode? statusCode = null, Exception inner = null)
            : base(message, inner)
        {
            StatusCode = statusCode;
        }
    }

    public class AiProviderClient : IAiProviderClient
    {
        private readonly HttpMessageHandler mCustomHandler;

        static AiProviderClient()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            }
            catch
            {
            }
        }

        public AiProviderClient(HttpMessageHandler handler = null)
        {
            mCustomHandler = handler;
        }

        private HttpClient CreateHttpClient(AiSettings settings)
        {
            HttpClient client = mCustomHandler != null
                ? new HttpClient(mCustomHandler, false)
                : new HttpClient();

            int timeoutSec = settings != null ? Math.Max(10, settings.RequestTimeoutSeconds) : 90;
            client.Timeout = TimeSpan.FromSeconds(timeoutSec);
            return client;
        }

        private static void EnsureCredentialsValid(AiSettings settings)
        {
            if (settings == null)
                throw new AiProviderException("Configurações de IA ausentes.");

            string apiKey = settings.GetApiKey();
            string baseUrl = settings.GetEffectiveBaseUrl();

            if (string.IsNullOrWhiteSpace(apiKey))
            {
                if (settings.Provider == AiProviderType.OpenAICompatible && AiSettings.IsLocalEndpoint(baseUrl))
                    return; // Local Ollama / LM Studio do not require an API key

                throw new AiProviderException("Chave de API não configurada. Abra as configurações de IA para inserir sua chave.");
            }
        }

        public async Task<List<AiModelInfo>> ListModelsAsync(AiSettings settings, CancellationToken ct)
        {
            EnsureCredentialsValid(settings);

            switch (settings.Provider)
            {
                case AiProviderType.OpenAI:
                case AiProviderType.OpenAICompatible:
                    return await ListOpenAiModelsAsync(settings, ct).ConfigureAwait(false);
                case AiProviderType.Gemini:
                    return await ListGeminiModelsAsync(settings, ct).ConfigureAwait(false);
                case AiProviderType.Anthropic:
                    return await ListAnthropicModelsAsync(settings, ct).ConfigureAwait(false);
                default:
                    return AiSettings.GetFallbackModels(settings.Provider);
            }
        }

        public async Task<AiChatResponse> ChatAsync(AiSettings settings, IList<AiMessage> messages, IList<AiToolDefinition> tools, CancellationToken ct)
        {
            EnsureCredentialsValid(settings);

            switch (settings.Provider)
            {
                case AiProviderType.OpenAI:
                case AiProviderType.OpenAICompatible:
                    return await ChatOpenAiAsync(settings, messages, tools, ct).ConfigureAwait(false);
                case AiProviderType.Gemini:
                    return await ChatGeminiAsync(settings, messages, tools, ct).ConfigureAwait(false);
                case AiProviderType.Anthropic:
                    return await ChatAnthropicAsync(settings, messages, tools, ct).ConfigureAwait(false);
                default:
                    throw new AiProviderException("Provedor de IA não suportado.");
            }
        }

        public async Task<string> TestConnectionAsync(AiSettings settings, CancellationToken ct)
        {
            EnsureCredentialsValid(settings);
            List<AiMessage> probe = new List<AiMessage>
            {
                AiMessage.System("Responda apenas 'OK' em uma única palavra."),
                AiMessage.User("Teste de conexão LaserGRBL.")
            };

            AiChatResponse resp = await ChatAsync(settings, probe, null, ct).ConfigureAwait(false);
            string model = settings.GetSelectedModel();
            if (!string.IsNullOrWhiteSpace(resp.Text))
                return string.Format("Conexão OK com {0} ({1}): {2}", settings.Provider, model, resp.Text.Trim());

            return string.Format("Conexão OK com {0} ({1}).", settings.Provider, model);
        }

        private async Task<string> SendAndReadAsync(HttpClient client, HttpRequestMessage request, CancellationToken ct)
        {
            HttpResponseMessage response = null;
            try
            {
                response = await client.SendAsync(request, ct).ConfigureAwait(false);
                string body = response.Content != null ? await response.Content.ReadAsStringAsync().ConfigureAwait(false) : string.Empty;

                if (!response.IsSuccessStatusCode)
                    throw BuildFriendlyHttpError(response.StatusCode, body);

                return body;
            }
            catch (OperationCanceledException)
            {
                if (ct.IsCancellationRequested)
                    throw;
                throw new AiProviderException("Tempo limite excedido ao aguardar resposta da IA (timeout).");
            }
            catch (AiProviderException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw new AiProviderException("Falha de rede ao conectar ao provedor de IA: " + ex.Message, null, ex);
            }
            finally
            {
                if (response != null)
                    response.Dispose();
            }
        }

        private static AiProviderException BuildFriendlyHttpError(HttpStatusCode status, string body)
        {
            string serverDetail = ExtractErrorDetail(body);
            string prefix;
            if (status == HttpStatusCode.Unauthorized || status == HttpStatusCode.Forbidden)
                prefix = "Chave de API inválida ou sem permissão (HTTP " + (int)status + ").";
            else if (status == HttpStatusCode.NotFound)
                prefix = "Modelo ou endpoint não encontrado (HTTP 404). Verifique o modelo selecionado e a URL Base.";
            else if ((int)status == 429)
                prefix = "Limite de requisições ou cota excedida (HTTP 429). Tente novamente em instantes.";
            else if ((int)status >= 500)
                prefix = "Erro interno no servidor do provedor de IA (HTTP " + (int)status + ").";
            else
                prefix = "Erro retornado pela API de IA (HTTP " + (int)status + ").";

            if (!string.IsNullOrWhiteSpace(serverDetail))
                return new AiProviderException(prefix + " Detalhe: " + serverDetail, status);

            return new AiProviderException(prefix, status);
        }

        private static string ExtractErrorDetail(string body)
        {
            if (string.IsNullOrWhiteSpace(body))
                return string.Empty;

            try
            {
                Dictionary<string, object> root = AiJsonHelper.DeserializeDict(body);
                Dictionary<string, object> errObj = AiJsonHelper.GetDict(root, "error");
                if (errObj != null)
                {
                    string msg = AiJsonHelper.GetString(errObj, "message");
                    if (!string.IsNullOrWhiteSpace(msg))
                        return msg;
                }

                string directMsg = AiJsonHelper.GetString(root, "message");
                if (!string.IsNullOrWhiteSpace(directMsg))
                    return directMsg;
            }
            catch
            {
            }

            return body.Length > 220 ? body.Substring(0, 220) + "..." : body;
        }

        private static bool LooksLikeVisionModel(string modelId)
        {
            if (string.IsNullOrWhiteSpace(modelId))
                return false;

            string lower = modelId.ToLowerInvariant();
            return lower.Contains("gpt-4o")
                || lower.Contains("gpt-4.1")
                || lower.Contains("gpt-5")
                || lower.Contains("gemini")
                || lower.Contains("claude-3")
                || lower.Contains("claude-sonnet-4")
                || lower.Contains("claude-opus-4")
                || lower.Contains("vision")
                || lower.Contains("-vl");
        }

        #region OpenAI & OpenAI-Compatible

        private async Task<List<AiModelInfo>> ListOpenAiModelsAsync(AiSettings settings, CancellationToken ct)
        {
            string baseUrl = settings.GetEffectiveBaseUrl();
            string apiKey = settings.GetApiKey();

            using (HttpClient client = CreateHttpClient(settings))
            using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Get, baseUrl + "/models"))
            {
                if (!string.IsNullOrWhiteSpace(apiKey))
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

                string json = await SendAndReadAsync(client, req, ct).ConfigureAwait(false);
                Dictionary<string, object> root = AiJsonHelper.DeserializeDict(json);
                List<object> data = AiJsonHelper.GetList(root, "data");

                List<AiModelInfo> result = new List<AiModelInfo>();
                if (data != null)
                {
                    foreach (object itemObj in data)
                    {
                        Dictionary<string, object> item = itemObj as Dictionary<string, object>;
                        string id = AiJsonHelper.GetString(item, "id");
                        if (string.IsNullOrWhiteSpace(id))
                            continue;

                        if (settings.Provider == AiProviderType.OpenAI)
                        {
                            string lower = id.ToLowerInvariant();
                            if (lower.Contains("embedding") || lower.Contains("whisper") || lower.Contains("tts") || lower.Contains("dall-e") || lower.Contains("moderation"))
                                continue;
                        }

                        string name = AiJsonHelper.GetString(item, "name", id);
                        result.Add(new AiModelInfo(id, name, LooksLikeVisionModel(id)));
                    }
                }

                if (result.Count == 0)
                    return AiSettings.GetFallbackModels(settings.Provider);

                return result.OrderBy(m => m.Id, StringComparer.OrdinalIgnoreCase).ToList();
            }
        }

        private async Task<AiChatResponse> ChatOpenAiAsync(AiSettings settings, IList<AiMessage> messages, IList<AiToolDefinition> tools, CancellationToken ct)
        {
            string baseUrl = settings.GetEffectiveBaseUrl();
            string apiKey = settings.GetApiKey();
            string model = settings.GetSelectedModel();

            Dictionary<string, object> payload = new Dictionary<string, object>();
            payload["model"] = model;
            payload["temperature"] = settings.Temperature;

            List<object> serializedMessages = new List<object>();
            foreach (AiMessage msg in messages)
            {
                Dictionary<string, object> m = new Dictionary<string, object>();
                m["role"] = msg.Role;

                if (msg.Role == "user" && !string.IsNullOrWhiteSpace(msg.ImageBase64))
                {
                    List<object> parts = new List<object>();
                    parts.Add(new Dictionary<string, object>
                    {
                        { "type", "text" },
                        { "text", msg.Content ?? string.Empty }
                    });
                    parts.Add(new Dictionary<string, object>
                    {
                        { "type", "image_url" },
                        { "image_url", new Dictionary<string, object>
                            {
                                { "url", string.Format("data:{0};base64,{1}", string.IsNullOrWhiteSpace(msg.ImageMimeType) ? "image/jpeg" : msg.ImageMimeType, msg.ImageBase64) }
                            }
                        }
                    });
                    m["content"] = parts;
                }
                else if (msg.Role == "assistant" && msg.ToolCalls != null && msg.ToolCalls.Count > 0)
                {
                    m["content"] = string.IsNullOrEmpty(msg.Content) ? null : (object)msg.Content;
                    List<object> tcs = new List<object>();
                    foreach (AiToolCall tc in msg.ToolCalls)
                    {
                        tcs.Add(new Dictionary<string, object>
                        {
                            { "id", tc.Id },
                            { "type", "function" },
                            { "function", new Dictionary<string, object>
                                {
                                    { "name", tc.Name },
                                    { "arguments", string.IsNullOrWhiteSpace(tc.ArgumentsJson) ? "{}" : tc.ArgumentsJson }
                                }
                            }
                        });
                    }
                    m["tool_calls"] = tcs;
                }
                else if (msg.Role == "tool")
                {
                    m["tool_call_id"] = msg.ToolCallId;
                    m["name"] = msg.ToolName;
                    m["content"] = msg.Content ?? "{}";
                }
                else
                {
                    m["content"] = msg.Content ?? string.Empty;
                }

                serializedMessages.Add(m);
            }
            payload["messages"] = serializedMessages;

            if (tools != null && tools.Count > 0)
            {
                List<object> serializedTools = new List<object>();
                foreach (AiToolDefinition t in tools)
                {
                    serializedTools.Add(new Dictionary<string, object>
                    {
                        { "type", "function" },
                        { "function", new Dictionary<string, object>
                            {
                                { "name", t.Name },
                                { "description", t.Description },
                                { "parameters", t.ParametersSchema }
                            }
                        }
                    });
                }
                payload["tools"] = serializedTools;
                payload["tool_choice"] = "auto";
            }

            string bodyJson = AiJsonHelper.Serialize(payload);

            using (HttpClient client = CreateHttpClient(settings))
            using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, baseUrl + "/chat/completions"))
            {
                if (!string.IsNullOrWhiteSpace(apiKey))
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

                req.Content = new StringContent(bodyJson, Encoding.UTF8, "application/json");
                string responseJson = await SendAndReadAsync(client, req, ct).ConfigureAwait(false);
                return ParseOpenAiResponse(responseJson);
            }
        }

        private static AiChatResponse ParseOpenAiResponse(string json)
        {
            AiChatResponse resp = new AiChatResponse();
            Dictionary<string, object> root = AiJsonHelper.DeserializeDict(json);
            List<object> choices = AiJsonHelper.GetList(root, "choices");
            if (choices != null && choices.Count > 0)
            {
                Dictionary<string, object> first = choices[0] as Dictionary<string, object>;
                resp.FinishReason = AiJsonHelper.GetString(first, "finish_reason", string.Empty);

                Dictionary<string, object> msg = AiJsonHelper.GetDict(first, "message");
                if (msg != null)
                {
                    object contentObj;
                    if (msg.TryGetValue("content", out contentObj) && contentObj != null)
                    {
                        resp.Text = Convert.ToString(contentObj) ?? string.Empty;
                    }

                    List<object> toolCalls = AiJsonHelper.GetList(msg, "tool_calls");
                    if (toolCalls != null)
                    {
                        foreach (object tcObj in toolCalls)
                        {
                            Dictionary<string, object> tcDict = tcObj as Dictionary<string, object>;
                            if (tcDict == null) continue;

                            Dictionary<string, object> fn = AiJsonHelper.GetDict(tcDict, "function");
                            if (fn == null) continue;

                            string id = AiJsonHelper.GetString(tcDict, "id", Guid.NewGuid().ToString("N"));
                            string name = AiJsonHelper.GetString(fn, "name", string.Empty);
                            string argsJson = AiJsonHelper.GetString(fn, "arguments", "{}");

                            AiToolCall call = new AiToolCall
                            {
                                Id = id,
                                Name = name,
                                ArgumentsJson = argsJson,
                                Arguments = AiJsonHelper.DeserializeDict(argsJson)
                            };
                            resp.ToolCalls.Add(call);
                        }
                    }
                }
            }

            Dictionary<string, object> usage = AiJsonHelper.GetDict(root, "usage");
            if (usage != null)
            {
                resp.PromptTokens = AiJsonHelper.GetInt(usage, "prompt_tokens", 0);
                resp.CompletionTokens = AiJsonHelper.GetInt(usage, "completion_tokens", 0);
            }

            return resp;
        }

        #endregion

        #region Google Gemini

        private async Task<List<AiModelInfo>> ListGeminiModelsAsync(AiSettings settings, CancellationToken ct)
        {
            string baseUrl = settings.GetEffectiveBaseUrl();
            string apiKey = settings.GetApiKey();

            using (HttpClient client = CreateHttpClient(settings))
            using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Get, baseUrl + "/models"))
            {
                req.Headers.Add("x-goog-api-key", apiKey);
                string json = await SendAndReadAsync(client, req, ct).ConfigureAwait(false);

                Dictionary<string, object> root = AiJsonHelper.DeserializeDict(json);
                List<object> models = AiJsonHelper.GetList(root, "models");
                List<AiModelInfo> result = new List<AiModelInfo>();

                if (models != null)
                {
                    foreach (object mObj in models)
                    {
                        Dictionary<string, object> mDict = mObj as Dictionary<string, object>;
                        if (mDict == null) continue;

                        List<object> methods = AiJsonHelper.GetList(mDict, "supportedGenerationMethods");
                        bool supportsChat = methods != null && methods.Any(x => string.Equals(Convert.ToString(x), "generateContent", StringComparison.OrdinalIgnoreCase));
                        if (!supportsChat)
                            continue;

                        string fullName = AiJsonHelper.GetString(mDict, "name", string.Empty);
                        if (string.IsNullOrWhiteSpace(fullName))
                            continue;

                        string id = fullName.StartsWith("models/", StringComparison.OrdinalIgnoreCase)
                            ? fullName.Substring("models/".Length)
                            : fullName;

                        string display = AiJsonHelper.GetString(mDict, "displayName", id);
                        result.Add(new AiModelInfo(id, display, LooksLikeVisionModel(id)));
                    }
                }

                if (result.Count == 0)
                    return AiSettings.GetFallbackModels(AiProviderType.Gemini);

                return result.OrderBy(m => m.Id, StringComparer.OrdinalIgnoreCase).ToList();
            }
        }

        private async Task<AiChatResponse> ChatGeminiAsync(AiSettings settings, IList<AiMessage> messages, IList<AiToolDefinition> tools, CancellationToken ct)
        {
            string baseUrl = settings.GetEffectiveBaseUrl();
            string apiKey = settings.GetApiKey();
            string model = settings.GetSelectedModel();

            Dictionary<string, object> payload = new Dictionary<string, object>();
            List<string> systemTexts = new List<string>();
            List<object> contents = new List<object>();

            for (int i = 0; i < messages.Count; i++)
            {
                AiMessage msg = messages[i];
                if (msg.Role == "system")
                {
                    if (!string.IsNullOrWhiteSpace(msg.Content))
                        systemTexts.Add(msg.Content);
                    continue;
                }

                if (msg.Role == "tool")
                {
                    List<object> toolRespParts = new List<object>();
                    while (i < messages.Count && messages[i].Role == "tool")
                    {
                        AiMessage tmsg = messages[i];
                        Dictionary<string, object> respObj = AiJsonHelper.DeserializeDict(tmsg.Content);
                        toolRespParts.Add(new Dictionary<string, object>
                        {
                            { "functionResponse", new Dictionary<string, object>
                                {
                                    { "name", tmsg.ToolName },
                                    { "response", respObj }
                                }
                            }
                        });
                        i++;
                    }
                    i--; // loop will increment
                    AppendGeminiContent(contents, "user", toolRespParts);
                    continue;
                }

                string geminiRole = msg.Role == "assistant" ? "model" : "user";

                if (msg.Role == "assistant" &&
                    msg.ProviderOrigin == AiProviderType.Gemini &&
                    msg.RawProviderParts != null &&
                    msg.RawProviderParts.Count > 0)
                {
                    AppendGeminiContent(contents, "model", msg.RawProviderParts);
                    continue;
                }

                List<object> parts = new List<object>();

                if (!string.IsNullOrWhiteSpace(msg.Content))
                    parts.Add(new Dictionary<string, object> { { "text", msg.Content } });

                if (msg.Role == "user" && !string.IsNullOrWhiteSpace(msg.ImageBase64))
                {
                    parts.Add(new Dictionary<string, object>
                    {
                        { "inlineData", new Dictionary<string, object>
                            {
                                { "mimeType", string.IsNullOrWhiteSpace(msg.ImageMimeType) ? "image/jpeg" : msg.ImageMimeType },
                                { "data", msg.ImageBase64 }
                            }
                        }
                    });
                }

                if (msg.Role == "assistant" && msg.ToolCalls != null)
                {
                    foreach (AiToolCall tc in msg.ToolCalls)
                    {
                        Dictionary<string, object> fcPart = new Dictionary<string, object>
                        {
                            { "functionCall", new Dictionary<string, object>
                                {
                                    { "name", tc.Name },
                                    { "args", tc.Arguments ?? new Dictionary<string, object>() }
                                }
                            }
                        };
                        if (!string.IsNullOrWhiteSpace(tc.ThoughtSignature))
                            fcPart["thoughtSignature"] = tc.ThoughtSignature;

                        parts.Add(fcPart);
                    }
                }

                if (parts.Count > 0)
                    AppendGeminiContent(contents, geminiRole, parts);
            }

            if (systemTexts.Count > 0)
            {
                payload["systemInstruction"] = new Dictionary<string, object>
                {
                    { "parts", new List<object>
                        {
                            new Dictionary<string, object> { { "text", string.Join("\n\n", systemTexts) } }
                        }
                    }
                };
            }

            payload["contents"] = contents;
            payload["generationConfig"] = new Dictionary<string, object>
            {
                { "temperature", settings.Temperature }
            };

            if (tools != null && tools.Count > 0)
            {
                List<object> declarations = new List<object>();
                foreach (AiToolDefinition t in tools)
                {
                    declarations.Add(new Dictionary<string, object>
                    {
                        { "name", t.Name },
                        { "description", t.Description },
                        { "parameters", SanitizeGeminiSchema(t.ParametersSchema) }
                    });
                }

                payload["tools"] = new List<object>
                {
                    new Dictionary<string, object> { { "functionDeclarations", declarations } }
                };
            }

            string url = string.Format("{0}/models/{1}:generateContent", baseUrl, Uri.EscapeDataString(model));
            string bodyJson = AiJsonHelper.Serialize(payload);

            using (HttpClient client = CreateHttpClient(settings))
            using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, url))
            {
                req.Headers.Add("x-goog-api-key", apiKey);
                req.Content = new StringContent(bodyJson, Encoding.UTF8, "application/json");
                string responseJson = await SendAndReadAsync(client, req, ct).ConfigureAwait(false);
                return ParseGeminiResponse(responseJson);
            }
        }

        private static void AppendGeminiContent(List<object> contents, string role, List<object> parts)
        {
            if (parts == null || parts.Count == 0)
                return;

            if (contents.Count > 0)
            {
                Dictionary<string, object> last = contents[contents.Count - 1] as Dictionary<string, object>;
                if (last != null && string.Equals(AiJsonHelper.GetString(last, "role"), role, StringComparison.OrdinalIgnoreCase))
                {
                    List<object> existingParts = last["parts"] as List<object>;
                    if (existingParts != null)
                    {
                        existingParts.AddRange(parts);
                        return;
                    }
                }
            }

            contents.Add(new Dictionary<string, object>
            {
                { "role", role },
                { "parts", new List<object>(parts) }
            });
        }

        private static Dictionary<string, object> SanitizeGeminiSchema(Dictionary<string, object> schema)
        {
            if (schema == null)
                return null;

            Dictionary<string, object> copy = new Dictionary<string, object>();
            foreach (KeyValuePair<string, object> kvp in schema)
            {
                if (string.Equals(kvp.Key, "additionalProperties", StringComparison.OrdinalIgnoreCase))
                    continue;

                Dictionary<string, object> childDict = kvp.Value as Dictionary<string, object>;
                if (childDict != null)
                    copy[kvp.Key] = SanitizeGeminiSchema(childDict);
                else
                    copy[kvp.Key] = kvp.Value;
            }
            return copy;
        }

        private static AiChatResponse ParseGeminiResponse(string json)
        {
            AiChatResponse resp = new AiChatResponse { ProviderOrigin = AiProviderType.Gemini };
            Dictionary<string, object> root = AiJsonHelper.DeserializeDict(json);
            List<object> candidates = AiJsonHelper.GetList(root, "candidates");
            StringBuilder sb = new StringBuilder();

            if (candidates != null && candidates.Count > 0)
            {
                Dictionary<string, object> first = candidates[0] as Dictionary<string, object>;
                resp.FinishReason = AiJsonHelper.GetString(first, "finishReason", string.Empty);

                Dictionary<string, object> content = AiJsonHelper.GetDict(first, "content");
                List<object> parts = AiJsonHelper.GetList(content, "parts");
                if (parts != null)
                {
                    resp.RawProviderParts = parts;

                    foreach (object pObj in parts)
                    {
                        Dictionary<string, object> part = pObj as Dictionary<string, object>;
                        if (part == null) continue;

                        bool isThought = AiJsonHelper.GetBool(part, "thought", false);
                        string text = AiJsonHelper.GetString(part, "text");
                        if (!isThought && !string.IsNullOrEmpty(text))
                        {
                            if (sb.Length > 0) sb.AppendLine();
                            sb.Append(text);
                        }

                        Dictionary<string, object> fnCall = AiJsonHelper.GetDict(part, "functionCall");
                        if (fnCall != null)
                        {
                            string name = AiJsonHelper.GetString(fnCall, "name", string.Empty);
                            Dictionary<string, object> args = AiJsonHelper.GetDict(fnCall, "args") ?? new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                            string thoughtSig = AiJsonHelper.GetString(part, "thoughtSignature") ?? AiJsonHelper.GetString(part, "thought_signature");

                            resp.ToolCalls.Add(new AiToolCall
                            {
                                Id = "gemini_" + Guid.NewGuid().ToString("N"),
                                Name = name,
                                Arguments = new Dictionary<string, object>(args, StringComparer.OrdinalIgnoreCase),
                                ArgumentsJson = AiJsonHelper.Serialize(args),
                                ThoughtSignature = thoughtSig
                            });
                        }
                    }
                }
            }

            resp.Text = sb.ToString();

            Dictionary<string, object> usage = AiJsonHelper.GetDict(root, "usageMetadata");
            if (usage != null)
            {
                resp.PromptTokens = AiJsonHelper.GetInt(usage, "promptTokenCount", 0);
                resp.CompletionTokens = AiJsonHelper.GetInt(usage, "candidatesTokenCount", 0);
            }

            return resp;
        }

        #endregion

        #region Anthropic Claude

        private async Task<List<AiModelInfo>> ListAnthropicModelsAsync(AiSettings settings, CancellationToken ct)
        {
            string baseUrl = settings.GetEffectiveBaseUrl();
            string apiKey = settings.GetApiKey();

            using (HttpClient client = CreateHttpClient(settings))
            using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Get, baseUrl + "/models"))
            {
                req.Headers.Add("x-api-key", apiKey);
                req.Headers.Add("anthropic-version", "2023-06-01");

                string json = await SendAndReadAsync(client, req, ct).ConfigureAwait(false);
                Dictionary<string, object> root = AiJsonHelper.DeserializeDict(json);
                List<object> data = AiJsonHelper.GetList(root, "data");
                List<AiModelInfo> result = new List<AiModelInfo>();

                if (data != null)
                {
                    foreach (object itemObj in data)
                    {
                        Dictionary<string, object> item = itemObj as Dictionary<string, object>;
                        string id = AiJsonHelper.GetString(item, "id");
                        if (string.IsNullOrWhiteSpace(id)) continue;
                        string display = AiJsonHelper.GetString(item, "display_name", id);
                        result.Add(new AiModelInfo(id, display, LooksLikeVisionModel(id)));
                    }
                }

                if (result.Count == 0)
                    return AiSettings.GetFallbackModels(AiProviderType.Anthropic);

                return result;
            }
        }

        private async Task<AiChatResponse> ChatAnthropicAsync(AiSettings settings, IList<AiMessage> messages, IList<AiToolDefinition> tools, CancellationToken ct)
        {
            string baseUrl = settings.GetEffectiveBaseUrl();
            string apiKey = settings.GetApiKey();
            string model = settings.GetSelectedModel();

            Dictionary<string, object> payload = new Dictionary<string, object>();
            payload["model"] = model;
            payload["max_tokens"] = 2048;
            payload["temperature"] = settings.Temperature;

            List<string> systemTexts = new List<string>();
            List<object> serializedMessages = new List<object>();

            for (int i = 0; i < messages.Count; i++)
            {
                AiMessage msg = messages[i];
                if (msg.Role == "system")
                {
                    if (!string.IsNullOrWhiteSpace(msg.Content))
                        systemTexts.Add(msg.Content);
                    continue;
                }

                if (msg.Role == "tool")
                {
                    List<object> toolBlocks = new List<object>();
                    while (i < messages.Count && messages[i].Role == "tool")
                    {
                        AiMessage tmsg = messages[i];
                        toolBlocks.Add(new Dictionary<string, object>
                        {
                            { "type", "tool_result" },
                            { "tool_use_id", tmsg.ToolCallId },
                            { "content", tmsg.Content ?? "{}" }
                        });
                        i++;
                    }
                    i--;
                    serializedMessages.Add(new Dictionary<string, object>
                    {
                        { "role", "user" },
                        { "content", toolBlocks }
                    });
                    continue;
                }

                List<object> contentBlocks = new List<object>();
                if (msg.Role == "user" && !string.IsNullOrWhiteSpace(msg.ImageBase64))
                {
                    contentBlocks.Add(new Dictionary<string, object>
                    {
                        { "type", "image" },
                        { "source", new Dictionary<string, object>
                            {
                                { "type", "base64" },
                                { "media_type", string.IsNullOrWhiteSpace(msg.ImageMimeType) ? "image/jpeg" : msg.ImageMimeType },
                                { "data", msg.ImageBase64 }
                            }
                        }
                    });
                }

                if (!string.IsNullOrWhiteSpace(msg.Content))
                {
                    contentBlocks.Add(new Dictionary<string, object>
                    {
                        { "type", "text" },
                        { "text", msg.Content }
                    });
                }

                if (msg.Role == "assistant" && msg.ToolCalls != null)
                {
                    foreach (AiToolCall tc in msg.ToolCalls)
                    {
                        contentBlocks.Add(new Dictionary<string, object>
                        {
                            { "type", "tool_use" },
                            { "id", tc.Id },
                            { "name", tc.Name },
                            { "input", tc.Arguments ?? new Dictionary<string, object>() }
                        });
                    }
                }

                if (contentBlocks.Count > 0)
                {
                    serializedMessages.Add(new Dictionary<string, object>
                    {
                        { "role", msg.Role == "assistant" ? "assistant" : "user" },
                        { "content", contentBlocks }
                    });
                }
            }

            if (systemTexts.Count > 0)
                payload["system"] = string.Join("\n\n", systemTexts);

            payload["messages"] = serializedMessages;

            if (tools != null && tools.Count > 0)
            {
                List<object> serializedTools = new List<object>();
                foreach (AiToolDefinition t in tools)
                {
                    serializedTools.Add(new Dictionary<string, object>
                    {
                        { "name", t.Name },
                        { "description", t.Description },
                        { "input_schema", t.ParametersSchema }
                    });
                }
                payload["tools"] = serializedTools;
            }

            string bodyJson = AiJsonHelper.Serialize(payload);

            using (HttpClient client = CreateHttpClient(settings))
            using (HttpRequestMessage req = new HttpRequestMessage(HttpMethod.Post, baseUrl + "/messages"))
            {
                req.Headers.Add("x-api-key", apiKey);
                req.Headers.Add("anthropic-version", "2023-06-01");
                req.Content = new StringContent(bodyJson, Encoding.UTF8, "application/json");
                string responseJson = await SendAndReadAsync(client, req, ct).ConfigureAwait(false);
                return ParseAnthropicResponse(responseJson);
            }
        }

        private static AiChatResponse ParseAnthropicResponse(string json)
        {
            AiChatResponse resp = new AiChatResponse();
            Dictionary<string, object> root = AiJsonHelper.DeserializeDict(json);
            resp.FinishReason = AiJsonHelper.GetString(root, "stop_reason", string.Empty);

            List<object> content = AiJsonHelper.GetList(root, "content");
            StringBuilder sb = new StringBuilder();

            if (content != null)
            {
                foreach (object blockObj in content)
                {
                    Dictionary<string, object> block = blockObj as Dictionary<string, object>;
                    if (block == null) continue;

                    string type = AiJsonHelper.GetString(block, "type", string.Empty);
                    if (type == "text")
                    {
                        string txt = AiJsonHelper.GetString(block, "text");
                        if (!string.IsNullOrEmpty(txt))
                        {
                            if (sb.Length > 0) sb.AppendLine();
                            sb.Append(txt);
                        }
                    }
                    else if (type == "tool_use")
                    {
                        string id = AiJsonHelper.GetString(block, "id", Guid.NewGuid().ToString("N"));
                        string name = AiJsonHelper.GetString(block, "name", string.Empty);
                        Dictionary<string, object> input = AiJsonHelper.GetDict(block, "input") ?? new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);

                        resp.ToolCalls.Add(new AiToolCall
                        {
                            Id = id,
                            Name = name,
                            Arguments = new Dictionary<string, object>(input, StringComparer.OrdinalIgnoreCase),
                            ArgumentsJson = AiJsonHelper.Serialize(input)
                        });
                    }
                }
            }

            resp.Text = sb.ToString();

            Dictionary<string, object> usage = AiJsonHelper.GetDict(root, "usage");
            if (usage != null)
            {
                resp.PromptTokens = AiJsonHelper.GetInt(usage, "input_tokens", 0);
                resp.CompletionTokens = AiJsonHelper.GetInt(usage, "output_tokens", 0);
            }

            return resp;
        }

        #endregion
    }
}
