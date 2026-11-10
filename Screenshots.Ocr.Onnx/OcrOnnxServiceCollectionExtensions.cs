using Microsoft.Extensions.DependencyInjection;
using Screenshots.Core.Abstractions;
using Screenshots.Core.Packs;

namespace Screenshots.Ocr.Onnx;

public static class OcrOnnxServiceCollectionExtensions
{
    /// <summary>
    /// Registers PaddleOCR as the app's <see cref="IOcrEngine"/>. The caller also registers what
    /// <c>AddScreenshotsCore()</c> registers (<see cref="ModelStore"/>, <see cref="ModelCatalog"/>) and an <see cref="IAppPaths"/>.
    /// </summary>
    public static IServiceCollection AddPaddleOcr(this IServiceCollection services) =>
        services.AddSingleton<IOcrEngine>(sp => new PaddleOcrEngine(
            sp.GetRequiredService<ModelStore>(),
            sp.GetRequiredService<ModelCatalog>(),
            sp.GetRequiredService<IAppPaths>()));
}
