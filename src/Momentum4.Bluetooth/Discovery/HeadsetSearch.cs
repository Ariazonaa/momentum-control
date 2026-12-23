// SPDX-FileCopyrightText: 2026 Ariazonaa
// SPDX-License-Identifier: MIT

using System.Runtime.ExceptionServices;
using Microsoft.Extensions.Logging;
using Momentum4.Core.Transport;
using Momentum4.Protocol;

namespace Momentum4.Bluetooth.Discovery;

/// <summary>Ein bei Windows gekoppeltes Gerät, noch ungeprüft.</summary>
public sealed record PairedDevice(string Id, string Name);

/// <summary>
/// Entscheidet, welche gekoppelten Geräte als Headset infrage kommen (ohne WinRT, damit testbar). Geräte mit passendem
/// Namen haben Vorrang. Nur wenn darunter keines mit GAIA-Dienst ist, zählt der Dienst allein: Das Headset lässt sich
/// umbenennen. Der Vorrang verhindert, dass ein fremdes GAIA-Gerät neben einem MOMENTUM als zweites Headset gilt.
/// </summary>
public static class HeadsetSearch
{
    public static bool HasHeadsetName(string name) =>
        name.Contains(ProtocolConstants.DeviceNameMarker, StringComparison.OrdinalIgnoreCase)
        || name.Contains("MOMENTUM 5", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// <paramref name="inspect"/> öffnet ein Gerät und prüft den GAIA-Dienst (<c>null</c>: lässt sich nicht öffnen). Der
    /// zweite Parameter erlaubt eine SDP-Abfrage über Funk; ohne passenden Namen ist er immer <c>false</c>.
    /// Namen von Geräten ohne passenden Namen kommen nicht ins Log (Diagnose-Export).
    /// </summary>
    public static async Task<IReadOnlyList<HeadsetCandidate>> FindAsync(
        IReadOnlyList<PairedDevice> paired, Func<PairedDevice, bool, Task<HeadsetCandidate?>> inspect, ILogger logger)
    {
        var candidates = new List<HeadsetCandidate>();
        Exception? failure = null;
        foreach (var device in paired.Where(d => HasHeadsetName(d.Name)))
        {
            try
            {
                if (await inspect(device, true) is not { } candidate)
                {
                    logger.LogWarning("Gerät '{Name}' ist gekoppelt, lässt sich aber nicht öffnen.", device.Name);
                    continue;
                }

                logger.LogInformation(
                    "Kandidat '{Name}' {Address}: Windows-Verbindung {Connected}, GAIA-Dienst {HasGaia}.",
                    candidate.Name, candidate.Address, candidate.IsConnected ? "ja" : "nein", candidate.HasGaiaService ? "ja" : "nein");
                candidates.Add(candidate);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning("Gerät '{Name}' lässt sich nicht prüfen: {Reason}", device.Name, BluetoothErrors.Describe(ex));
                failure ??= ex;
            }
        }

        if (candidates.Any(c => c.HasGaiaService))
        {
            return candidates;
        }

        foreach (var device in paired.Where(d => !HasHeadsetName(d.Name)))
        {
            try
            {
                if (await inspect(device, false) is { HasGaiaService: true } candidate)
                {
                    logger.LogInformation(
                        "Kandidat ohne MOMENTUM-Namen {Address} (umbenannt?): Windows-Verbindung {Connected}, GAIA-Dienst ja.",
                        candidate.Address, candidate.IsConnected ? "ja" : "nein");
                    candidates.Add(candidate);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogInformation("Ein gekoppeltes Gerät ohne MOMENTUM-Namen lässt sich nicht prüfen: {Reason}", BluetoothErrors.Describe(ex));
            }
        }

        // Kein Ersatz gefunden: Der Grund (z. B. Bluetooth aus) hilft mehr als „kein Headset gekoppelt“.
        if (failure is not null && !candidates.Any(c => c.HasGaiaService))
        {
            ExceptionDispatchInfo.Throw(failure);
        }

        return candidates;
    }
}
