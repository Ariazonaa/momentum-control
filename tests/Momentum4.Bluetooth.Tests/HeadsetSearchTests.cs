// SPDX-FileCopyrightText: 2026 Ariazonaa
// SPDX-License-Identifier: MIT

using Microsoft.Extensions.Logging;
using Momentum4.Bluetooth.Discovery;
using Momentum4.Core.Transport;

namespace Momentum4.Bluetooth.Tests;

public sealed class HeadsetSearchTests
{
    private readonly List<(string Name, bool AllowUncached)> _inspected = [];
    private readonly RecordingLogger _logger = new();

    [Fact]
    public async Task Renamed_headset_is_found_by_its_service()
    {
        var found = await FindAsync(new("Tastatur"), new("Wohnzimmer", Gaia: true), new("Telefon"));

        Assert.Equal(["Wohnzimmer"], Usable(found));
        Assert.Single(found); // Geräte ohne Dienst sind keine Kandidaten
    }

    [Fact]
    public async Task Devices_without_headset_name_are_never_queried_over_the_air()
    {
        await FindAsync(new("Wohnzimmer", Gaia: true), new("MOMENTUM 4"), new("Telefon"));

        Assert.Equal([("MOMENTUM 4", true), ("Wohnzimmer", false), ("Telefon", false)], _inspected);
    }

    [Theory]
    [InlineData("MOMENTUM 4")]
    [InlineData("momentum 5 Black")]
    public async Task Named_headset_wins_over_foreign_gaia_device(string name)
    {
        var found = await FindAsync(new("ACCENTUM", Gaia: true), new(name, Gaia: true));

        Assert.Equal([name], Usable(found));
        Assert.Equal([(name, true)], _inspected); // das fremde Gerät wird nicht einmal geöffnet
    }

    [Fact]
    public async Task Two_named_headsets_stay_ambiguous()
    {
        var found = await FindAsync(new("MOMENTUM 4", Gaia: true), new("MOMENTUM 5", Gaia: true));

        Assert.Equal(["MOMENTUM 4", "MOMENTUM 5"], Usable(found));
    }

    [Fact]
    public async Task Two_unnamed_gaia_devices_are_ambiguous()
    {
        var found = await FindAsync(new("Wohnzimmer", Gaia: true), new("ACCENTUM", Gaia: true));

        Assert.Equal(["Wohnzimmer", "ACCENTUM"], Usable(found));
    }

    [Fact]
    public async Task Name_without_service_is_reported_but_not_usable()
    {
        var found = await FindAsync(new("MOMENTUM 4"), new("Telefon"));

        Assert.Equal("MOMENTUM 4", Assert.Single(found).Name);
        Assert.Empty(Usable(found));
    }

    [Fact]
    public async Task Name_without_service_does_not_hide_the_renamed_headset()
    {
        var found = await FindAsync(new("MOMENTUM 4"), new("Wohnzimmer", Gaia: true));

        Assert.Equal(["Wohnzimmer"], Usable(found));
    }

    [Fact]
    public async Task Nothing_found_without_service_and_name()
    {
        Assert.Empty(await FindAsync());
        Assert.Empty(await FindAsync(new("Tastatur"), new("Telefon", Opens: false)));
    }

    [Theory]
    [InlineData("MOMENTUM 4", "MOMENTUM 5")]
    [InlineData("MOMENTUM 4", "Wohnzimmer")]
    [InlineData("Telefon", "Wohnzimmer")]
    public async Task Broken_device_does_not_stop_the_search(string broken, string headset)
    {
        var found = await FindAsync(new(broken, Failure: new InvalidOperationException("kaputt")), new(headset, Gaia: true));

        Assert.Equal([headset], Usable(found));
    }

    [Fact]
    public async Task Failure_of_the_only_named_headset_is_still_reported()
    {
        var failure = new InvalidOperationException("Bluetooth aus");

        Assert.Same(failure, await Assert.ThrowsAsync<InvalidOperationException>(() => FindAsync(new("MOMENTUM 4", Failure: failure), new("Telefon"))));
    }

    [Fact]
    public async Task Broken_unrelated_device_alone_means_nothing_found()
    {
        Assert.Empty(await FindAsync(new Fake("Telefon", Failure: new InvalidOperationException("kaputt"))));
    }

    [Theory]
    [InlineData("MOMENTUM 4")]
    [InlineData("Telefon")]
    public async Task Cancellation_ends_the_search(string name)
    {
        await Assert.ThrowsAsync<OperationCanceledException>(
            () => FindAsync(new(name, Failure: new OperationCanceledException()), new("Wohnzimmer", Gaia: true)));
    }

    [Fact]
    public async Task Names_of_other_devices_are_not_logged()
    {
        await FindAsync(new("Telefon von Erika", Failure: new InvalidOperationException("kaputt")), new("Auto von Erika", Gaia: true), new("Uhr von Erika"));

        Assert.NotEmpty(_logger.Lines);
        Assert.DoesNotContain(_logger.Lines, line => line.Contains("Erika", StringComparison.Ordinal));
    }

    private static string[] Usable(IReadOnlyList<HeadsetCandidate> candidates) => [.. candidates.Where(c => c.HasGaiaService).Select(c => c.Name)];

    private Task<IReadOnlyList<HeadsetCandidate>> FindAsync(params Fake[] devices) =>
        HeadsetSearch.FindAsync(
            [.. devices.Select((d, i) => new PairedDevice(i.ToString(System.Globalization.CultureInfo.InvariantCulture), d.Name))],
            async (paired, allowUncached) =>
            {
                await Task.Yield();
                _inspected.Add((paired.Name, allowUncached));
                var index = int.Parse(paired.Id, System.Globalization.CultureInfo.InvariantCulture);
                var device = devices[index];
                return device.Failure is { } failure ? throw failure
                    : device.Opens ? new HeadsetCandidate(new BluetoothAddress((ulong)index + 1), device.Name, true, device.Gaia)
                    : null;
            },
            _logger);

    private sealed record Fake(string Name, bool Gaia = false, bool Opens = true, Exception? Failure = null);

    private sealed class RecordingLogger : ILogger
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add(formatter(state, exception) + exception);
    }
}
