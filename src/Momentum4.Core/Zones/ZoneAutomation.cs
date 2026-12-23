// SPDX-FileCopyrightText: 2026 Ariazonaa
// SPDX-License-Identifier: MIT

using Momentum4.Core.Services;
using Momentum4.Core.State;

namespace Momentum4.Core.Zones;

public enum ZoneOutcome
{
    /// <summary>Automatik aus, keine Zonen oder kein verbundenes Headset mit gelesenem EQ – kein Standort gelesen.</summary>
    Idle,

    /// <summary>Standort gelesen, aber kein neues, sicheres Betreten.</summary>
    NoEntry,

    /// <summary>Zone betreten, EQ-Kurve geschrieben und bestätigt.</summary>
    Applied,

    /// <summary>Zone betreten, aber Sound Check oder eine EQ-Aktion lief – Betreten verbraucht, nichts geschrieben.</summary>
    SkippedInteractive,

    /// <summary>Zone betreten, aber Verbindung, Gerät oder EQ haben sich während der Standortabfrage geändert.</summary>
    SkippedChanged,
}

public sealed record ZoneTickResult(ZoneOutcome Outcome, SoundZone? Zone = null);

/// <summary>
/// Ein Durchlauf der Sound-Zones-Automatik (Windows), mit den Schutzregeln der Linux-GUI: Ein Betreten wird genau
/// einmal verbraucht; geschrieben wird nur, wenn währenddessen kein Sound Check und keine EQ-Aktion läuft und sich
/// Verbindung, Gerät und EQ seit dem Start der Standortabfrage nicht geändert haben. Den Klangmodus wechselt sie nie.
/// Die Standortabfrage kann lange dauern, darum gilt danach immer die dann aktuelle Konfiguration.
/// </summary>
public sealed class ZoneAutomation(Func<CancellationToken, Task<LocationFix>> sample, Func<bool> eqInteractive)
{
    private readonly ZoneTracker _tracker = new();
    private readonly Lock _lock = new();
    private ZoneData _data = new(false, []);

    /// <summary>Die gerade gültige Konfiguration.</summary>
    public ZoneData Data
    {
        get
        {
            lock (_lock)
            {
                return _data;
            }
        }
    }

    /// <summary>
    /// Neue Konfiguration übernehmen, auch während eines laufenden Durchlaufs. Mit <paramref name="reset"/> zählt das
    /// nächste sichere Innensein wieder als Betreten.
    /// </summary>
    public void Configure(ZoneData data, bool reset)
    {
        lock (_lock)
        {
            _data = data;
            if (reset)
            {
                _tracker.Reset();
            }
        }
    }

    /// <summary>
    /// Ein Durchlauf. <see cref="OperationCanceledException"/> kommt nur, wenn <paramref name="cancellationToken"/> selbst
    /// abgebrochen wurde; ein internes Zeitlimit (z. B. des Service) ist ein Fehlschlag wie jeder andere.
    /// </summary>
    /// <exception cref="TimeoutException">Standortabfrage oder Headset-Befehl hat ihr eigenes Zeitlimit überschritten.</exception>
    public async Task<ZoneTickResult> TickAsync(Momentum4Service service, string deviceAddress, CancellationToken cancellationToken)
    {
        try
        {
            return await TickCoreAsync(service, deviceAddress, cancellationToken);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("Zeitlimit überschritten.", ex);
        }
    }

    private static bool IsActive(ZoneData data) => data.Enabled && data.Zones.Count > 0;

    private async Task<ZoneTickResult> TickCoreAsync(Momentum4Service service, string deviceAddress, CancellationToken cancellationToken)
    {
        var before = service.Store.Current;
        if (!IsActive(Data)
            || before is not { Connection: ConnectionState.Connected, Device: { } device, Equalizer: { } eq }
            || eq.Bands.Any(band => band.FrequencyHz is null))
        {
            return new ZoneTickResult(ZoneOutcome.Idle);
        }

        LocationFix fix;
        try
        {
            fix = await sample(cancellationToken);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested && !IsActive(Data))
        {
            return new ZoneTickResult(ZoneOutcome.Idle); // inzwischen ausgeschaltet: der Standortfehler interessiert niemanden mehr
        }

        SoundZone? zone;
        lock (_lock)
        {
            // Konfiguration und Tracker im selben Lock wie Configure: Ein veraltetes Betreten kann ein Reset nicht überleben.
            if (!IsActive(_data))
            {
                return new ZoneTickResult(ZoneOutcome.Idle);
            }

            zone = _tracker.Update(fix, _data.Zones, deviceAddress, device.ModelId, [.. eq.Bands.Select(band => band.FrequencyHz!.Value)], DateTimeOffset.Now);
        }

        if (zone is null)
        {
            return new ZoneTickResult(ZoneOutcome.NoEntry);
        }

        if (eqInteractive())
        {
            return new ZoneTickResult(ZoneOutcome.SkippedInteractive, zone);
        }

        var after = service.Store.Current;
        if (after.Connection != ConnectionState.Connected || after.Device != before.Device || !Equals(after.Equalizer, before.Equalizer))
        {
            return new ZoneTickResult(ZoneOutcome.SkippedChanged, zone);
        }

        // Ab hier läuft die Änderung: Ein Abbruch mitten im Schreiben ließe eine halbe Kurve zurück und beendete die Sitzung.
        await service.SetEqGainsAsync(zone.Preset.GainsDb, cancellationToken);
        return new ZoneTickResult(ZoneOutcome.Applied, zone);
    }
}
