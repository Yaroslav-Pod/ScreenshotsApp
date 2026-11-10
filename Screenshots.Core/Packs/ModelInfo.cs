namespace Screenshots.Core.Packs;

/// <summary>One model file the app can download or import.</summary>
/// <param name="Id">Stable name used by code, never shown to the user.</param>
/// <param name="FileName">Name the file gets inside the models folder.</param>
/// <param name="Sha256">Lower-case hex SHA-256 the file must have.</param>
/// <param name="Url">Where the file is downloaded from.</param>
/// <param name="ApproximateBytes">Only used for progress when the server sends no length.</param>
/// <param name="Verified">
/// True once the URL and the hash were checked against the real file on this project.
/// False means they were taken from another source and a mismatch is still possible.
/// </param>
public sealed record ModelInfo(string Id, string FileName, string Sha256, Uri Url, long ApproximateBytes, bool Verified);
