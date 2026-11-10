using System.Security.Cryptography;
using Screenshots.Core.Abstractions;

namespace Screenshots.Core.Packs;

/// <summary>
/// Puts model files into the models folder, and only after their SHA-256 matches the catalog.
/// This is the only class in the app that uses the network.
/// </summary>
/// <remarks>
/// Every install goes through a temporary file inside the models folder. It is moved to its final name only
/// when the hash is right, and deleted on every other outcome (wrong hash, error, cancel), so the models
/// folder never holds a half-written or unchecked model under a real name.
/// </remarks>
public sealed class ModelStore(IAppPaths paths, ModelCatalog catalog, HttpClient http)
{
    private const int BufferSize = 81920;

    // One install at a time: removing leftover .part files must not delete the file another install is writing.
    private readonly SemaphoreSlim _installLock = new(1, 1);

    /// <summary>
    /// Raised after a download or import has put a model file in place, so the file can be used at once.
    /// Not raised when the install fails or is cancelled. May be raised on any thread.
    /// </summary>
    public event EventHandler? ModelsChanged;

    /// <summary>Path of the installed model if the file exists and its hash matches; otherwise null.</summary>
    public string? GetVerifiedPath(string modelId)
    {
        var model = catalog.Get(modelId);
        var path = Path.Combine(paths.ModelsFolder, model.FileName);
        if (!File.Exists(path))
        {
            return null;
        }

        using var stream = File.OpenRead(path);
        return HashHex(SHA256.HashData(stream)) == model.Sha256 ? path : null;
    }

    public bool IsInstalled(string modelId) => GetVerifiedPath(modelId) is not null;

    /// <summary>Downloads a model into the models folder.</summary>
    /// <param name="progress">Fraction 0..1 of the download.</param>
    /// <exception cref="InvalidDataException">The downloaded file has a different SHA-256 than the catalog says.</exception>
    /// <exception cref="HttpRequestException">The server answered with an error or could not be reached.</exception>
    public async Task DownloadAsync(string modelId, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        var model = catalog.Get(modelId);
        await _installLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            DeleteLeftoverPartFiles();
            await DownloadCoreAsync(model, progress, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _installLock.Release();
        }

        // Reached only when the install succeeded, and after the lock is free so a subscriber may install again.
        RaiseModelsChanged();
    }

    private async Task DownloadCoreAsync(ModelInfo model, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        var temp = NewTempPath(model);
        try
        {
            string hash;
            using (var response = await http.GetAsync(model.Url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                var total = response.Content.Headers.ContentLength ?? model.ApproximateBytes;
                await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                await using var target = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer = new byte[BufferSize];
                long done = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    hasher.AppendData(buffer, 0, read);
                    await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    done += read;
                    progress?.Report(Math.Min(1, (double)done / total));
                }

                hash = HashHex(hasher.GetHashAndReset());
            }

            Install(model, temp, hash);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    /// <summary>Copies a model file the user downloaded by hand into the models folder.</summary>
    /// <remarks>The file is recognized by its hash, not by its name, and installed under the catalog's file name.</remarks>
    /// <returns>The id of the catalog model the file turned out to be.</returns>
    /// <exception cref="InvalidDataException">The file is not one of the known model files.</exception>
    public async Task<string> ImportAsync(string sourceFile, CancellationToken cancellationToken)
    {
        string modelId;
        await _installLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            DeleteLeftoverPartFiles();
            modelId = await ImportCoreAsync(sourceFile, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _installLock.Release();
        }

        RaiseModelsChanged();
        return modelId;
    }

    private async Task<string> ImportCoreAsync(string sourceFile, CancellationToken cancellationToken)
    {
        var temp = Path.Combine(paths.ModelsFolder, $"import.{Guid.NewGuid():N}.part");
        try
        {
            // Hash the copy, not the original: the original could change between the check and the install.
            string hash;
            await using (var source = new FileStream(sourceFile, FileMode.Open, FileAccess.Read, FileShare.Read))
            await using (var target = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer = new byte[BufferSize];
                int read;
                while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    hasher.AppendData(buffer, 0, read);
                    await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                }

                hash = HashHex(hasher.GetHashAndReset());
            }

            var model = catalog.FindByHash(hash)
                ?? throw new InvalidDataException("This file is not one of the known model files (its SHA-256 matches none).");
            Install(model, temp, hash);
            return model.Id;
        }
        finally
        {
            File.Delete(temp);
        }
    }

    /// <summary>
    /// Creates the models folder and removes .part files from earlier runs. A killed app never reaches the
    /// <c>finally</c> blocks that delete them. Called only while holding the install lock, so no live install owns one.
    /// </summary>
    private void DeleteLeftoverPartFiles()
    {
        Directory.CreateDirectory(paths.ModelsFolder);
        foreach (var leftover in Directory.EnumerateFiles(paths.ModelsFolder, "*.part"))
        {
            try
            {
                File.Delete(leftover);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // A leftover that cannot be deleted (opened by another program) must not block the install.
            }
        }
    }

    private void RaiseModelsChanged()
    {
        foreach (var handler in ModelsChanged?.GetInvocationList() ?? [])
        {
            try
            {
                ((EventHandler)handler)(this, EventArgs.Empty);
            }
            catch (Exception)
            {
                // The model is already installed. A subscriber's bug must not turn that into a failed install
                // or stop the other subscribers.
            }
        }
    }

    private void Install(ModelInfo model, string tempFile, string actualHash)
    {
        if (!string.Equals(actualHash, model.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"{model.FileName}: SHA-256 does not match the catalog, so the file was not installed.");
        }

        File.Move(tempFile, Path.Combine(paths.ModelsFolder, model.FileName), overwrite: true);
    }

    private string NewTempPath(ModelInfo model) => Path.Combine(paths.ModelsFolder, $"{model.FileName}.{Guid.NewGuid():N}.part");

    private static string HashHex(byte[] hash) => Convert.ToHexStringLower(hash);
}
