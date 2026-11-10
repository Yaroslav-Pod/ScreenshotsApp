namespace Screenshots.Core.Packs;

/// <summary>The model files the app knows. Tests build their own catalog with the hash of test data.</summary>
public sealed class ModelCatalog(IReadOnlyList<ModelInfo> models)
{
    public const string EslavRecognizer = "ppocrv5-rec-eslav-mobile";

    private const string BaseUrl = "https://www.modelscope.cn/models/RapidAI/RapidOCR/resolve/v3.10.0/onnx/PP-OCRv5/";

    public IReadOnlyList<ModelInfo> Models { get; } = models;

    /// <summary>
    /// The catalog of the app. The URL and SHA-256 were copied from the earlier test build and then checked on
    /// 2026-11-10 by downloading the real file: HTTP 200, 7,911,802 bytes, hash identical.
    /// </summary>
    public static ModelCatalog BuiltIn { get; } = new(
    [
        // Reads Ukrainian, Russian, Belarusian and English. Its character list is stored inside the file.
        new ModelInfo(
            EslavRecognizer,
            "eslav_PP-OCRv5_rec_mobile.onnx",
            "08705d6721849b1347d26187f15a5e362c431963a2a62bfff4feac578c489aab",
            new Uri(BaseUrl + "rec/eslav_PP-OCRv5_rec_mobile.onnx"),
            7_900_000,
            Verified: true),
    ]);

    public ModelInfo Get(string id) =>
        Models.FirstOrDefault(m => m.Id == id) ?? throw new ArgumentException($"Unknown model '{id}'.", nameof(id));

    internal ModelInfo? FindByHash(string sha256) =>
        Models.FirstOrDefault(m => string.Equals(m.Sha256, sha256, StringComparison.OrdinalIgnoreCase));
}
