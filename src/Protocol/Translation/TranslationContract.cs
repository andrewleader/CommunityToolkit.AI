using System.Text.Json.Serialization;

namespace CommunityToolkit.AI.Protocol.Translation;

/// <summary>Text translation task contract. Owned by the Translation package and versioned independently.</summary>
internal static class TranslationContract
{
    public const string TaskId = "translation";
    public const string Version = "0.1";
    public const string Translate = "translation.translate";
}

internal sealed class TranslationRequest
{
    [JsonPropertyName("text")] public string Text { get; set; } = "";

    /// <summary>A language name or BCP-47 tag. Null lets the model detect the source language.</summary>
    [JsonPropertyName("sourceLanguage")] public string? SourceLanguage { get; set; }

    [JsonPropertyName("targetLanguage")] public string TargetLanguage { get; set; } = "";
}

internal sealed class TranslationResult
{
    [JsonPropertyName("text")] public string Text { get; set; } = "";
    [JsonPropertyName("modelId")] public string? ModelId { get; set; }
    [JsonPropertyName("inputTokens")] public int InputTokens { get; set; }
    [JsonPropertyName("outputTokens")] public int OutputTokens { get; set; }
}

[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(TranslationRequest))]
[JsonSerializable(typeof(TranslationResult))]
internal sealed partial class TranslationJsonContext : JsonSerializerContext
{
}
