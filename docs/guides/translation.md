# Translation

`CommunityToolkit.AI.Translation` translates text on the device, on CPU. The catalog model `qwen-2.5-1.5b-translate` is
Qwen2.5-1.5B-Instruct (int4 ONNX, about 1 GB) driven by a translation prompt and decoded greedily, so the same input
gives the same output. It works best with major languages (English, Chinese, French, Spanish, German, Japanese, Korean and
similar); quality for rare languages is lower.

```csharp
using CommunityToolkit.AI.Translation;

var model = TranslationModel.FromCatalog("qwen-2.5-1.5b-translate");
await model.EnsureReadyAsync();
await using TranslationClient client = await model.GetClientAsync();

TranslationResult result = await client.TranslateAsync("Where is the train station?", "French");
Console.WriteLine(result.Text);

// Optional source language hint; otherwise the model detects it.
string text = await client.TranslateTextAsync("Guten Morgen", "en-US", new TranslationOptions { SourceLanguage = "German" });
```

- Target and source languages are names or BCP-47 tags (`French`, `fr-FR`).
- Line breaks are preserved. Input is limited to 32,000 characters; translate longer documents in pieces.
- The model shares the host process with other sessions that use the same model.
