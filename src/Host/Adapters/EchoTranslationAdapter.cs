using CommunityToolkit.AI.Protocol.Translation;

namespace CommunityToolkit.AI.Host.Adapters;

/// <summary>Test model for the translation task: replies "[&lt;target&gt;] &lt;text&gt;" so smoke tests need no download.</summary>
internal sealed class EchoTranslationAdapter : ITranslationAdapter
{
    public const string Id = "test-echo-translation";

    public string Task => TranslationContract.TaskId;

    public IDisposable? CreateSession() => null;

    public TranslationResult Translate(TranslationRequest request, CancellationToken ct) =>
        new() { Text = $"[{request.TargetLanguage}] {request.Text}", InputTokens = 1, OutputTokens = 1 };

    public void Dispose()
    {
    }
}
