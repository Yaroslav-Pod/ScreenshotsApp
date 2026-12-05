using System.Diagnostics;
using System.Globalization;
using System.Text;
using Screenshots.Core.Abstractions;
using Screenshots.Core.Packs;
using Screenshots.Ocr.Onnx;

namespace Screenshots.Bench;

/// <summary>
/// Runs the real OCR engine over images and reports lines, scores, time and memory.
/// The recognized text goes only where it is asked to: to the <c>--out</c> file, and to the console with <c>--print</c>.
/// Without either, the console shows counts and timings only.
/// </summary>
internal static class OcrCommand
{
    private static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".webp", ".bmp"];

    public static async Task<int> RunAsync(string[] args)
    {
        if (!TryParse(args, out var options, out var error))
        {
            Console.Error.WriteLine(error);
            return 64;
        }

        var files = options.Inputs.SelectMany(ExpandInput).ToList();
        if (files.Count == 0)
        {
            Console.Error.WriteLine("No image files found in the given paths.");
            return 64;
        }

        // The engine takes the models folder from IAppPaths; the rest of the paths are not used by OCR.
        var scratch = Path.Combine(Path.GetTempPath(), "screenshots-bench");
        var paths = new BenchPaths(scratch, options.ModelsFolder);
        using var http = new HttpClient();
        var catalog = ModelCatalog.BuiltIn;
        var store = new ModelStore(paths, catalog, http);
        using var engine = new PaddleOcrEngine(store, catalog, paths);

        if (!engine.IsAvailable)
        {
            Console.Error.WriteLine("The OCR engine is not available. " + DescribeMissing(store, catalog, paths));
            return 2;
        }

        Console.WriteLine($"Engine {engine.Name} v{engine.Version}, {files.Count} file(s)");
        using var textFile = options.OutFile is null ? null : new StreamWriter(options.OutFile, append: false, new UTF8Encoding(false));

        var failures = 0;
        var timings = new List<double>();
        var totalLines = 0;
        using var process = Process.GetCurrentProcess();
        TimeSpan cpuAfterFirst = default;
        long wallAfterFirst = 0;
        for (var index = 0; index < files.Count; index++)
        {
            if (index == 1)
            {
                // CPU is counted from here, so loading the models with the first file is left out.
                process.Refresh();
                cpuAfterFirst = process.TotalProcessorTime;
                wallAfterFirst = Stopwatch.GetTimestamp();
            }

            var file = files[index];
            var started = Stopwatch.GetTimestamp();
            try
            {
                var result = await engine.RecognizeAsync(file, CancellationToken.None);
                var ms = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                var mean = result.Lines.Count == 0 ? 0 : result.Lines.Average(l => l.Score);
                var note = index == 0 ? " (includes loading the models)" : string.Empty;
                Console.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"{Path.GetFileName(file)}: {result.Lines.Count} lines, mean score {mean:F2}, {ms:F0} ms{note}"));
                if (index > 0)
                {
                    timings.Add(ms);
                }

                totalLines += result.Lines.Count;
                WriteText(file, result, textFile, options.Print);
            }
            catch (Exception ex)
            {
                // Only the exception's own message: it never contains recognized text.
                failures++;
                Console.WriteLine($"{Path.GetFileName(file)}: FAILED {ex.GetType().Name}: {ex.Message}");
            }
        }

        process.Refresh();
        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"Done: {files.Count - failures} read, {failures} failed, {totalLines} lines."));
        if (timings.Count > 0)
        {
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"Time per file after the first: mean {timings.Average():F0} ms, max {timings.Max():F0} ms."));

            // Share of the whole machine: 100% means every logical core was busy all the time.
            var cpu = (process.TotalProcessorTime - cpuAfterFirst).TotalMilliseconds;
            var wall = Stopwatch.GetElapsedTime(wallAfterFirst).TotalMilliseconds;
            Console.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"CPU after the first file: {cpu / wall / Environment.ProcessorCount * 100:F0}% of {Environment.ProcessorCount} logical cores ({cpu / wall:F1} cores busy on average)."));
        }

        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"Peak working set {process.PeakWorkingSet64 / 1048576.0:F0} MB, peak private {process.PeakPagedMemorySize64 / 1048576.0:F0} MB."));
        return failures == 0 ? 0 : 1;
    }

    private static void WriteText(string file, OcrResult result, StreamWriter? textFile, bool print)
    {
        if (textFile is null && !print)
        {
            return;
        }

        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"=== {Path.GetFileName(file)}");
        foreach (var line in result.Lines)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"[{line.Score:F2}] {line.Text}");
        }

        textFile?.Write(text.ToString());
        if (print)
        {
            Console.Write(text.ToString());
        }
    }

    private static string DescribeMissing(ModelStore store, ModelCatalog catalog, IAppPaths paths)
    {
        var model = catalog.Get(ModelCatalog.EslavRecognizer);
        var recognizer = Path.Combine(paths.ModelsFolder, model.FileName);
        if (!File.Exists(recognizer))
        {
            return $"{model.FileName} is not in {paths.ModelsFolder}.";
        }

        if (!store.IsInstalled(ModelCatalog.EslavRecognizer))
        {
            return $"{model.FileName} in {paths.ModelsFolder} does not match the expected SHA-256.";
        }

        return $"The detector or classifier is missing in {Path.Combine(AppContext.BaseDirectory, "models", "v5")}.";
    }

    private static IEnumerable<string> ExpandInput(string input)
    {
        if (Directory.Exists(input))
        {
            return Directory.EnumerateFiles(input)
                .Where(f => ImageExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
                .Order(StringComparer.OrdinalIgnoreCase);
        }

        return File.Exists(input) ? [input] : [];
    }

    private static bool TryParse(string[] args, out Options options, out string error)
    {
        string? models = null;
        string? output = null;
        var print = false;
        var inputs = new List<string>();
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--models" when i + 1 < args.Length:
                    models = args[++i];
                    break;
                case "--out" when i + 1 < args.Length:
                    output = args[++i];
                    break;
                case "--print":
                    print = true;
                    break;
                default:
                    inputs.Add(args[i]);
                    break;
            }
        }

        options = new Options(models ?? string.Empty, output, print, inputs);
        error = string.Empty;
        if (models is null || !Directory.Exists(models))
        {
            error = "--models <folder> is required and must be the folder that holds eslav_PP-OCRv5_rec_mobile.onnx.";
            return false;
        }

        return true;
    }

    private sealed record Options(string ModelsFolder, string? OutFile, bool Print, List<string> Inputs);

    private sealed class BenchPaths(string dataFolder, string modelsFolder) : IAppPaths
    {
        public string DataFolder { get; } = dataFolder;

        public string DatabasePath { get; } = Path.Combine(dataFolder, "screenshots.db");

        public string ThumbnailsFolder { get; } = Path.Combine(dataFolder, "thumbs");

        public string ModelsFolder { get; } = modelsFolder;
    }
}
