namespace CommunityToolkit.AI.Host.Adapters;

/// <summary>Axis-aligned box in image pixels.</summary>
internal readonly record struct OcrBox(float X, float Y, float Width, float Height);

/// <summary>Pre and post-processing for the PP-OCR detection (DB) and recognition (CRNN + CTC) models. Pure functions, no model access.</summary>
internal static class PaddleOcrProcessing
{
    private static readonly float[] s_detMean = [0.485f, 0.456f, 0.406f];
    private static readonly float[] s_detStd = [0.229f, 0.224f, 0.225f];

    /// <summary>Chooses the detector input size: the longest side is capped at <paramref name="maxSide"/>; both sides are multiples of 32.</summary>
    public static (int Width, int Height) DetectionSize(int width, int height, int maxSide)
    {
        double ratio = Math.Max(width, height) > maxSide ? (double)maxSide / Math.Max(width, height) : 1;
        static int Round32(double v) => Math.Max(32, (int)Math.Round(v / 32) * 32);
        return (Round32(width * ratio), Round32(height * ratio));
    }

    /// <summary>Resizes the RGB region to <paramref name="outWidth"/> x <paramref name="outHeight"/> and writes a normalized BGR CHW tensor.</summary>
    public static float[] ToTensor(byte[] rgb, int stride, OcrBox region, int outWidth, int outHeight, bool detection, int imageWidth, int imageHeight)
    {
        var tensor = new float[3 * outWidth * outHeight];
        int plane = outWidth * outHeight;
        float scaleX = region.Width / outWidth;
        float scaleY = region.Height / outHeight;
        for (int y = 0; y < outHeight; y++)
        {
            float sy = Math.Clamp(region.Y + ((y + 0.5f) * scaleY) - 0.5f, 0, imageHeight - 1);
            int y0 = (int)sy;
            int y1 = Math.Min(y0 + 1, imageHeight - 1);
            float fy = sy - y0;
            for (int x = 0; x < outWidth; x++)
            {
                float sx = Math.Clamp(region.X + ((x + 0.5f) * scaleX) - 0.5f, 0, imageWidth - 1);
                int x0 = (int)sx;
                int x1 = Math.Min(x0 + 1, imageWidth - 1);
                float fx = sx - x0;
                for (int c = 0; c < 3; c++)
                {
                    float top = (rgb[(y0 * stride) + (x0 * 3) + c] * (1 - fx)) + (rgb[(y0 * stride) + (x1 * 3) + c] * fx);
                    float bottom = (rgb[(y1 * stride) + (x0 * 3) + c] * (1 - fx)) + (rgb[(y1 * stride) + (x1 * 3) + c] * fx);
                    float value = (((top * (1 - fy)) + (bottom * fy)) / 255f);

                    // The models were trained on BGR input: channel 0 of the tensor is blue.
                    int channel = 2 - c;
                    tensor[(channel * plane) + (y * outWidth) + x] = detection ? (value - s_detMean[channel]) / s_detStd[channel] : (value - 0.5f) / 0.5f;
                }
            }
        }

        return tensor;
    }

    /// <summary>
    /// Turns the detector's probability map into text boxes: binarize, label connected regions, score, unclip, map back to the
    /// original image. Boxes are axis-aligned, which suits horizontal text.
    /// </summary>
    public static List<OcrBox> ExtractBoxes(float[] map, int mapWidth, int mapHeight, int imageWidth, int imageHeight, float threshold = 0.3f, float boxScore = 0.6f, float unclipRatio = 1.5f, int maxBoxes = 1000)
    {
        var visited = new bool[map.Length];
        var stack = new Stack<int>();
        var boxes = new List<OcrBox>();
        for (int start = 0; start < map.Length; start++)
        {
            if (visited[start] || map[start] <= threshold)
            {
                continue;
            }

            int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
            visited[start] = true;
            stack.Push(start);
            while (stack.Count > 0)
            {
                int i = stack.Pop();
                int x = i % mapWidth;
                int y = i / mapWidth;
                minX = Math.Min(minX, x);
                maxX = Math.Max(maxX, x);
                minY = Math.Min(minY, y);
                maxY = Math.Max(maxY, y);
                for (int dy = -1; dy <= 1; dy++)
                {
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = x + dx, ny = y + dy;
                        if (nx < 0 || ny < 0 || nx >= mapWidth || ny >= mapHeight)
                        {
                            continue;
                        }

                        int n = (ny * mapWidth) + nx;
                        if (!visited[n] && map[n] > threshold)
                        {
                            visited[n] = true;
                            stack.Push(n);
                        }
                    }
                }
            }

            float w = maxX - minX + 1;
            float h = maxY - minY + 1;
            if (Math.Min(w, h) < 3)
            {
                continue;
            }

            double sum = 0;
            for (int y = minY; y <= maxY; y++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    sum += map[(y * mapWidth) + x];
                }
            }

            if (sum / (w * h) < boxScore)
            {
                continue;
            }

            // The model predicts shrunken text kernels; grow the box by area * ratio / perimeter on every side.
            float distance = w * h * unclipRatio / (2 * (w + h));
            float left = Math.Max(0, minX - distance);
            float top = Math.Max(0, minY - distance);
            float right = Math.Min(mapWidth, maxX + 1 + distance);
            float bottom = Math.Min(mapHeight, maxY + 1 + distance);
            float sx = (float)imageWidth / mapWidth;
            float sy = (float)imageHeight / mapHeight;
            boxes.Add(new OcrBox(left * sx, top * sy, (right - left) * sx, (bottom - top) * sy));
            if (boxes.Count >= maxBoxes)
            {
                break;
            }
        }

        return SortReadingOrder(boxes);
    }

    /// <summary>Top-to-bottom, then left-to-right within boxes that share a line.</summary>
    public static List<OcrBox> SortReadingOrder(List<OcrBox> boxes)
    {
        var result = new List<OcrBox>(boxes.Count);
        var remaining = boxes.OrderBy(b => b.Y).ToList();
        while (remaining.Count > 0)
        {
            var first = remaining[0];
            float centerY = first.Y + (first.Height / 2);
            var line = remaining.Where(b => Math.Abs((b.Y + (b.Height / 2)) - centerY) <= Math.Max(b.Height, first.Height) / 2).OrderBy(b => b.X).ToList();
            result.AddRange(line);
            remaining.RemoveAll(line.Contains);
        }

        return result;
    }

    /// <summary>Greedy CTC decoding of [steps, classes] probabilities. Class 0 is blank; class n maps to dictionary entry n - 1.</summary>
    public static (string Text, float Confidence) CtcDecode(ReadOnlySpan<float> probabilities, int steps, int classes, IReadOnlyList<string> dictionary)
    {
        var text = new System.Text.StringBuilder();
        double confidence = 0;
        int count = 0;
        int previous = 0;
        for (int t = 0; t < steps; t++)
        {
            var row = probabilities.Slice(t * classes, classes);
            int best = 0;
            for (int c = 1; c < classes; c++)
            {
                if (row[c] > row[best])
                {
                    best = c;
                }
            }

            if (best != 0 && best != previous && best - 1 < dictionary.Count)
            {
                text.Append(dictionary[best - 1]);
                confidence += row[best];
                count++;
            }

            previous = best;
        }

        return (text.ToString(), count == 0 ? 0 : (float)(confidence / count));
    }

    /// <summary>Reads a recognizer dictionary (one entry per line). Models trained with a space class expect a trailing space entry.</summary>
    public static List<string> LoadDictionary(string path)
    {
        var entries = File.ReadAllText(path, System.Text.Encoding.UTF8).Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        if (entries.Count > 0 && entries[^1].Length == 0)
        {
            entries.RemoveAt(entries.Count - 1);
        }

        entries.Add(" ");
        return entries;
    }
}
