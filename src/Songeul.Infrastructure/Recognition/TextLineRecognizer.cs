using System.Text;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace Songeul.Infrastructure.Recognition;

public sealed record RecognizedText(string Text, double Confidence);

/// <summary>
/// PP-OCRv5 한국어 인식 모델(ONNX, CPU)로 글자 한 줄을 읽는다. PC 안에서만 실행한다.
/// 입력 [1,3,48,W] RGB (v/255−0.5)/0.5, 출력 CTC(0 = blank, 1..N = 사전 줄, N+1 = 공백).
/// </summary>
public sealed class TextLineRecognizer : IDisposable
{
    public const int InputHeight = 48;
    public const int MaxWidth = 1600;
    private const string ModelFolder = "korean_PP-OCRv5_mobile_rec";

    private readonly InferenceSession _session;
    private readonly string[] _dict;
    private readonly string _inputName;
    private readonly Lock _gate = new();

    public static string DefaultModelDirectory => Path.Combine(AppContext.BaseDirectory, "Models", ModelFolder);

    public TextLineRecognizer(string modelDirectory)
    {
        var model = Path.Combine(modelDirectory, "rec.onnx");
        var dict = Path.Combine(modelDirectory, "dict.txt");
        if (!File.Exists(model)) throw new FileNotFoundException("인식 모델 파일이 없습니다.", model);
        if (!File.Exists(dict)) throw new FileNotFoundException("인식 사전 파일이 없습니다.", dict);
        _dict = File.ReadAllLines(dict, Encoding.UTF8);
        var options = new SessionOptions { IntraOpNumThreads = Math.Max(1, Environment.ProcessorCount / 2) };
        _session = new InferenceSession(model, options);
        _inputName = _session.InputMetadata.Keys.First();

        // 출력 클래스 수 = blank + 사전 줄 수 + 공백. 맞지 않으면 사전이 손상되었거나 다른 모델의 것이다.
        var classes = _session.OutputMetadata.Values.First().Dimensions.LastOrDefault();
        if (classes > 0 && _dict.Length != classes - 2)
        {
            _session.Dispose();
            throw new InvalidDataException($"인식 사전({_dict.Length}줄)이 모델({classes - 2}글자)과 맞지 않습니다. 앱을 다시 설치하세요.");
        }
    }

    public RecognizedText Recognize(GrayImage line)
    {
        var width = Math.Clamp((int)Math.Round(line.Width * (double)InputHeight / line.Height), 8, MaxWidth);
        var input = line.Height == InputHeight && line.Width == width ? line : line.Resize(width, InputHeight);

        var plane = InputHeight * width;
        var data = new float[3 * plane];
        for (var i = 0; i < plane; i++)
        {
            var v = (input.Pixels[i] / 255f - 0.5f) / 0.5f;
            data[i] = v;
            data[plane + i] = v;
            data[2 * plane + i] = v;
        }
        var tensor = new DenseTensor<float>(data, [1, 3, InputHeight, width]);

        lock (_gate)
        {
            using var results = _session.Run([NamedOnnxValue.CreateFromTensor(_inputName, tensor)]);
            return Decode(results.First().AsTensor<float>());
        }
    }

    private RecognizedText Decode(Tensor<float> output)
    {
        int steps = output.Dimensions[1], classes = output.Dimensions[2];
        var sb = new StringBuilder();
        var confidences = new List<double>();
        var previous = -1;
        for (var t = 0; t < steps; t++)
        {
            var best = 0;
            var bestP = float.MinValue;
            for (var c = 0; c < classes; c++)
            {
                var p = output[0, t, c];
                if (p > bestP) { bestP = p; best = c; }
            }
            if (best != 0 && best != previous)
            {
                sb.Append(best - 1 < _dict.Length ? _dict[best - 1] : " ");
                confidences.Add(bestP);
            }
            previous = best;
        }
        return new RecognizedText(sb.ToString(), confidences.Count == 0 ? 0 : confidences.Average());
    }

    public void Dispose() => _session.Dispose();
}
