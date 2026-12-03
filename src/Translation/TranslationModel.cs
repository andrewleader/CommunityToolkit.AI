using System.Text.Json;
using CommunityToolkit.AI.Protocol.Translation;

namespace CommunityToolkit.AI.Translation;

/// <summary>A local text translation model from the catalog.</summary>
public sealed class TranslationModel : Model
{
    private TranslationModel(string id)
        : base(id, TranslationContract.TaskId)
    {
    }

    /// <summary>Returns a handle to a catalog model. Does no I/O.</summary>
    public static TranslationModel FromCatalog(string id) => new(id);

    /// <inheritdoc cref="FromCatalog(string)"/>
    public static TranslationModel FromCatalog(string id, ModelOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return new TranslationModel(id) { Options = options };
    }

    /// <summary>Finds or starts the shared model host and returns a session-bound client.</summary>
    public async Task<TranslationClient> GetClientAsync(CancellationToken ct = default) =>
        new(await ConnectToHostAsync(TranslationContract.Version, ct).ConfigureAwait(false));
}

/// <summary>Translates text between languages.</summary>
public sealed class TranslationClient : IAsyncDisposable
{
    private const int MaxChars = 32 * 1024;
    private readonly ModelHostConnection _connection;

    internal TranslationClient(ModelHostConnection connection) => _connection = connection;

    /// <summary>Translates <paramref name="text"/> into <paramref name="targetLanguage"/>.</summary>
    /// <param name="text">The text to translate. Line breaks are preserved.</param>
    /// <param name="targetLanguage">A language name or BCP-47 tag, for example French or fr-FR.</param>
    /// <param name="options">Optional source language hint.</param>
    public async Task<TranslationResult> TranslateAsync(string text, string targetLanguage, TranslationOptions? options = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetLanguage);
        if (text.Length > MaxChars)
        {
            throw new ArgumentException($"Text longer than {MaxChars} characters is not supported. Translate it in pieces.", nameof(text));
        }

        var request = new TranslationRequest { Text = text, SourceLanguage = options?.SourceLanguage, TargetLanguage = targetLanguage };
        var result = await _connection.InvokeAsync(TranslationContract.Translate, JsonSerializer.SerializeToElement(request, TranslationJsonContext.Default.TranslationRequest), ct).ConfigureAwait(false);
        var wire = result?.Deserialize(TranslationJsonContext.Default.TranslationResult) ?? new Protocol.Translation.TranslationResult();
        return new TranslationResult(wire.Text, wire.ModelId ?? "");
    }

    /// <summary>Translates <paramref name="text"/> and returns only the translated text.</summary>
    public async Task<string> TranslateTextAsync(string text, string targetLanguage, TranslationOptions? options = null, CancellationToken ct = default) =>
        (await TranslateAsync(text, targetLanguage, options, ct).ConfigureAwait(false)).Text;

    public ValueTask DisposeAsync() => _connection.DisposeAsync();
}

public sealed class TranslationOptions
{
    /// <summary>A language name or BCP-47 tag for the input text. When null the model detects it.</summary>
    public string? SourceLanguage { get; set; }
}

public sealed record TranslationResult(string Text, string ModelId);
