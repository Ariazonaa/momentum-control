// SPDX-FileCopyrightText: 2026 Ariazonaa
// SPDX-License-Identifier: MIT

using Microsoft.Extensions.Time.Testing;
using Momentum4.Core.Services;
using Momentum4.Core.State;
using Momentum4.Core.Zones;

namespace Momentum4.Core.Tests;

/// <summary>
/// Automatik der Sound Zones unter Windows: einmal beim Betreten anwenden, sonst nichts schreiben – nicht während
/// eines Sound Checks oder einer EQ-Aktion und nicht, wenn sich EQ oder Gerät während der Standortabfrage geändert haben
/// (wie die Linux-GUI, gui.py <c>apply_zone</c>).
/// </summary>
public sealed class ZoneAutomationTests
{
    private const string Address = "AA:BB:CC:DD:EE:FF";

    private static async Task<(SharedHeadsetFixture Fixture, Momentum4Service Service, ZoneData Data)> StartAsync()
    {
        var fixture = new SharedHeadsetFixture { Model = "M4AEBT", Firmware = [0, 3, 0, 38, 0, 3] };
        var service = await fixture.StartWindowsAsync();
        var eq = service.Store.Current.Equalizer!;
        var gains = eq.Bands.Select((_, band) => band == 0 ? 3.0m : 0m).ToArray();
        var preset = new ZonePreset("Office", "M4AEBT", [.. eq.Bands.Select(b => b.FrequencyHz!.Value)], gains);
        return (fixture, service, new ZoneData(true, [new SoundZone("Office", Address, 50, 8, 200, preset)]));
    }

    private static ZoneAutomation Automation(ZoneData data, Func<CancellationToken, Task<LocationFix>> sample, Func<bool>? interactive = null)
    {
        var automation = new ZoneAutomation(sample, interactive ?? (() => false));
        automation.Configure(data, reset: true);
        return automation;
    }

    private static Func<CancellationToken, Task<LocationFix>> At(double latitude, double longitude, Action? during = null) => _ =>
    {
        during?.Invoke();
        return Task.FromResult(new LocationFix(latitude, longitude, 10, DateTimeOffset.Now));
    };

    [Fact(Timeout = 15000)]
    public async Task Applies_the_zone_preset_once_on_entry()
    {
        var (fixture, service, data) = await StartAsync();
        await using var _ = service;
        var automation = Automation(data, At(50, 8));

        var first = await automation.TickAsync(service, Address, TestContext.Current.CancellationToken);
        var writes = fixture.Writes.Count;
        var second = await automation.TickAsync(service, Address, TestContext.Current.CancellationToken);

        Assert.Equal(ZoneOutcome.Applied, first.Outcome);
        Assert.Equal(3.0m, service.Store.Current.Equalizer!.Bands[0].GainDb);
        Assert.Equal(ZoneOutcome.NoEntry, second.Outcome);
        Assert.Equal(writes, fixture.Writes.Count);
    }

    [Fact(Timeout = 15000)]
    public async Task Skips_and_consumes_the_entry_while_eq_is_interactive()
    {
        var (fixture, service, data) = await StartAsync();
        await using var _ = service;
        var writes = fixture.Writes.Count;
        var interactive = true;
        var automation = Automation(data, At(50, 8), () => interactive);

        var skipped = await automation.TickAsync(service, Address, TestContext.Current.CancellationToken);
        interactive = false;
        var later = await automation.TickAsync(service, Address, TestContext.Current.CancellationToken);

        Assert.Equal(ZoneOutcome.SkippedInteractive, skipped.Outcome);
        Assert.Equal(ZoneOutcome.NoEntry, later.Outcome);
        Assert.Equal(writes, fixture.Writes.Count);
    }

    [Fact(Timeout = 15000)]
    public async Task Skips_when_the_eq_changed_while_locating()
    {
        var (fixture, service, data) = await StartAsync();
        await using var _ = service;
        var writes = fixture.Writes.Count;
        var eq = service.Store.Current.Equalizer!;
        var changed = eq with { Bands = [.. eq.Bands.Select(b => b with { GainDb = 1.0m })] };
        var automation = Automation(data, At(50, 8, () => service.Store.Apply(new EqualizerChanged(changed))));

        var result = await automation.TickAsync(service, Address, TestContext.Current.CancellationToken);

        Assert.Equal(ZoneOutcome.SkippedChanged, result.Outcome);
        Assert.Equal(writes, fixture.Writes.Count);
    }

    [Fact(Timeout = 15000)]
    public async Task Does_nothing_when_disabled_or_outside()
    {
        var (fixture, service, data) = await StartAsync();
        await using var _ = service;
        var writes = fixture.Writes.Count;
        var located = 0;
        var automation = Automation(data with { Enabled = false }, _ =>
        {
            located++;
            return Task.FromResult(new LocationFix(10, 10, 10, DateTimeOffset.Now));
        });

        var disabled = await automation.TickAsync(service, Address, TestContext.Current.CancellationToken);
        automation.Configure(data, reset: true);
        var outside = await automation.TickAsync(service, Address, TestContext.Current.CancellationToken);

        Assert.Equal(ZoneOutcome.Idle, disabled.Outcome);
        Assert.Equal(1, located);
        Assert.Equal(ZoneOutcome.NoEntry, outside.Outcome);
        Assert.Equal(writes, fixture.Writes.Count);
    }

    [Theory(Timeout = 15000)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Discards_the_sample_when_automation_or_zone_is_gone_meanwhile(bool disable)
    {
        var (fixture, service, data) = await StartAsync();
        await using var _ = service;
        var writes = fixture.Writes.Count;
        var changed = disable ? data with { Enabled = false } : data with { Zones = [] };
        Action? during = null;
        var automation = Automation(data, At(50, 8, () => during?.Invoke()));
        during = () => automation.Configure(changed, reset: true);

        var stale = await automation.TickAsync(service, Address, TestContext.Current.CancellationToken);
        var writesAfterStale = fixture.Writes.Count;

        // Ohne erneuten Reset: Nur wenn das verworfene Betreten nicht im Tracker steht, zählt das nächste wieder.
        during = null;
        automation.Configure(data, reset: false);
        var next = await automation.TickAsync(service, Address, TestContext.Current.CancellationToken);

        Assert.Equal(ZoneOutcome.Idle, stale.Outcome);
        Assert.Null(stale.Zone);
        Assert.Equal(writes, writesAfterStale);
        Assert.Equal(ZoneOutcome.Applied, next.Outcome);
    }

    [Fact(Timeout = 15000)]
    public async Task Uses_the_zone_as_changed_while_locating()
    {
        var (_, service, data) = await StartAsync();
        await using var _ = service;
        var zone = data.Zones[0];
        var gains = zone.Preset.GainsDb.Select((_, band) => band == 0 ? -2.0m : 0m).ToArray();
        ZoneAutomation automation = null!;
        automation = Automation(data, At(50, 8, () =>
            automation.Configure(data with { Zones = [zone with { Preset = zone.Preset with { GainsDb = gains } }] }, reset: true)));

        var result = await automation.TickAsync(service, Address, TestContext.Current.CancellationToken);

        Assert.Equal(ZoneOutcome.Applied, result.Outcome);
        Assert.Equal(-2.0m, service.Store.Current.Equalizer!.Bands[0].GainDb);
    }

    [Fact(Timeout = 15000)]
    public async Task Adding_an_unrelated_zone_while_locating_does_not_lose_the_entry()
    {
        var (_, service, data) = await StartAsync();
        await using var _ = service;
        var other = data.Zones[0] with { Name = "Elsewhere", Latitude = 10, Longitude = 10 };
        ZoneAutomation automation = null!;
        automation = Automation(data, At(50, 8, () => automation.Configure(data with { Zones = [.. data.Zones, other] }, reset: false)));

        var first = await automation.TickAsync(service, Address, TestContext.Current.CancellationToken);
        var second = await automation.TickAsync(service, Address, TestContext.Current.CancellationToken);

        Assert.Equal(ZoneOutcome.Applied, first.Outcome);
        Assert.Equal("Office", first.Zone!.Name);
        Assert.Equal(ZoneOutcome.NoEntry, second.Outcome);
    }

    [Fact(Timeout = 15000)]
    public async Task Does_not_report_a_location_failure_after_being_disabled()
    {
        var (_, service, data) = await StartAsync();
        await using var _ = service;
        ZoneAutomation automation = null!;
        automation = Automation(data, _ =>
        {
            automation.Configure(data with { Enabled = false }, reset: true);
            throw new InvalidOperationException("no location");
        });

        var result = await automation.TickAsync(service, Address, TestContext.Current.CancellationToken);

        Assert.Equal(ZoneOutcome.Idle, result.Outcome);
    }

    [Fact(Timeout = 15000)]
    public async Task Service_budget_timeout_is_a_failure_and_not_a_cancellation()
    {
        var (fixture, service, data) = await StartAsync();
        await using var _ = service;
        var automation = Automation(data, At(50, 8));
        fixture.OnRequest = _ =>
        {
            // Schon das Lesen vor dem ersten Schreiben verbraucht das 30-s-Budget des Service.
            fixture.OnRequest = null;
            fixture.Time!.Advance(Momentum4Service.ControlOperationTimeout);
        };

        await Assert.ThrowsAsync<TimeoutException>(() => automation.TickAsync(service, Address, TestContext.Current.CancellationToken));
    }

    [Fact(Timeout = 15000)]
    public async Task Own_cancellation_stays_a_cancellation()
    {
        var (_, service, data) = await StartAsync();
        await using var _ = service;
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var automation = Automation(data, async ct =>
        {
            await stopping.CancelAsync();
            ct.ThrowIfCancellationRequested();
            throw new InvalidOperationException();
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => automation.TickAsync(service, Address, stopping.Token));
    }
}
