using Microsoft.ML.OnnxRuntime;
using RapidOcrNet;
using Screenshots.Core.Abstractions;
using Screenshots.Core.Packs;
using SkiaSharp;
using OcrResult = Screenshots.Core.Abstractions.OcrResult;

namespace Screenshots.Ocr.Onnx;

/// <summary>
/// <see cref="IOcrEngine"/> over RapidOcrNet with PP-OCRv5 models:
/// the detector finds text lines, the recognizer (<c>eslav</c>: Ukrainian, Russian, Belarusian and English in one
/// model) reads them. The detector and the classifier come with the RapidOcrNet package, next to the program;
/// the recognizer is downloaded or imported by <see cref="ModelStore"/>, which checks its SHA-256.
/// </summary>
/// <remarks>
/// A missing or unloadable model makes <see cref="IsAvailable"/> false instead of throwing, so the OCR stage is
/// marked unavailable and the rest of the app keeps working. The answer is remembered, because the pipeline asks
/// often and checking the recognizer means hashing an 8 MB file.
/// </remarks>
public sealed class PaddleOcrEngine : IOcrEngine, IDisposable
{
    // Longer side of the image the detector sees. RapidOcrNet's default (1024) is too small for the small labels of a
    // 1920x1080 screenshot. Images are not enlarged; the recognizer reads crops of the original.
    private const int DetectorMaxSide = 1600;

    private static readonly RapidOcrOptions Options = RapidOcrOptions.Default with
    {
        ImgResize = DetectorMaxSide,
        // Screenshot text is upright; skipping the 180 degree check saves time.
        DoAngle = false,
    };

    private const string DetectorFile = "ch_PP-OCRv5_mobile_det.onnx";
    private const string ClassifierFile = "ch_PP-LCNet_x0_25_textline_ori_cls_mobile.onnx";

    private readonly ModelStore _models;
    private readonly string _recognizerPath;
    private readonly string _detectorPath;
    private readonly string _classifierPath;
    private readonly string _modelsFolder;

    // RapidOcr is not safe for parallel calls.
    private readonly SemaphoreSlim _recognizeLock = new(1, 1);
    private RapidOcr? _ocr;

    // State that other threads read (the pipeline) and write (ModelsChanged, a failed load).
    private readonly object _gate = new();
    private bool? _recognizerVerified;
    private FileStamp _verifiedStamp;
    private bool _loadFailed;
    private bool _reloadNeeded;

    public PaddleOcrEngine(ModelStore models, ModelCatalog catalog, IAppPaths paths)
    {
        _models = models;
        _modelsFolder = paths.ModelsFolder;
        _recognizerPath = Path.Combine(paths.ModelsFolder, catalog.Get(ModelCatalog.EslavRecognizer).FileName);

        var packaged = Path.Combine(AppContext.BaseDirectory, "models", "v5");
        _detectorPath = Path.Combine(packaged, DetectorFile);
        _classifierPath = Path.Combine(packaged, ClassifierFile);

        models.ModelsChanged += OnModelsChanged;
    }

    public string Name => "paddle-v5-eslav";

    public int Version => 1;

    public bool IsAvailable
    {
        get
        {
            if (!File.Exists(_detectorPath) || !File.Exists(_classifierPath))
            {
                return false;
            }

            lock (_gate)
            {
                if (_loadFailed)
                {
                    return false;
                }

                // The remembered answer holds while the file is the same one (size and time). That also notices a
                // deleted or replaced file without hashing 8 MB on every call.
                var stamp = FileStamp.Of(_recognizerPath);
                if (_recognizerVerified is null || stamp != _verifiedStamp)
                {
                    _recognizerVerified = stamp.Exists && _models.IsInstalled(ModelCatalog.EslavRecognizer);
                    _verifiedStamp = stamp;
                }

                return _recognizerVerified.Value;
            }
        }
    }

    public async Task<OcrResult> RecognizeAsync(string imagePath, CancellationToken cancellationToken)
    {
        await _recognizeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var ocr = EnsureLoaded();
            using var bitmap = SKBitmap.Decode(imagePath)
                ?? throw new InvalidDataException("The file is not an image that can be read.");
            var result = await ocr.DetectAsync(bitmap, Options, null, cancellationToken).ConfigureAwait(false);
            return new OcrResult(ToLines(result));
        }
        finally
        {
            _recognizeLock.Release();
        }
    }

    public void Dispose()
    {
        _models.ModelsChanged -= OnModelsChanged;
        _ocr?.Dispose();
        _recognizeLock.Dispose();
    }

    private void OnModelsChanged(object? sender, EventArgs e)
    {
        lock (_gate)
        {
            _recognizerVerified = null;
            _loadFailed = false;
            _reloadNeeded = true;
        }
    }

    /// <summary>Called while holding the recognize lock, so only one thread loads or replaces the models.</summary>
    private RapidOcr EnsureLoaded()
    {
        bool reload;
        lock (_gate)
        {
            reload = _reloadNeeded;
            _reloadNeeded = false;
        }

        if (reload)
        {
            _ocr?.Dispose();
            _ocr = null;
        }

        if (_ocr is not null)
        {
            return _ocr;
        }

        try
        {
            return _ocr = Load();
        }
        catch (Exception)
        {
            // Models that are present but cannot be loaded would fail every screenshot three times.
            // The engine reports itself unavailable instead, until the models change.
            lock (_gate)
            {
                _loadFailed = true;
            }

            throw;
        }
    }

    private RapidOcr Load()
    {
        var recognizer = _models.GetVerifiedPath(ModelCatalog.EslavRecognizer)
            ?? throw new FileNotFoundException("The recognizer model is not installed.");
        foreach (var packaged in new[] { _detectorPath, _classifierPath })
        {
            if (!File.Exists(packaged))
            {
                throw new FileNotFoundException($"The packaged model file {Path.GetFileName(packaged)} is missing.");
            }
        }

        var dictionary = WriteDictionary(recognizer);
        var ocr = new RapidOcr();
        try
        {
            ocr.InitModels(_detectorPath, _classifierPath, recognizer, dictionary, numThread: Math.Max(1, Environment.ProcessorCount / 2));
            return ocr;
        }
        catch (Exception)
        {
            ocr.Dispose();
            throw;
        }
    }

    /// <summary>
    /// The recognizer's character list (one character per line, in the order the model was trained with) is stored in
    /// the ONNX file's metadata under "character". It is written out next to the model on every load, so the
    /// list always belongs to the model that is loaded and there is no second file to download and verify.
    /// </summary>
    private string WriteDictionary(string recognizerPath)
    {
        using var session = new InferenceSession(recognizerPath);
        if (!session.ModelMetadata.CustomMetadataMap.TryGetValue("character", out var characters))
        {
            throw new InvalidDataException("The recognizer model has no character list in its metadata.");
        }

        var path = Path.Combine(_modelsFolder, Path.GetFileNameWithoutExtension(recognizerPath) + ".dict.txt");
        var temp = path + ".tmp";
        File.WriteAllText(temp, characters.ReplaceLineEndings("\n"));
        File.Move(temp, path, overwrite: true);
        return path;
    }

    /// <summary>
    /// RapidOcrNet text blocks to lines in reading order. Blocks whose vertical centres are close belong to one row
    /// (the row is decided by its first block, so the grouping cannot drift); rows go top to bottom, blocks of a row
    /// left to right.
    /// </summary>
    internal static List<OcrLine> ToLines(RapidOcrNet.OcrResult result)
    {
        var blocks = new List<OcrLine>(result.TextBlocks.Length);
        foreach (var block in result.TextBlocks)
        {
            var text = block.Text?.Trim();
            if (string.IsNullOrEmpty(text) || block.BoxPoints.Length == 0)
            {
                continue;
            }

            int minX = block.BoxPoints.Min(p => p.X), maxX = block.BoxPoints.Max(p => p.X);
            int minY = block.BoxPoints.Min(p => p.Y), maxY = block.BoxPoints.Max(p => p.Y);
            float score = block.CharScores is { Length: > 0 } scores ? scores.Average() : block.BoxScore;
            var x = Math.Max(0, minX);
            var y = Math.Max(0, minY);
            blocks.Add(new OcrLine(text, new PixelRect(x, y, Math.Max(1, maxX - minX), Math.Max(1, maxY - minY)), score));
        }

        return GroupIntoReadingOrder(blocks);
    }

    private static List<OcrLine> GroupIntoReadingOrder(List<OcrLine> blocks)
    {
        var rows = new List<(int CenterY, int Height, List<OcrLine> Lines)>();
        foreach (var line in blocks.OrderBy(l => l.Box.Y).ThenBy(l => l.Box.X))
        {
            var centerY = line.Box.Y + (line.Box.Height / 2);
            var rowIndex = rows.FindIndex(r => Math.Abs(centerY - r.CenterY) <= Math.Min(line.Box.Height, r.Height) / 2);
            if (rowIndex < 0)
            {
                rows.Add((centerY, line.Box.Height, [line]));
            }
            else
            {
                rows[rowIndex].Lines.Add(line);
            }
        }

        return [.. rows.SelectMany(r => r.Lines.OrderBy(l => l.Box.X))];
    }

    private readonly record struct FileStamp(bool Exists, long Length, long LastWriteTicks)
    {
        public static FileStamp Of(string path)
        {
            var info = new FileInfo(path);
            return info.Exists ? new FileStamp(true, info.Length, info.LastWriteTimeUtc.Ticks) : default;
        }
    }
}
