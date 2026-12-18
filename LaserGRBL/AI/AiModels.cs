using System;
using System.Collections.Generic;

namespace LaserGRBL.AI
{
    public class AiModelInfo
    {
        public string Id { get; set; }
        public string DisplayName { get; set; }
        public bool SupportsVision { get; set; }

        public AiModelInfo() { }

        public AiModelInfo(string id, string displayName = null, bool supportsVision = false)
        {
            Id = id;
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? id : displayName;
            SupportsVision = supportsVision;
        }

        public override string ToString()
        {
            return string.IsNullOrWhiteSpace(DisplayName) ? Id : DisplayName;
        }
    }

    public class AiToolCall
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string ArgumentsJson { get; set; }
        public Dictionary<string, object> Arguments { get; set; } = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        public string ThoughtSignature { get; set; }
    }

    public class AiToolDefinition
    {
        public string Name { get; set; }
        public string Description { get; set; }
        public Dictionary<string, object> ParametersSchema { get; set; }
    }

    public class AiMessage
    {
        public string Role { get; set; } // "system", "user", "assistant", "tool"
        public string Content { get; set; }
        public string ImageBase64 { get; set; }
        public string ImageMimeType { get; set; } = "image/jpeg";
        public List<AiToolCall> ToolCalls { get; set; } = new List<AiToolCall>();
        public string ToolCallId { get; set; }
        public string ToolName { get; set; }
        public AiProviderType? ProviderOrigin { get; set; }
        public List<object> RawProviderParts { get; set; }

        public static AiMessage System(string text)
        {
            return new AiMessage { Role = "system", Content = text ?? string.Empty };
        }

        public static AiMessage User(string text, string imageBase64 = null, string mimeType = "image/jpeg")
        {
            return new AiMessage
            {
                Role = "user",
                Content = text ?? string.Empty,
                ImageBase64 = imageBase64,
                ImageMimeType = mimeType
            };
        }

        public static AiMessage Assistant(
            string text,
            List<AiToolCall> toolCalls = null,
            AiProviderType? providerOrigin = null,
            List<object> rawProviderParts = null)
        {
            return new AiMessage
            {
                Role = "assistant",
                Content = text ?? string.Empty,
                ToolCalls = toolCalls ?? new List<AiToolCall>(),
                ProviderOrigin = providerOrigin,
                RawProviderParts = rawProviderParts
            };
        }

        public static AiMessage ToolResult(string toolCallId, string toolName, string resultJson)
        {
            return new AiMessage
            {
                Role = "tool",
                ToolCallId = toolCallId ?? string.Empty,
                ToolName = toolName ?? string.Empty,
                Content = resultJson ?? "{}"
            };
        }
    }

    public class AiChatResponse
    {
        public string Text { get; set; } = string.Empty;
        public List<AiToolCall> ToolCalls { get; set; } = new List<AiToolCall>();
        public string FinishReason { get; set; } = string.Empty;
        public int PromptTokens { get; set; }
        public int CompletionTokens { get; set; }
        public AiProviderType? ProviderOrigin { get; set; }
        public List<object> RawProviderParts { get; set; }
    }
}
