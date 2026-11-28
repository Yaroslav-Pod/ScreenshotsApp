using Microsoft.Extensions.DependencyInjection;
using Screenshots.Core.Abstractions;
using Screenshots.Core.Library;
using Screenshots.Core.Packs;
using Screenshots.Core.Pipeline;
using Screenshots.Core.Search;
using Screenshots.Core.Search.Stemming;
using Screenshots.Core.Stages;
using Screenshots.Core.Storage;

namespace Screenshots.Core;

public static class CoreServiceCollectionExtensions
{
    /// <summary>
    /// Registers Core's services. The caller must also register an <c>IAppPaths</c>.
    /// </summary>
    /// <remarks>
    /// The container can only call public constructors, and these classes take internal types,
    /// so each is registered with a factory that calls the constructor from inside Core.
    /// </remarks>
    public static IServiceCollection AddScreenshotsCore(this IServiceCollection services)
    {
        services.AddSingleton(sp => new Database(sp.GetRequiredService<IAppPaths>()));
        services.AddSingleton(sp => new ImageRepository(sp.GetRequiredService<Database>()));
        services.AddSingleton(sp => new StageRepository(sp.GetRequiredService<Database>()));
        services.AddSingleton(sp => new OcrRepository(sp.GetRequiredService<Database>()));
        services.AddSingleton(sp => new SearchIndexRepository(sp.GetRequiredService<Database>()));
        services.AddSingleton(sp => new LibraryService(sp.GetRequiredService<ImageRepository>()));

        // A new language's word forms: one more IStemmer line here (the selector takes every registered stemmer).
        services.AddSingleton<IStemmer>(_ => SnowballStemmer.Ukrainian());
        services.AddSingleton<IStemmer>(_ => SnowballStemmer.Russian());
        services.AddSingleton<IStemmer>(_ => SnowballStemmer.English());
        services.AddSingleton(sp => new StemmerSelector(sp.GetServices<IStemmer>()));
        services.AddSingleton(sp => new TextAnalyzer(sp.GetRequiredService<StemmerSelector>()));
        services.AddSingleton(new SearchOptions());
        services.AddSingleton(sp => new QueryParser(sp.GetRequiredService<TextAnalyzer>()));
        services.AddSingleton(new ResultAssembler());

        // A new way to find screenshots: one more IRetriever line here (the search service asks every available retriever).
        services.AddSingleton<IRetriever>(sp => new FtsWordRetriever(
            sp.GetRequiredService<SearchIndexRepository>(),
            sp.GetRequiredService<SearchOptions>()));
        services.AddSingleton(sp => new FoundTextFinder(
            sp.GetRequiredService<QueryParser>(),
            sp.GetRequiredService<SearchIndexRepository>(),
            sp.GetRequiredService<OcrRepository>(),
            sp.GetRequiredService<SearchOptions>()));
        services.AddSingleton(sp => new SearchService(
            sp.GetRequiredService<QueryParser>(),
            sp.GetServices<IRetriever>(),
            sp.GetRequiredService<ResultAssembler>(),
            sp.GetRequiredService<FoundTextFinder>()));

        // GetService, not GetRequiredService, for the engine: see the OCR stage below.
        services.AddSingleton(sp => new ScreenshotDetailService(
            sp.GetRequiredService<LibraryService>(),
            sp.GetRequiredService<OcrRepository>(),
            sp.GetRequiredService<StageRepository>(),
            sp.GetService<IOcrEngine>()));

        // Stages run in the order they are registered here.
        services.AddSingleton<IPipelineStage>(sp => new MetadataStage(sp.GetRequiredService<ImageRepository>()));
        services.AddSingleton<IPipelineStage>(sp => new ThumbnailStage(
            sp.GetRequiredService<ImageRepository>(),
            sp.GetRequiredService<IAppPaths>()));

        // The engine comes from the app (Core has no OCR package). Without one the stage is unavailable.
        // GetService, not GetRequiredService: it returns null instead of throwing, and it does not matter
        // whether the engine was registered before or after AddScreenshotsCore.
        services.AddSingleton<IPipelineStage>(sp => new OcrStage(
            sp.GetService<IOcrEngine>(),
            sp.GetRequiredService<OcrRepository>()));

        // SearchIndexStage must stay after OcrStage: it indexes the lines OCR just stored.
        services.AddSingleton<IPipelineStage>(sp => new SearchIndexStage(
            sp.GetService<IOcrEngine>(),
            sp.GetRequiredService<OcrRepository>(),
            sp.GetRequiredService<SearchIndexRepository>(),
            sp.GetRequiredService<TextAnalyzer>()));
        services.AddSingleton(sp => new StageRunner(
            sp.GetServices<IPipelineStage>(),
            sp.GetRequiredService<StageRepository>()));
        services.AddSingleton(sp => new IndexingService(
            sp.GetRequiredService<StageRunner>(),
            sp.GetRequiredService<StageRepository>()));

        services.AddSingleton(sp => new FolderWatcher(
            sp.GetRequiredService<LibraryService>(),
            sp.GetRequiredService<IndexingService>(),
            FolderWatcherOptions.Default));

        services.AddSingleton(ModelCatalog.BuiltIn);
        services.AddSingleton(sp => new ModelStore(
            sp.GetRequiredService<IAppPaths>(),
            sp.GetRequiredService<ModelCatalog>(),
            CreateModelHttpClient()));
        return services;
    }

    /// <summary>
    /// The client <see cref="ModelStore"/> downloads with. The handler is only replaced by tests.
    /// </summary>
    /// <remarks>
    /// <see cref="HttpClient"/> sends no User-Agent by default, and the model host answers 403 to a request
    /// without one. The header names the app honestly; it does not imitate a browser.
    /// </remarks>
    internal static HttpClient CreateModelHttpClient(HttpMessageHandler? handler = null)
    {
        var client = handler is null ? new HttpClient() : new HttpClient(handler);
        client.Timeout = TimeSpan.FromMinutes(10);
        client.DefaultRequestHeaders.UserAgent.ParseAdd("ScreenshotsApp/1.0");
        return client;
    }
}
