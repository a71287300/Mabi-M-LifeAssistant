using System.Diagnostics;
using System.IO;
using System.Windows.Media.Imaging;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.EP.WebGpu;
using RapidOcrNet;
using SkiaSharp;

namespace MabiLifeAssistant;

internal sealed class ScreenTextRecognizer : IDisposable
{
    private static readonly Lazy<OrtEpDevice> GpuDevice = new(FindGpuDevice);
    private readonly RapidOcrModelSet _modelSet;
    private readonly object _engineLock = new();
    private RapidOcr _engine;
    private volatile bool _usingGpu;

    private ScreenTextRecognizer(RapidOcrModelSet modelSet, RapidOcr engine, bool gpuRequested, bool usingGpu)
    {
        _modelSet = modelSet;
        _engine = engine;
        GpuRequested = gpuRequested;
        _usingGpu = usingGpu;
    }

    public bool GpuRequested { get; }
    public bool UsingGpu => _usingGpu;

    public static ScreenTextRecognizer Create() => Create(preferGpu: false);

    public static ScreenTextRecognizer Create(bool preferGpu)
    {
        var baseDirectory = AppContext.BaseDirectory;
        var modelDirectory = Path.Combine(baseDirectory, "models", "v6");
        var modelSet = RapidOcrModelSet.PPOCRv6Small with
        {
            DetModelPath = Path.Combine(modelDirectory, "PP-OCRv6_det_small.onnx"),
            RecModelPath = Path.Combine(modelDirectory, "PP-OCRv6_rec_small.onnx"),
            KeysPath = Path.Combine(modelDirectory, "ppocrv6_small_dict.txt"),
            ClsModelPath = Path.Combine(baseDirectory, "models", "v5", "ch_PP-LCNet_x0_25_textline_ori_cls_mobile.onnx")
        };

        foreach (var path in new[] { modelSet.DetModelPath, modelSet.RecModelPath, modelSet.KeysPath })
        {
            if (!File.Exists(path))
                throw new InvalidOperationException($"RapidOCR 模型檔案遺失：{path}");
        }

        if (preferGpu)
        {
            try
            {
                using var options = RapidOcr.GetDefaultSessionOptions();
                options.AppendExecutionProvider(OrtEnv.Instance(), new[] { GpuDevice.Value }, new Dictionary<string, string>());
                return new ScreenTextRecognizer(modelSet, LoadEngine(modelSet, options), gpuRequested: true, usingGpu: true);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"OCR GPU initialization failed: {ex}");
            }
        }

        return new ScreenTextRecognizer(modelSet, LoadEngine(modelSet), gpuRequested: preferGpu, usingGpu: false);
    }

    private static OrtEpDevice FindGpuDevice()
    {
        var environment = OrtEnv.Instance();
        var publishedLibrary = Path.Combine(AppContext.BaseDirectory, "onnxruntime_providers_webgpu.dll");
        var library = File.Exists(publishedLibrary) ? publishedLibrary : WebGpuEp.GetLibraryPath();
        environment.RegisterExecutionProviderLibrary("MabiLifeAssistantWebGpu", library);
        return environment.GetEpDevices().FirstOrDefault(device =>
            device.EpName == WebGpuEp.GetEpName() && device.HardwareDevice.Type == OrtHardwareDeviceType.GPU)
            ?? throw new NotSupportedException("找不到可使用的 GPU。");
    }

    private static RapidOcr LoadEngine(RapidOcrModelSet modelSet, SessionOptions? options = null)
    {
        var engine = new RapidOcr();
        try
        {
            if (options is null)
                engine.InitModels(modelSet);
            else
                engine.InitModels(modelSet, options);
            return engine;
        }
        catch
        {
            engine.Dispose();
            throw;
        }
    }

    public Task<IReadOnlyList<RecognizedLine>> RecognizeAsync(BitmapSource source, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var png = new MemoryStream();
        encoder.Save(png);
        var bytes = png.ToArray();

        return Task.Run<IReadOnlyList<RecognizedLine>>(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var bitmap = SKBitmap.Decode(bytes)
                               ?? throw new InvalidOperationException("RapidOCR 無法解碼遊戲畫面。");
            lock (_engineLock)
            {
                var result = Detect(bitmap);
                return result.TextBlocks
                    .Where(block => !string.IsNullOrWhiteSpace(block.Text))
                    .Select(block => new RecognizedLine(block.Text.Trim(), ToBounds(block.BoxPoints)))
                    .Where(line => line.Bounds.Width > 0 && line.Bounds.Height > 0)
                    .ToArray();
            }
        }, cancellationToken);
    }

    private OcrResult Detect(SKBitmap bitmap)
    {
        try
        {
            return _engine.Detect(bitmap, RapidOcrOptions.PPOCRv6);
        }
        catch (OnnxRuntimeException ex) when (_usingGpu)
        {
            Debug.WriteLine($"OCR GPU inference failed: {ex}");
            var cpuEngine = LoadEngine(_modelSet);
            _engine.Dispose();
            _engine = cpuEngine;
            _usingGpu = false;
            return _engine.Detect(bitmap, RapidOcrOptions.PPOCRv6);
        }
    }

    private static System.Windows.Rect ToBounds(IReadOnlyList<SKPointI> points)
    {
        if (points.Count == 0)
            return System.Windows.Rect.Empty;

        var minX = points.Min(point => point.X);
        var maxX = points.Max(point => point.X);
        var minY = points.Min(point => point.Y);
        var maxY = points.Max(point => point.Y);
        return new System.Windows.Rect(minX, minY, maxX - minX, maxY - minY);
    }

    public static string Normalize(string value) =>
        System.Text.RegularExpressions.Regex.Replace(value, @"[\s\p{P}\p{S}]", string.Empty);

    public void Dispose()
    {
        lock (_engineLock)
            _engine.Dispose();
    }
}

internal sealed record RecognizedLine(string Text, System.Windows.Rect Bounds);
