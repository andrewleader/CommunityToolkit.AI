using CommunityToolkit.AI.Protocol;
using CommunityToolkit.AI.Protocol.Ocr;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using StbImageSharp;

namespace CommunityToolkit.AI.Host.Adapters;

/// <summary>
/// OCR on ONNX Runtime with PP-OCR models: a DB text detector finds text lines and a CRNN recognizer reads each one.
/// Runs on the CPU. The model directory holds the detector, the recognizer and the recognizer's dictionary.
/// </summary>
internal sealed class PaddleOcrAdapter : IOcrAdapter
{
    public const string Id = "ort-ppocr";
    private const int MaxPixels = 40_000_000;
    private const int DefaultRecognizerHeight = 48;
    private const int MaxRecognizerWidth = 3200;
    private const float DropScore = 0.5f;
    private readonly InferenceSession _detector;
    private readonly InferenceSession _recognizer;
    private readonly string _detInput;
    private readonly string _recInput;
    private readonly int _recHeight;
    private readonly int _maxSide;
    private readonly List<string> _dictionary;

    public PaddleOcrAdapter(ModelInfo model)
    {
        string Param(string key, string fallback) => model.Parameters.TryGetValue(key, out var v) && v.Length > 0 ? v : fallback;

        _maxSide = int.TryParse(Param("maxSide", "960"), out int maxSide) && maxSide >= 32 ? maxSide : 960;
        _dictionary = PaddleOcrProcessing.LoadDictionary(Path.Combine(model.Directory, Param("dictionary", "dict.txt")));

        using var options = new SessionOptions();
        if (model.Ep != "cpu")
        {
            options.AppendExecutionProvider(model.Ep, new Dictionary<string, string>());
        }

        _detector = new InferenceSession(Path.Combine(model.Directory, Param("detector", "det.onnx")), options);
        _recognizer = new InferenceSession(Path.Combine(model.Directory, Param("recognizer", "rec.onnx")), options);
        _detInput = _detector.InputMetadata.Keys.First();
        _recInput = _recognizer.InputMetadata.Keys.First();
        var recDims = _recognizer.InputMetadata[_recInput].Dimensions;
        _recHeight = recDims.Length == 4 && recDims[2] > 0 ? recDims[2] : DefaultRecognizerHeight;
    }

    public string Task => OcrContract.TaskId;

    public IDisposable? CreateSession() => null;

    public OcrRecognizeResult Recognize(OcrRecognizeRequest request, CancellationToken ct)
    {
        var (rgb, width, height) = Decode(request.Image);
        int stride = width * 3;

        var (detWidth, detHeight) = PaddleOcrProcessing.DetectionSize(width, height, _maxSide);
        var detTensor = PaddleOcrProcessing.ToTensor(rgb, stride, new OcrBox(0, 0, width, height), detWidth, detHeight, detection: true, width, height);
        ct.ThrowIfCancellationRequested();
        float[] map;
        using (var output = _detector.Run([NamedOnnxValue.CreateFromTensor(_detInput, new DenseTensor<float>(detTensor, [1, 3, detHeight, detWidth]))]))
        {
            var result = output.First().AsTensor<float>();
            if (result.Dimensions.Length < 2 || result.Dimensions[^1] != detWidth || result.Dimensions[^2] != detHeight)
            {
                throw new RpcException(ErrorCodes.Internal, "The OCR detector returned an unexpected output shape.");
            }

            map = result.ToArray();
        }

        var lines = new List<OcrWireLine>();
        foreach (var box in PaddleOcrProcessing.ExtractBoxes(map, detWidth, detHeight, width, height))
        {
            ct.ThrowIfCancellationRequested();
            var (text, confidence) = Read(rgb, stride, width, height, box);
            if (text.Length > 0 && confidence >= DropScore)
            {
                lines.Add(new OcrWireLine { Text = text, X = box.X, Y = box.Y, Width = box.Width, Height = box.Height, Confidence = confidence });
            }
        }

        return new OcrRecognizeResult { Lines = lines };
    }

    public void Dispose()
    {
        _detector.Dispose();
        _recognizer.Dispose();
    }

    private (string Text, float Confidence) Read(byte[] rgb, int stride, int width, int height, OcrBox box)
    {
        int recWidth = Math.Clamp((int)Math.Ceiling(_recHeight * box.Width / Math.Max(box.Height, 1)), 16, MaxRecognizerWidth);
        var tensor = PaddleOcrProcessing.ToTensor(rgb, stride, box, recWidth, _recHeight, detection: false, width, height);
        using var output = _recognizer.Run([NamedOnnxValue.CreateFromTensor(_recInput, new DenseTensor<float>(tensor, [1, 3, _recHeight, recWidth]))]);
        var probabilities = output.First().AsTensor<float>();
        if (probabilities.Dimensions.Length != 3)
        {
            throw new RpcException(ErrorCodes.Internal, "The OCR recognizer returned an unexpected output shape.");
        }

        return PaddleOcrProcessing.CtcDecode(probabilities.ToArray(), probabilities.Dimensions[1], probabilities.Dimensions[2], _dictionary);
    }

    /// <summary>Decodes PNG, JPEG or BMP to RGB, compositing transparency onto white.</summary>
    private static (byte[] Rgb, int Width, int Height) Decode(string base64)
    {
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(base64);
        }
        catch (FormatException)
        {
            throw new RpcException(ErrorCodes.InvalidRequest, "The image is not valid base64.");
        }

        ImageInfo? info;
        using (var header = new MemoryStream(bytes))
        {
            info = ImageInfo.FromStream(header);
        }

        if (info is null || info.Value.Width <= 0 || info.Value.Height <= 0)
        {
            throw new RpcException(ErrorCodes.InvalidRequest, "The image is not a supported PNG, JPEG or BMP.");
        }

        if ((long)info.Value.Width * info.Value.Height > MaxPixels)
        {
            throw new RpcException(ErrorCodes.InvalidRequest, $"Images larger than {MaxPixels / 1_000_000} megapixels are not supported.");
        }

        ImageResult image;
        try
        {
            image = ImageResult.FromMemory(bytes, ColorComponents.RedGreenBlueAlpha);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            throw new RpcException(ErrorCodes.InvalidRequest, "The image could not be decoded.");
        }

        var rgb = new byte[image.Width * image.Height * 3];
        for (int i = 0, p = 0; i < rgb.Length; i += 3, p += 4)
        {
            int alpha = image.Data[p + 3];
            for (int c = 0; c < 3; c++)
            {
                rgb[i + c] = (byte)(((image.Data[p + c] * alpha) + (255 * (255 - alpha)) + 127) / 255);
            }
        }

        return (rgb, image.Width, image.Height);
    }
}
