using Microsoft.Extensions.DependencyInjection;
using Screenshots.Core.Library;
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
        services.AddSingleton(sp => new Database(sp.GetRequiredService<Abstractions.IAppPaths>()));
        services.AddSingleton(sp => new ImageRepository(sp.GetRequiredService<Database>()));
        services.AddSingleton(sp => new LibraryService(sp.GetRequiredService<ImageRepository>()));
        return services;
    }
}
