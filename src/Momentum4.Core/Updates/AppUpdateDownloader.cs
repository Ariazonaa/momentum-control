// SPDX-FileCopyrightText: 2026 Ariazonaa
// SPDX-License-Identifier: MIT

using System.Security.Cryptography;

namespace Momentum4.Core.Updates;

/// <summary>Download oder Prüfung eines Updates ist gescheitert; die laufende Version bleibt unverändert.</summary>
public sealed class AppUpdateException(string message, Exception? innerException = null) : Exception(message, innerException);

/// <summary>
/// Lädt das Setup eines Releases und gibt es nur frei, wenn Umfang und SHA-256 zur Angabe von GitHub passen. Das schützt
/// vor defekten Downloads, nicht vor einem übernommenen GitHub-Konto – die Setups sind nicht signiert.
/// </summary>
public sealed class AppUpdateDownloader(HttpClient http)
{
    private static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Lädt nach <paramref name="directory"/> und gibt den Pfad zurück. Bei Fehler oder Abbruch bleibt keine Datei liegen.</summary>
    public async Task<string> DownloadAsync(AppSetup setup, string directory, IProgress<int>? progress, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, setup.FileName);
        try
        {
            await FetchAsync(setup, path, progress, cancellationToken).ConfigureAwait(false);
            return path;
        }
        catch (Exception exception)
        {
            TryDelete(path);
            if (exception is AppUpdateException || (exception is OperationCanceledException && cancellationToken.IsCancellationRequested))
            {
                throw;
            }

            throw new AppUpdateException("Update konnte nicht geladen werden.", exception);
        }
    }

    private async Task FetchAsync(AppSetup setup, string path, IProgress<int>? progress, CancellationToken cancellationToken)
    {
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        stall.CancelAfter(StallTimeout);
        using var response = await http.GetAsync(setup.Url, HttpCompletionOption.ResponseHeadersRead, stall.Token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode || !IsGitHub(response.RequestMessage?.RequestUri))
        {
            throw new AppUpdateException($"Unerwartete Antwort beim Laden des Updates ({(int)response.StatusCode}).");
        }

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var stream = await response.Content.ReadAsStreamAsync(stall.Token).ConfigureAwait(false);
        await using var source = stream.ConfigureAwait(false);
        var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        await using var target = file.ConfigureAwait(false);
        var buffer = new byte[81920];
        long total = 0;
        var reported = -1;
        while (true)
        {
            stall.CancelAfter(StallTimeout);
            var read = await stream.ReadAsync(buffer, stall.Token).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            total += read;
            if (total > setup.Size)
            {
                throw new AppUpdateException("Update ist größer als angekündigt.");
            }

            hash.AppendData(buffer, 0, read);
            await file.WriteAsync(buffer.AsMemory(0, read), stall.Token).ConfigureAwait(false);
            var percent = (int)(total * 100 / setup.Size);
            if (percent != reported)
            {
                reported = percent;
                progress?.Report(percent);
            }
        }

        if (total != setup.Size || Convert.ToHexStringLower(hash.GetHashAndReset()) != setup.Sha256)
        {
            throw new AppUpdateException("Prüfsumme des Updates stimmt nicht.");
        }
    }

    private static bool IsGitHub(Uri? address) =>
        address is { Scheme: "https" } && (address.Host == "github.com" || address.Host.EndsWith(".githubusercontent.com", StringComparison.Ordinal));

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Bleibt liegen; der nächste Start räumt den Ordner auf.
        }
    }
}
