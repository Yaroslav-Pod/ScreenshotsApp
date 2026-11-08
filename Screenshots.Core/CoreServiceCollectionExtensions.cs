using Microsoft.Extensions.DependencyInjection;
using Screenshots.Core.Abstractions;
using Screenshots.Core.Library;
using Screenshots.Core.Pipeline;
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
        services.AddSingleton(sp => new LibraryService(sp.GetRequiredService<ImageRepository>()));

        // Stages run in the order they are registered here.
        services.AddSingleton<IPipelineStage>(sp => new MetadataStage(sp.GetRequiredService<ImageRepository>()));
        services.AddSingleton<IPipelineStage>(sp => new ThumbnailStage(
            sp.GetRequiredService<ImageRepository>(),
            sp.GetRequiredService<IAppPaths>()));
        services.AddSingleton(sp => new StageRunner(
            sp.GetServices<IPipelineStage>(),
            sp.GetRequiredService<StageRepository>()));
        services.AddSingleton(sp => new IndexingService(
            sp.GetRequiredService<StageRunner>(),
            sp.GetRequiredService<StageRepository>()));
        return services;
    }
}
