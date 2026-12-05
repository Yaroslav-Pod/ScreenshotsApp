using System.Diagnostics;
using System.Globalization;
using System.Text;
using Dapper;
using Screenshots.Core.Abstractions;
using Screenshots.Core.Library;
using Screenshots.Core.Packs;
using Screenshots.Core.Search;
using Screenshots.Core.Search.Stemming;
using Screenshots.Core.Stages;
using Screenshots.Core.Storage;
using Screenshots.Ocr.Onnx;

namespace Screenshots.Bench;

/// <summary>
/// Times search, the gallery's first read, opening Detail and the queue query on a copy of a real database.
/// Opens the copy read-only and never writes to it. Prints counts and timings only: OCR text taken from the database
/// (the common and rare word) is shown only with <c>--show-text</c>.
/// </summary>
internal static class SpeedCommand
{
    private const int WarmUpRuns = 5;
    private const int SearchRuns = 50;
    private const int ReadRuns = 20;
    private const int DetailScreenshots = 20;

    private static readonly char[] Space = [' '];

    /// <summary>Used when no <c>--queries</c> file is given. <c>{common}</c> and <c>{rare}</c> are words picked from the copy.</summary>
    private static readonly string[] DefaultQueries =
    [
        "one word uk|налаштування",
        "one word en|settings",
        "one word ru|ошибка",
        "words uk|помилка оплати рахунку",
        "words en|Visual Studio C#",
        "phrase en|\"Visual Studio\"",
        "phrase uk|\"оплата рахунку\"",
        "common word|{common}",
        "rare word|{rare}",
        "typing 2|на",
        "typing 3|нал",
        "typing 4|нала",
        "typing 5|налаш",
        "mixed|GitHub пароль",
        "symbols|c++",
        "six words|помилка під час оплати рахунку картою",
    ];

    public static async Task<int> RunAsync(string[] args)
    {
        if (!TryParse(args, out var options, out var error))
        {
            Console.Error.WriteLine(error);
            return 64;
        }

#if DEBUG
        Console.WriteLine("WARNING: Debug build. Measure with -c Release.");
#endif

        var scratch = Path.Combine(Path.GetTempPath(), "screenshots-bench");
        var paths = new BenchPaths(scratch, options.DatabasePath, options.ModelsFolder ?? Path.Combine(scratch, "models"));
        var services = Services.Create(paths, options.ModelsFolder is not null);
        using var engine = services.Engine;

        var cancel = CancellationToken.None;
        var report = new StringBuilder();
        report.AppendLine(CultureInfo.InvariantCulture, $"Measured {DateTime.Now:yyyy-MM-dd HH:mm}, {Environment.ProcessorCount} logical cores, {Environment.OSVersion}, .NET {Environment.Version}.");
        report.AppendLine();

        var lines = options.QueriesFile is null ? DefaultQueries : await File.ReadAllLinesAsync(options.QueriesFile, cancel);

        // The first search of the process, before anything else touched the file: what the user gets after a start.
        // It uses the first query that needs no picked word, because picking reads every search row.
        var firstQuery = ExpandQueries(lines, (string.Empty, 0, string.Empty), showText: true).FirstOrDefault(q => q.Text.Trim().Length > 0);
        if (firstQuery is null)
        {
            Console.Error.WriteLine("No queries.");
            return 64;
        }

        var first = Stopwatch.StartNew();
        await services.Search.SearchAsync(new SearchRequest(firstQuery.Text), cancel);
        var firstSearchMs = first.Elapsed.TotalMilliseconds;

        var picked = await PickWordsAsync(services.Db, cancel);
        var queries = ExpandQueries(lines, picked, options.ShowText);

        var rows = new List<SearchRow>();
        foreach (var query in queries)
        {
            rows.Add(await MeasureSearchAsync(services, query, cancel));
            Console.WriteLine(rows[^1].ToConsole());
        }

        report.AppendLine(CultureInfo.InvariantCulture, $"Search: {WarmUpRuns} warm-up runs, then {SearchRuns} timed runs per query; times in ms (median / p95 / max for the total, median for the parts).");
        report.AppendLine();
        report.AppendLine("| Query | Candidates | FTS matches | Results | Total median | Total p95 | Total max | FTS | Scoring | Assembly | Count query |");
        report.AppendLine("|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|");
        foreach (var row in rows)
        {
            report.AppendLine(row.ToMarkdown());
        }

        report.AppendLine();
        report.AppendLine(CultureInfo.InvariantCulture, $"First search of the process (\"{firstQuery.Label}\"): {Ms(firstSearchMs)} ms.");
        report.AppendLine();

        var gallery = await TimeAsync(ReadRuns, async () =>
        {
            await services.Library.GetScreenshotsAsync(new GalleryQuery(), cancel);
            await services.Library.GetAlbumsAsync(cancel);
        });
        var screenshotCount = (await services.Library.GetScreenshotsAsync(new GalleryQuery(), cancel)).Count;

        var detailIds = await LongestTextIdsAsync(services.Db, cancel);
        var detailSearch = queries.FirstOrDefault(q => q.Label.StartsWith("common", StringComparison.Ordinal))?.Text ?? queries[0].Text;
        var detail = await TimeEachAsync(detailIds, id => services.Detail.GetDetailAsync(id, cancel));
        var found = await TimeEachAsync(detailIds, id => services.Search.FindFoundTextAsync(detailSearch, id, cancel));

        var plans = services.Plans();
        var queue = await TimeAsync(ReadRuns, () => services.Stages.FindNextAsync(plans, 3, cancel, null, [TimeSpan.FromSeconds(15), TimeSpan.FromMinutes(2)]));
        var queueNext = await services.Stages.FindNextAsync(plans, 3, cancel, null, [TimeSpan.FromSeconds(15), TimeSpan.FromMinutes(2)]);

        report.AppendLine("| Measurement | Runs | First | Median | p95 | Max |");
        report.AppendLine("|---|---:|---:|---:|---:|---:|");
        report.AppendLine(Line($"Gallery first read ({screenshotCount} screenshots + albums)", gallery));
        report.AppendLine(Line($"Detail data ({detailIds.Count} screenshots, longest text first)", detail));
        report.AppendLine(Line("Found words for Detail (common word)", found));
        report.AppendLine(Line($"Queue query FindNextAsync ({string.Join(", ", plans.Select(p => p.Name))}; {(queueNext is null ? "nothing left" : "work left")})", queue));
        report.AppendLine();

        var text = report.ToString();
        Console.WriteLine();
        Console.Write(text);
        if (options.OutFile is not null)
        {
            await File.WriteAllTextAsync(options.OutFile, text, new UTF8Encoding(false), cancel);
            Console.WriteLine($"Written to {options.OutFile}");
        }

        return 0;
    }

    private static async Task<SearchRow> MeasureSearchAsync(Services services, BenchQuery query, CancellationToken cancel)
    {
        var request = new SearchRequest(query.Text);
        var parsed = services.Parser.Parse(query.Text);
        var match = FtsQuery.Build(parsed, services.Options);

        var total = new List<double>();
        var fts = new List<double>();
        var scoring = new List<double>();
        var assembly = new List<double>();
        var count = new List<double>();
        int candidates = 0, results = 0, ftsMatches = 0;
        for (var run = 0; run < WarmUpRuns + SearchRuns; run++)
        {
            var timed = run >= WarmUpRuns;

            var watch = Stopwatch.StartNew();
            var full = await services.Search.SearchAsync(request, cancel);
            if (timed)
            {
                total.Add(watch.Elapsed.TotalMilliseconds);
            }

            results = full.Items.Count;
            if (match is null)
            {
                continue;
            }

            // The same three steps as FtsWordRetriever and SearchService, each timed on its own.
            watch.Restart();
            var found = await services.Index.FindCandidatesAsync(match, new SearchFilters().ToGalleryQuery(), services.Options.CandidateLimit, cancel);
            var ftsMs = watch.Elapsed.TotalMilliseconds;

            watch.Restart();
            var cache = new QualityCache();
            var hits = new List<RetrievedHit>();
            foreach (var candidate in found)
            {
                var words = candidate.Words.Split(Space, StringSplitOptions.RemoveEmptyEntries);
                var stems = candidate.Stems.Split(Space, StringSplitOptions.RemoveEmptyEntries);
                var score = MatchScorer.Score(parsed, words, stems, services.Options, cache);
                if (score.Score > 0)
                {
                    hits.Add(new RetrievedHit(LibraryService.ToScreenshot(candidate.Image), score.Score, score.Kind, score.FoundWords, score.QueryWords));
                }
            }

            var scoringMs = watch.Elapsed.TotalMilliseconds;

            watch.Restart();
            var groups = ResultGrouper.Group(services.Assembler.Assemble([hits]), null, SortDirection.Descending);
            var flat = ResultGrouper.Flatten(groups);
            var assemblyMs = watch.Elapsed.TotalMilliseconds;

            watch.Restart();
            ftsMatches = await CountMatchesAsync(services.Db, match, cancel);
            var countMs = watch.Elapsed.TotalMilliseconds;

            candidates = found.Count;
            if (flat.Count != results)
            {
                throw new InvalidOperationException($"The split run found {flat.Count} results, SearchAsync {results}: the bench no longer mirrors the retriever.");
            }

            if (timed)
            {
                fts.Add(ftsMs);
                scoring.Add(scoringMs);
                assembly.Add(assemblyMs);
                count.Add(countMs);
            }
        }

        return new SearchRow(query.Label, candidates, ftsMatches, results, Stats.Of(total), Stats.Of(fts), Stats.Of(scoring), Stats.Of(assembly), Stats.Of(count));
    }

    /// <summary>How many screenshots the FTS expression matches in all, without the candidate limit (what an exact count would cost).</summary>
    private static async Task<int> CountMatchesAsync(Database db, string match, CancellationToken cancel)
    {
        using var connection = db.OpenRead();
        return await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            "SELECT COUNT(*) FROM search_fts WHERE search_fts MATCH @match",
            new { match },
            cancellationToken: cancel));
    }

    /// <summary>The ids of the screenshots with the longest stored text: the most work for Detail and for marking words.</summary>
    private static async Task<IReadOnlyList<long>> LongestTextIdsAsync(Database db, CancellationToken cancel)
    {
        using var connection = db.OpenRead();
        var ids = await connection.QueryAsync<long>(new CommandDefinition(
            "SELECT image_id FROM search_text ORDER BY length(words) DESC LIMIT @limit",
            new { limit = DetailScreenshots },
            cancellationToken: cancel));
        return [.. ids];
    }

    /// <summary>
    /// The word on the most screenshots (4 letters or more) and a word on exactly one (6 letters or more, the first in
    /// ordinal order), counted from the stored words.
    /// </summary>
    private static async Task<(string Common, int CommonCount, string Rare)> PickWordsAsync(Database db, CancellationToken cancel)
    {
        using var connection = db.OpenRead();
        var texts = await connection.QueryAsync<string>(new CommandDefinition("SELECT words FROM search_text", cancellationToken: cancel));
        var documents = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var text in texts)
        {
            foreach (var word in text.Split(Space, StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal))
            {
                if (word.All(char.IsLetter))
                {
                    documents[word] = documents.GetValueOrDefault(word) + 1;
                }
            }
        }

        var common = documents.Where(p => p.Key.Length >= 4).OrderByDescending(p => p.Value).ThenBy(p => p.Key, StringComparer.Ordinal).FirstOrDefault();
        var rare = documents.Where(p => p.Key.Length >= 6 && p.Value == 1).Select(p => p.Key).Order(StringComparer.Ordinal).FirstOrDefault();
        return (common.Key ?? "settings", common.Value, rare ?? "settings");
    }

    /// <summary>
    /// One query per line, <c>label|text</c> or just the text; blank lines and lines starting with <c>#</c> are skipped.
    /// The text is kept as written, so a space at the end means the last word is finished, as in the app.
    /// </summary>
    private static List<BenchQuery> ExpandQueries(IEnumerable<string> lines, (string Common, int CommonCount, string Rare) picked, bool showText)
    {
        var queries = new List<BenchQuery>();
        foreach (var raw in lines)
        {
            var line = raw.TrimEnd('\r');
            if (line.Trim().Length == 0 || line.TrimStart().StartsWith('#'))
            {
                continue;
            }

            var bar = line.IndexOf('|', StringComparison.Ordinal);
            var label = bar < 0 ? line : line[..bar];
            var text = bar < 0 ? line : line[(bar + 1)..];

            // The picked words are finished words (a space after them), and come from OCR text, so they are hidden unless asked.
            var shown = text;
            if (text.Contains("{common}", StringComparison.Ordinal))
            {
                text = text.Replace("{common}", picked.Common + " ", StringComparison.Ordinal);
                shown = showText ? text : $"(on {picked.CommonCount} screenshots)";
            }

            if (text.Contains("{rare}", StringComparison.Ordinal))
            {
                text = text.Replace("{rare}", picked.Rare + " ", StringComparison.Ordinal);
                shown = showText ? text : "(on 1 screenshot)";
            }

            queries.Add(new BenchQuery(bar < 0 ? shown : $"{label}: {shown}", text));
        }

        return queries;
    }

    private static async Task<Stats> TimeAsync(int runs, Func<Task> work)
    {
        var times = new List<double>();
        for (var run = 0; run < runs; run++)
        {
            var watch = Stopwatch.StartNew();
            await work();
            times.Add(watch.Elapsed.TotalMilliseconds);
        }

        return Stats.Of(times, keepFirst: true);
    }

    private static async Task<Stats> TimeEachAsync<T>(IReadOnlyList<long> ids, Func<long, Task<T>> work)
    {
        var times = new List<double>();
        foreach (var id in ids)
        {
            var watch = Stopwatch.StartNew();
            await work(id);
            times.Add(watch.Elapsed.TotalMilliseconds);
        }

        return Stats.Of(times, keepFirst: true);
    }

    private static string Line(string name, Stats stats) =>
        $"| {name} | {stats.Count} | {Ms(stats.First)} | {Ms(stats.Median)} | {Ms(stats.P95)} | {Ms(stats.Max)} |";

    private static string Ms(double ms) => ms.ToString(ms < 10 ? "F2" : "F1", CultureInfo.InvariantCulture);

    private static bool TryParse(string[] args, out Options options, out string error)
    {
        string? db = null, queries = null, output = null, models = null;
        var showText = false;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--db" when i + 1 < args.Length:
                    db = args[++i];
                    break;
                case "--queries" when i + 1 < args.Length:
                    queries = args[++i];
                    break;
                case "--out" when i + 1 < args.Length:
                    output = args[++i];
                    break;
                case "--models" when i + 1 < args.Length:
                    models = args[++i];
                    break;
                case "--show-text":
                    showText = true;
                    break;
                default:
                    options = new Options(string.Empty, null, null, null, false);
                    error = $"Unknown argument '{args[i]}'.";
                    return false;
            }
        }

        options = new Options(db ?? string.Empty, queries, output, models, showText);
        error = string.Empty;
        if (db is null || !File.Exists(db))
        {
            error = "--db <file> is required: a copy of screenshots.db (with its -wal and -shm files if there are any).";
            return false;
        }

        // The app's own database lives in its package folder. The bench only ever reads a copy.
        var packages = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages");
        if (Path.GetFullPath(db).StartsWith(packages, StringComparison.OrdinalIgnoreCase))
        {
            error = "--db points into the app's package folder. Copy the database with the app closed and pass the copy.";
            return false;
        }

        if (queries is not null && !File.Exists(queries))
        {
            error = $"--queries file '{queries}' does not exist.";
            return false;
        }

        if (models is not null && !Directory.Exists(models))
        {
            error = $"--models folder '{models}' does not exist.";
            return false;
        }

        return true;
    }

    private sealed record Options(string DatabasePath, string? QueriesFile, string? OutFile, string? ModelsFolder, bool ShowText);

    private sealed record BenchQuery(string Label, string Text);

    private sealed record Stats(int Count, double First, double Median, double P95, double Max)
    {
        public static Stats Of(List<double> times, bool keepFirst = false)
        {
            if (times.Count == 0)
            {
                return new Stats(0, 0, 0, 0, 0);
            }

            var sorted = times.Order().ToList();

            // Nearest rank: the smallest time that at least 95% of the runs did not exceed.
            var p95 = sorted[Math.Max(0, (int)Math.Ceiling(sorted.Count * 0.95) - 1)];
            var median = sorted.Count % 2 == 1
                ? sorted[sorted.Count / 2]
                : (sorted[(sorted.Count / 2) - 1] + sorted[sorted.Count / 2]) / 2;
            return new Stats(times.Count, keepFirst ? times[0] : 0, median, p95, sorted[^1]);
        }
    }

    private sealed record SearchRow(string Label, int Candidates, int FtsMatches, int Results, Stats Total, Stats Fts, Stats Scoring, Stats Assembly, Stats Count)
    {
        public string ToConsole() =>
            $"{Label}: {Results} results of {Candidates} candidates ({FtsMatches} FTS matches); total median {Ms(Total.Median)} ms, p95 {Ms(Total.P95)} ms";

        public string ToMarkdown() =>
            $"| {Label.Replace("|", "\\|", StringComparison.Ordinal)} | {Candidates} | {FtsMatches} | {Results} | {Ms(Total.Median)} | {Ms(Total.P95)} | {Ms(Total.Max)} | {Ms(Fts.Median)} | {Ms(Scoring.Median)} | {Ms(Assembly.Median)} | {Ms(Count.Median)} |";
    }

    /// <summary>The Core objects the app's registrations make (<c>AddScreenshotsCore</c>), built by hand: the bench has no container.</summary>
    private sealed class Services
    {
        public required Database Db { get; init; }

        public required SearchIndexRepository Index { get; init; }

        public required StageRepository Stages { get; init; }

        public required LibraryService Library { get; init; }

        public required SearchOptions Options { get; init; }

        public required QueryParser Parser { get; init; }

        public required ResultAssembler Assembler { get; init; }

        public required SearchService Search { get; init; }

        public required ScreenshotDetailService Detail { get; init; }

        public required IReadOnlyList<IPipelineStage> PipelineStages { get; init; }

        public PaddleOcrEngine? Engine { get; init; }

        public static Services Create(IAppPaths paths, bool withEngine)
        {
            var db = new Database(paths);
            var images = new ImageRepository(db);
            var stages = new StageRepository(db);
            var ocr = new OcrRepository(db);
            var index = new SearchIndexRepository(db);
            var library = new LibraryService(images);
            var analyzer = new TextAnalyzer(new StemmerSelector([SnowballStemmer.Ukrainian(), SnowballStemmer.Russian(), SnowballStemmer.English()]));
            var options = new SearchOptions();
            var parser = new QueryParser(analyzer);
            var assembler = new ResultAssembler();
            var search = new SearchService(parser, [new FtsWordRetriever(index, options)], assembler, new FoundTextFinder(parser, index, ocr, options));

            // With --models the engine is real, so the OCR and search stages count in the queue query as in the app.
            PaddleOcrEngine? engine = null;
            if (withEngine)
            {
                var catalog = ModelCatalog.BuiltIn;
                engine = new PaddleOcrEngine(new ModelStore(paths, catalog, new HttpClient()), catalog, paths);
            }

            return new Services
            {
                Db = db,
                Index = index,
                Stages = stages,
                Library = library,
                Options = options,
                Parser = parser,
                Assembler = assembler,
                Search = search,
                Detail = new ScreenshotDetailService(library, ocr, stages, engine),
                PipelineStages =
                [
                    new MetadataStage(images),
                    new ThumbnailStage(images, paths),
                    new OcrStage(engine, ocr),
                    new SearchIndexStage(engine, ocr, index, analyzer),
                ],
                Engine = engine,
            };
        }

        /// <summary>The plans of the available stages, as <c>StageRunner</c> builds them.</summary>
        public List<StagePlan> Plans() =>
            [.. PipelineStages.Where(s => s.IsAvailable).Select(s => new StagePlan(s.Name, s.Version))];
    }

    private sealed class BenchPaths(string dataFolder, string databasePath, string modelsFolder) : IAppPaths
    {
        public string DataFolder { get; } = dataFolder;

        public string DatabasePath { get; } = databasePath;

        public string ThumbnailsFolder { get; } = Path.Combine(dataFolder, "thumbs");

        public string ModelsFolder { get; } = modelsFolder;
    }
}
