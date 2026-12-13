// SPDX-FileCopyrightText: 2026 Ariazonaa
// SPDX-License-Identifier: MIT

using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Headers;
using Microsoft.Win32;
using Momentum4.Core;
using Momentum4.Core.Updates;

namespace Momentum4.App;

/// <summary>
/// Installiert ein Update über das vorhandene Setup, still und ohne Fenster. Das Setup beendet die App, ersetzt die Dateien
/// und startet sie wieder (<c>/RESTARTAPP</c>, installer/Momentum4Control.iss) – auch dann, wenn es scheitert.
/// </summary>
internal static class UpdateInstaller
{
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\{A1F2C3D4-5E6F-47A8-9B0C-1D2E3F405162}_is1";

    private static string Directory => Path.Combine(AppDataLocation.DataDirectory, "updates");

    /// <summary>
    /// Nur die per Setup für diesen Benutzer installierte Kopie aktualisiert sich selbst. Portable Kopien, Entwicklungsstände
    /// und Installationen für alle Benutzer (bräuchten Adminrechte) bekommen nur den Link.
    /// </summary>
    public static bool IsSupported
    {
        get
        {
            if (AppDataLocation.IsPortable)
            {
                return false;
            }

            using var key = Registry.CurrentUser.OpenSubKey(UninstallKey);
            return key?.GetValue("InstallLocation") is string location && location.Length > 0
                && string.Equals(Normalize(location), Normalize(AppContext.BaseDirectory), StringComparison.OrdinalIgnoreCase);
        }
    }

    public static async Task<string> DownloadAsync(AppSetup setup, IProgress<int> progress, CancellationToken cancellationToken)
    {
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan }; // Stillstand begrenzt der Downloader
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Momentum4Control", UpdateChecker.CurrentVersion.ToString()));
        return await new AppUpdateDownloader(http).DownloadAsync(setup, Directory, progress, cancellationToken);
    }

    /// <summary>
    /// Startet das Setup; danach muss sich die App beenden. Autostart und Desktop-Symbol sind abgewählt, damit das Setup sie
    /// nicht nach der Auswahl der Erstinstallation wieder anlegt – vorhandene Einträge bleiben dabei stehen.
    /// </summary>
    public static void Start(string setupPath)
    {
        var start = new ProcessStartInfo(setupPath) { UseShellExecute = false };
        start.ArgumentList.Add("/VERYSILENT");
        start.ArgumentList.Add("/SUPPRESSMSGBOXES");
        start.ArgumentList.Add("/NORESTART");
        start.ArgumentList.Add("/CURRENTUSER");
        start.ArgumentList.Add("/MERGETASKS=!autostart,!desktopicon");
        start.ArgumentList.Add($"/LOG={Path.Combine(Directory, "setup.log")}");
        start.ArgumentList.Add($"/RESTARTAPP={Environment.ProcessPath}");
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Setup wurde nicht gestartet.");
    }

    /// <summary>Räumt geladene Setups weg. Direkt nach einem Update läuft das Setup noch kurz, deshalb mit Verzögerung.</summary>
    public static async Task CleanUpAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(20));
        try
        {
            if (System.IO.Directory.Exists(Directory))
            {
                foreach (var file in System.IO.Directory.GetFiles(Directory, "*.exe"))
                {
                    // Ein gerade laufender Download hält seine Datei offen und übersteht das Löschen mit einer IOException.
                    File.Delete(file);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Beim nächsten Start erneut.
        }
    }

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
}
