// SPDX-FileCopyrightText: 2026 Ariazonaa
// SPDX-License-Identifier: MIT

using System.Text.Json;
using System.Text.RegularExpressions;

namespace Momentum4.Core.Updates;

/// <summary>Setup eines Releases mit allem, was zum Prüfen des Downloads nötig ist.</summary>
public sealed record AppSetup(string Url, string FileName, long Size, string Sha256);

/// <summary>
/// Veröffentlichte Version der App. <see cref="Setup"/> ist <c>null</c>, wenn das Release kein prüfbares Setup hat; dann
/// bleibt nur der Link auf <see cref="PageUrl"/>.
/// </summary>
public sealed partial record AppRelease(Version Version, string PageUrl, AppSetup? Setup)
{
    private const string Releases = "https://github.com/Ariazonaa/momentum-control/releases";
    private const long MaximumSetupSize = 300L * 1024 * 1024;

    /// <summary>
    /// Liest die Antwort der GitHub-Release-API; <c>null</c> bei unbrauchbarem Inhalt. Adressen entstehen aus Repo, Tag und
    /// erwartetem Dateinamen – die in der Antwort genannten werden nie verwendet.
    /// </summary>
    public static AppRelease? Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Text(root, "tag_name") is not { } tag || !TagPattern().IsMatch(tag) || !Version.TryParse(tag.AsSpan(1), out var version))
            {
                return null;
            }

            return new AppRelease(version, $"{Releases}/tag/{tag}", FindSetup(root, tag));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static AppSetup? FindSetup(JsonElement root, string tag)
    {
        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var fileName = $"Momentum4Control-Setup-{tag[1..]}.exe";
        foreach (var asset in assets.EnumerateArray())
        {
            if (asset.ValueKind == JsonValueKind.Object
                && Text(asset, "name") == fileName
                && asset.TryGetProperty("size", out var sizeValue) && sizeValue.ValueKind == JsonValueKind.Number
                && sizeValue.TryGetInt64(out var size) && size is > 0 and <= MaximumSetupSize
                && Text(asset, "digest") is { } digest && DigestPattern().IsMatch(digest))
            {
                return new AppSetup($"{Releases}/download/{tag}/{fileName}", fileName, size, digest["sha256:".Length..]);
            }
        }

        return null;
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    [GeneratedRegex(@"\Av[0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5}\z", RegexOptions.CultureInvariant)]
    private static partial Regex TagPattern();

    [GeneratedRegex(@"\Asha256:[0-9a-f]{64}\z", RegexOptions.CultureInvariant)]
    private static partial Regex DigestPattern();
}
