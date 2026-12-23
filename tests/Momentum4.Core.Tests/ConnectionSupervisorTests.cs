// SPDX-FileCopyrightText: 2026 Ariazonaa
// SPDX-License-Identifier: MIT

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Momentum4.Core.Services;
using Momentum4.Core.State;
using Momentum4.Core.Transport;

namespace Momentum4.Core.Tests;

public sealed class ConnectionSupervisorTests
{
    private const int TestTimeoutMs = 10_000;

    private readonly FakeTransport _transport = new() { };
    private readonly FakeTimeProvider _time = new();
    private readonly StateStore _store = new();
    private int _sessions;
    private int _waits;

    public ConnectionSupervisorTests()
    {
        _transport.SetState(TransportState.Disconnected);
        _store.StateChanged += (_, e) =>
        {
            if (e.Current.Connection == ConnectionState.WaitingRetry && e.Previous.Connection != ConnectionState.WaitingRetry)
            {
                Interlocked.Increment(ref _waits);
            }
        };
    }

    [Fact(Timeout = TestTimeoutMs)]
    public async Task Retries_with_backoff_until_connected()
    {
        _transport.ConnectFailures = 3;
        await using var supervisor = Create();

        supervisor.Start();
        await Until(() => _waits == 1, TestContext.Current.CancellationToken);
        Assert.Equal(1, _transport.ConnectCount);

        await AdvanceUntil(TimeSpan.FromSeconds(1), () => _waits == 2, TestContext.Current.CancellationToken); // 1 s
        Assert.Equal(2, _transport.ConnectCount);
        await AdvanceUntil(TimeSpan.FromSeconds(2), () => _waits == 3, TestContext.Current.CancellationToken); // 2 s
        Assert.Equal(3, _transport.ConnectCount);
        _time.Advance(TimeSpan.FromSeconds(4));
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Equal(3, _transport.ConnectCount); // 5 s noch nicht um
        await AdvanceUntil(TimeSpan.FromSeconds(1), () => _sessions == 1, TestContext.Current.CancellationToken);

        await Until(() => _store.Current.Connection == ConnectionState.Initializing, TestContext.Current.CancellationToken);
    }

    [Fact(Timeout = TestTimeoutMs)]
    public async Task Poke_ends_waiting_immediately()
    {
        _transport.ConnectFailures = 5;
        await using var supervisor = Create();
        supervisor.Start();
        await Until(() => _waits == 1, TestContext.Current.CancellationToken);
        await AdvanceUntil(TimeSpan.FromSeconds(1), () => _waits == 2, TestContext.Current.CancellationToken);

        supervisor.Poke("Test");

        await Until(() => _transport.ConnectCount == 3, TestContext.Current.CancellationToken); // ohne die 2 s abzuwarten
    }

    [Fact(Timeout = TestTimeoutMs)]
    public async Task Reconnects_after_connection_loss_starting_backoff_again()
    {
        await using var supervisor = Create(markConnected: true);
        supervisor.Start();
        await Until(() => _sessions == 1 && _store.Current.Connection == ConnectionState.Connected, TestContext.Current.CancellationToken);

        _transport.SetState(TransportState.Lost);

        await Until(() => _waits == 1, TestContext.Current.CancellationToken);
        Assert.Equal("Verbindung verloren", _store.Current.LastError);
        await AdvanceUntil(TimeSpan.FromSeconds(1), () => _sessions == 2, TestContext.Current.CancellationToken); // Backoff beginnt wieder bei 1 s
    }

    [Fact(Timeout = TestTimeoutMs)]
    public async Task Failing_session_leads_to_disconnect_and_retry()
    {
        await using var supervisor = Create(sessionThrows: true);
        supervisor.Start();

        await Until(() => _store.Current.Connection == ConnectionState.WaitingRetry, TestContext.Current.CancellationToken);
        Assert.Equal("Sitzung kaputt", _store.Current.LastError);
        Assert.Equal(TransportState.Disconnected, _transport.State);
    }

    [Fact(Timeout = TestTimeoutMs)]
    public async Task Stop_ends_in_disconnected_state()
    {
        var supervisor = Create(markConnected: true);
        supervisor.Start();
        await Until(() => _store.Current.Connection == ConnectionState.Connected, TestContext.Current.CancellationToken);

        await supervisor.StopAsync();

        Assert.Equal(ConnectionState.Disconnected, _store.Current.Connection);
        Assert.Equal(TransportState.Disconnected, _transport.State);
    }

    [Fact(Timeout = TestTimeoutMs)]
    public async Task Backoff_starts_again_when_a_failed_action_ended_the_connected_session()
    {
        _transport.ConnectFailures = 3;
        await using var supervisor = Create(markConnected: true);
        supervisor.Start();
        await FailThreeTimesAsync();
        await AdvanceUntil(TimeSpan.FromSeconds(5), () => _store.Current.Connection == ConnectionState.Connected, TestContext.Current.CancellationToken);

        // Wie ControlOperationAsync nach einer fehlgeschlagenen Aktion: erst den Zustand entwerten, dann endet die Sitzung.
        _store.Apply(new ConnectionChanged(ConnectionState.Disconnected, "Aktion fehlgeschlagen"));
        _transport.SetState(TransportState.Lost);

        await Until(() => _waits == 4, TestContext.Current.CancellationToken);
        await AdvanceUntil(TimeSpan.FromSeconds(1), () => _sessions == 2, TestContext.Current.CancellationToken); // 1 s statt 10 s
    }

    [Fact(Timeout = TestTimeoutMs)]
    public async Task Backoff_keeps_growing_while_sessions_never_get_connected()
    {
        await using var supervisor = Create(connectedSessions: 1);
        supervisor.Start();
        await Until(() => _store.Current.Connection == ConnectionState.Connected, TestContext.Current.CancellationToken);
        _transport.SetState(TransportState.Lost);
        await Until(() => _waits == 1, TestContext.Current.CancellationToken);

        // Ab hier endet jede Sitzung vor „Connected“; die erste, erfolgreiche darf nicht nachwirken.
        await AdvanceUntil(TimeSpan.FromSeconds(1), () => _sessions == 2, TestContext.Current.CancellationToken);
        _transport.SetState(TransportState.Lost);
        await Until(() => _waits == 2, TestContext.Current.CancellationToken);
        await AssertNoFurtherAttemptAsync(TimeSpan.FromSeconds(1), 2);
        await AdvanceUntil(TimeSpan.FromSeconds(1), () => _sessions == 3, TestContext.Current.CancellationToken); // 2 s
        _transport.SetState(TransportState.Lost);
        await Until(() => _waits == 3, TestContext.Current.CancellationToken);
        await AssertNoFurtherAttemptAsync(TimeSpan.FromSeconds(4), 3); // 5 s noch nicht um
    }

    [Theory(Timeout = TestTimeoutMs)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Poke_during_a_failing_attempt_retries_immediately_exactly_once(bool duringTeardown)
    {
        _transport.ConnectFailures = 10;
        var transport = new HookedTransport(_transport);
        await using var supervisor = Create(transport: transport);
        void PokeInSecondAttempt()
        {
            if (_transport.ConnectCount == 2)
            {
                // Mehrere Meldungen aus verschiedenen Threads zählen zusammen als eine.
                Parallel.For(0, 32, i => supervisor.Poke($"Test {i}"));
            }
        }

        if (duringTeardown)
        {
            transport.Disconnecting = PokeInSecondAttempt;
        }
        else
        {
            transport.Connecting = PokeInSecondAttempt;
        }

        supervisor.Start();
        await Until(() => _waits == 1, TestContext.Current.CancellationToken);
        await AdvanceUntil(TimeSpan.FromSeconds(1), () => _waits == 3, TestContext.Current.CancellationToken); // Versuch 3 ohne die 2 s

        await AssertNoFurtherAttemptAsync(TimeSpan.FromSeconds(4), 3); // danach wieder normaler Backoff (5 s)
        await AdvanceUntil(TimeSpan.FromSeconds(1), () => _transport.ConnectCount == 4, TestContext.Current.CancellationToken);
    }

    [Fact(Timeout = TestTimeoutMs)]
    public async Task Poke_during_initialization_that_fails_retries_immediately()
    {
        await using var supervisor = Create();
        supervisor.Start();
        await Until(() => _sessions == 1, TestContext.Current.CancellationToken);

        supervisor.Poke("Test");
        _transport.SetState(TransportState.Lost);

        await Until(() => _sessions == 2, TestContext.Current.CancellationToken);
        await AssertNoFurtherAttemptAsync(TimeSpan.Zero, 2);
    }

    [Fact(Timeout = TestTimeoutMs)]
    public async Task Poke_after_the_loss_of_a_connected_session_counts_for_the_next_attempt()
    {
        var transport = new HookedTransport(_transport);
        await using var supervisor = Create(markConnected: true, transport: transport);
        transport.Disconnecting = () =>
        {
            if (_transport.ConnectCount == 1)
            {
                supervisor.Poke("Headset wieder da");
            }
        };
        supervisor.Start();
        await Until(() => _store.Current.Connection == ConnectionState.Connected, TestContext.Current.CancellationToken);

        _transport.SetState(TransportState.Lost);

        await Until(() => _sessions == 2, TestContext.Current.CancellationToken); // ohne die 1 s abzuwarten
    }

    [Theory(Timeout = TestTimeoutMs)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Poke_answered_by_a_connection_has_no_later_effect(bool whileConnected)
    {
        var transport = new HookedTransport(_transport);
        await using var supervisor = Create(markConnected: true, transport: transport);
        if (!whileConnected)
        {
            transport.Connecting = () => supervisor.Poke("Test");
        }

        supervisor.Start();
        await Until(() => _store.Current.Connection == ConnectionState.Connected, TestContext.Current.CancellationToken);
        if (whileConnected)
        {
            supervisor.Poke("Test");
        }

        _transport.SetState(TransportState.Lost);

        await Until(() => _waits == 1, TestContext.Current.CancellationToken);
        await AssertNoFurtherAttemptAsync(TimeSpan.Zero, 1);
        await AdvanceUntil(TimeSpan.FromSeconds(1), () => _sessions == 2, TestContext.Current.CancellationToken);
    }

    private async Task FailThreeTimesAsync()
    {
        await Until(() => _waits == 1, TestContext.Current.CancellationToken);
        await AdvanceUntil(TimeSpan.FromSeconds(1), () => _waits == 2, TestContext.Current.CancellationToken);
        await AdvanceUntil(TimeSpan.FromSeconds(2), () => _waits == 3, TestContext.Current.CancellationToken);
    }

    private async Task AssertNoFurtherAttemptAsync(TimeSpan step, int connectCount)
    {
        _time.Advance(step);
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Equal(connectCount, _transport.ConnectCount);
    }

    private ConnectionSupervisor Create(bool markConnected = false, bool sessionThrows = false, int connectedSessions = 0, ITransport? transport = null) =>
        new(transport ?? _transport, async token =>
        {
            var session = Interlocked.Increment(ref _sessions);
            if (sessionThrows)
            {
                throw new InvalidOperationException("Sitzung kaputt");
            }

            if (markConnected || session <= connectedSessions)
            {
                _store.Apply(new ConnectionChanged(ConnectionState.Connected));
            }

            await Task.Delay(Timeout.Infinite, token);
        }, _store, NullLogger.Instance, _time);

    private async Task AdvanceUntil(TimeSpan step, Func<bool> condition, CancellationToken cancellationToken)
    {
        _time.Advance(step);
        await Until(condition, cancellationToken);
    }

    private static async Task Until(Func<bool> condition, CancellationToken cancellationToken)
    {
        for (var i = 0; i < 500 && !condition(); i++)
        {
            await Task.Delay(10, cancellationToken);
        }

        Assert.True(condition(), "Bedingung nicht erreicht.");
    }

    /// <summary>Ruft während ConnectAsync bzw. DisconnectAsync einen Haken auf, bevor der Aufruf endet.</summary>
    private sealed class HookedTransport(FakeTransport inner) : ITransport
    {
        public Action? Connecting { get; set; }

        public Action? Disconnecting { get; set; }

        public event EventHandler<TransportState>? StateChanged
        {
            add => inner.StateChanged += value;
            remove => inner.StateChanged -= value;
        }

        public event EventHandler<ReadOnlyMemory<byte>>? DataReceived
        {
            add => inner.DataReceived += value;
            remove => inner.DataReceived -= value;
        }

        public TransportState State => inner.State;

        public async Task ConnectAsync(CancellationToken cancellationToken)
        {
            try
            {
                await inner.ConnectAsync(cancellationToken);
            }
            finally
            {
                Connecting?.Invoke();
            }
        }

        public Task DisconnectAsync()
        {
            Disconnecting?.Invoke();
            return inner.DisconnectAsync();
        }

        public ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken) => inner.WriteAsync(data, cancellationToken);

        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }
}
