// SPDX-FileCopyrightText: 2026 Ariazonaa
// SPDX-License-Identifier: MIT

using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using Momentum4.Core.Updates;

namespace Momentum4.App;

/// <summary>Ergebnis einer Update-Prüfung; <paramref name="Setup"/> fehlt, wenn das Release kein prüfbares Setup hat.</summary>
public sealed record UpdateInfo(bool Available, string LatestVersion, string Url, AppSetup? Setup = null);

/// <summary>
/// Optionale Update-Prüfung gegen die GitHub-Release-API (docs privacy: standardmäßig aus, opt-in in den Einstellungen).
/// Fragt nur das neueste Release ab und vergleicht die Version; laden und installieren übernimmt <see cref="UpdateInstaller"/>.
/// </summary>
public static class UpdateChecker
{
    private const string LatestReleaseApi = "https://api.github.com/repos/Ariazonaa/momentum-control/releases/latest";

    /// <summary>Aktuelle Programmversion (Major.Minor.Build).</summary>
    public static Version CurrentVersion
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0);
            return new Version(v.Major, v.Minor, v.Build);
        }
    }

    /// <summary>
    /// Fragt das neueste GitHub-Release ab. Gibt <c>null</c> zurück, wenn nichts erreichbar/kein Release vorhanden ist.
    /// <see cref="UpdateInfo.Available"/> ist <c>true</c>, wenn die veröffentlichte Version neuer ist als die laufende.
    /// </summary>
    public static async Task<UpdateInfo?> CheckAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(8), MaxResponseContentBufferSize = 1024 * 1024 };
            http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Momentum4Control", CurrentVersion.ToString()));
            http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

            using var response = await http.GetAsync(LatestReleaseApi, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                // 404: es gibt noch kein Release – dann ist die laufende Version aktuell.
                return response.StatusCode == System.Net.HttpStatusCode.NotFound ? new UpdateInfo(false, string.Empty, string.Empty) : null;
            }

            return AppRelease.Parse(await response.Content.ReadAsStringAsync(cancellationToken)) is { } release
                ? new UpdateInfo(release.Version > CurrentVersion, release.Version.ToString(3), release.PageUrl, release.Setup)
                : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return null;
        }
    }
}
