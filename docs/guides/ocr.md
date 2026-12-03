# OCR

!!! warning "Preview"
    The `CommunityToolkit.AI.Ocr` API and its task contract (0.1) may still change. Images currently travel over the pipe
    as base64 (up to 32 MB); the shared-memory data plane lands in sprint 7.

```csharp
using CommunityToolkit.AI.Ocr;

var model = OcrModel.FromCatalog("ppocr-v5-english");
await model.EnsureReadyAsync();
await using OcrClient client = await model.GetClientAsync();

await using var image = File.OpenRead("receipt.png");
OcrResult result = await client.RecognizeAsync(image, new OcrOptions { Language = "en-US" });
foreach (OcrLine line in result.Lines)
{
    Console.WriteLine($"{line.Text} at {line.Bounds}");
}
```

Input and result types (`OcrResult`, `OcrLine`, `OcrBounds`) belong to this package; they are not shared with other tasks.

## Model

`ppocr-v5-english` runs the PP-OCRv5 text detector and English recognizer on the CPU (about 96 MB). It reads horizontal
text in English and works best on printed text; `OcrOptions.Language` is currently a hint that the model ignores. Lines
come back in reading order with axis-aligned pixel bounds and a confidence; lines below 0.5 confidence are dropped.
Images with an alpha channel are composited onto white, and images above 40 megapixels are rejected.
