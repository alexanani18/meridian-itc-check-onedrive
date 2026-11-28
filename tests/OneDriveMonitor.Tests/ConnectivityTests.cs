using Meridian.OneDriveMonitor.Connectivity;
using Meridian.OneDriveMonitor.History;
using Meridian.OneDriveMonitor.Monitoring;
using Meridian.OneDriveMonitor.Notifications;

namespace Meridian.OneDriveMonitor.Tests;

public class ConnectivityTrackerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 22, 12, 0, 0, TimeSpan.Zero);

    // 13
    [Fact]
    public void Online_produces_no_transitions()
    {
        var t = new ConnectivityTracker();
        Assert.Equal(ConnectivityTransition.None, t.Observe(ConnectivityResult.Online, T0));
        Assert.Equal(ConnectivityTransition.None, t.Observe(ConnectivityResult.Online, T0.AddMinutes(5)));
        Assert.Equal(ConnectionState.Online, t.State);
    }

    // 14
    [Fact]
    public void A_single_offline_observation_is_only_a_suspicion_and_clears_when_the_connection_returns()
    {
        var t = new ConnectivityTracker();
        Assert.Equal(ConnectivityTransition.SuspectStarted, t.Observe(ConnectivityResult.Offline, T0));
        Assert.Equal(ConnectionState.Suspect, t.State);

        Assert.Equal(ConnectivityTransition.Cleared, t.Observe(ConnectivityResult.Online, T0.AddMinutes(5)));
        Assert.Equal(ConnectionState.Online, t.State);
    }

    [Fact]
    public void A_second_offline_observation_before_the_confirmation_window_does_not_confirm()
    {
        var t = new ConnectivityTracker();
        t.Observe(ConnectivityResult.Offline, T0);
        Assert.Equal(ConnectivityTransition.None, t.Observe(ConnectivityResult.Offline, T0.AddMinutes(1)));
        Assert.Equal(ConnectivityTransition.None, t.Observe(ConnectivityResult.Offline, T0.AddMinutes(4)));
        Assert.Equal(ConnectionState.Suspect, t.State);
    }

    // 15
    [Fact]
    public void Offline_persisting_for_about_five_minutes_is_confirmed_once()
    {
        var t = new ConnectivityTracker();
        t.Observe(ConnectivityResult.Offline, T0);

        Assert.Equal(ConnectivityTransition.Confirmed, t.Observe(ConnectivityResult.Offline, T0.AddMinutes(5)));
        Assert.Equal(ConnectionState.Offline, t.State);
        Assert.Equal(ConnectivityTransition.None, t.Observe(ConnectivityResult.Offline, T0.AddMinutes(10)));
    }

    // 16
    [Fact]
    public void Restored_connection_after_confirmation_is_reported()
    {
        var t = new ConnectivityTracker();
        t.Observe(ConnectivityResult.Offline, T0);
        t.Observe(ConnectivityResult.Offline, T0.AddMinutes(5));

        Assert.Equal(ConnectivityTransition.Restored, t.Observe(ConnectivityResult.Online, T0.AddMinutes(10)));
        Assert.Equal(ConnectionState.Online, t.State);
    }

    // 17
    [Fact]
    public void Inconclusive_results_change_nothing()
    {
        var t = new ConnectivityTracker();
        Assert.Equal(ConnectivityTransition.None, t.Observe(ConnectivityResult.Inconclusive, T0));
        Assert.Equal(ConnectionState.Unknown, t.State);

        t.Observe(ConnectivityResult.Offline, T0.AddMinutes(1));
        Assert.Equal(ConnectivityTransition.None, t.Observe(ConnectivityResult.Inconclusive, T0.AddMinutes(6)));
        Assert.Equal(ConnectionState.Suspect, t.State);                     // nici confirmat, nici anulat
        Assert.Equal(ConnectivityTransition.Cleared, t.Observe(ConnectivityResult.Online, T0.AddMinutes(11)));
    }
}

public class HttpConnectivityProbeTests
{
    private static readonly (string Url, string Expected)[] Endpoints =
    {
        ("http://one.test/a.txt", "OK-ONE"),
        ("http://two.test/b.txt", "OK-TWO"),
    };

    private static HttpResponseMessage Ok(string body) => new(System.Net.HttpStatusCode.OK) { Content = new StringContent(body) };

    private static HttpConnectivityProbe Probe(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send,
        TimeSpan? timeout = null) =>
        new(new FakeHttpHandler(send), timeout ?? TimeSpan.FromSeconds(5), Endpoints);

    [Theory]
    [InlineData(new[] { EndpointOutcome.Success, EndpointOutcome.Success }, ConnectivityResult.Online)]
    [InlineData(new[] { EndpointOutcome.Success, EndpointOutcome.NetworkFailure }, ConnectivityResult.Online)]
    [InlineData(new[] { EndpointOutcome.NetworkFailure, EndpointOutcome.NetworkFailure }, ConnectivityResult.Offline)]
    [InlineData(new[] { EndpointOutcome.NetworkFailure, EndpointOutcome.Timeout }, ConnectivityResult.Inconclusive)]
    [InlineData(new[] { EndpointOutcome.Unexpected, EndpointOutcome.NetworkFailure }, ConnectivityResult.Inconclusive)]
    [InlineData(new[] { EndpointOutcome.Timeout, EndpointOutcome.Timeout }, ConnectivityResult.Inconclusive)]
    [InlineData(new[] { EndpointOutcome.NetworkFailure }, ConnectivityResult.Inconclusive)]   // un singur punct de test nu dovedeste lipsa
    public void Outcomes_are_aggregated_conservatively(EndpointOutcome[] outcomes, ConnectivityResult expected) =>
        Assert.Equal(expected, HttpConnectivityProbe.Aggregate(outcomes));

    // 13
    [Fact]
    public async Task Working_internet_is_online()
    {
        using var probe = Probe((req, _) => Task.FromResult(Ok(req.RequestUri!.Host == "one.test" ? "OK-ONE" : "OK-TWO")));
        Assert.Equal(ConnectivityResult.Online, await probe.CheckAsync(CancellationToken.None));
    }

    [Fact]
    public async Task One_endpoint_failing_is_still_online_if_the_other_answers()
    {
        using var probe = Probe((req, _) => req.RequestUri!.Host == "one.test"
            ? throw new HttpRequestException(HttpRequestError.NameResolutionError, "dns")
            : Task.FromResult(Ok("OK-TWO")));
        Assert.Equal(ConnectivityResult.Online, await probe.CheckAsync(CancellationToken.None));
    }

    [Fact]
    public async Task All_endpoints_failing_at_network_level_is_offline()
    {
        using var probe = Probe((_, _) => throw new HttpRequestException(HttpRequestError.ConnectionError, "refuzat"));
        Assert.Equal(ConnectivityResult.Offline, await probe.CheckAsync(CancellationToken.None));
    }

    // 17
    [Fact]
    public async Task Captive_portal_redirect_or_wrong_content_is_inconclusive_not_offline()
    {
        using var redirect = Probe((_, _) => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.Found)));
        Assert.Equal(ConnectivityResult.Inconclusive, await redirect.CheckAsync(CancellationToken.None));

        using var wrongBody = Probe((_, _) => Task.FromResult(Ok("<html>Autentificare Wi-Fi</html>")));
        Assert.Equal(ConnectivityResult.Inconclusive, await wrongBody.CheckAsync(CancellationToken.None));

        using var proxyAuth = Probe((_, _) => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.ProxyAuthenticationRequired)));
        Assert.Equal(ConnectivityResult.Inconclusive, await proxyAuth.CheckAsync(CancellationToken.None));
    }

    // 18
    [Fact]
    public async Task Timeout_is_inconclusive_and_bounded()
    {
        using var probe = Probe(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return Ok("niciodata");
        }, TimeSpan.FromMilliseconds(150));

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var result = await probe.CheckAsync(CancellationToken.None);

        Assert.Equal(ConnectivityResult.Inconclusive, result);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(3));
    }

    [Fact]
    public async Task Caller_cancellation_propagates_instead_of_being_reported_as_a_result()
    {
        using var cts = new CancellationTokenSource();
        using var probe = Probe(async (_, ct) => { await Task.Delay(Timeout.Infinite, ct); return Ok("x"); });
        var task = probe.CheckAsync(cts.Token);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
    }

    [Fact]
    public async Task Requests_carry_no_personal_data_and_do_not_follow_redirects()
    {
        HttpRequestMessage? seen = null;
        using var probe = Probe((req, _) => { seen = req; return Task.FromResult(Ok("OK-ONE")); });
        await probe.CheckAsync(CancellationToken.None);

        Assert.Equal(HttpMethod.Get, seen!.Method);
        Assert.Null(seen.Headers.Authorization);
        Assert.False(seen.Headers.Contains("Cookie"));
        Assert.DoesNotContain(Environment.UserName, seen.Headers.UserAgent.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("http://", HttpConnectivityProbe.DefaultEndpoints[0].Url);
        Assert.Contains("msftconnecttest.com", HttpConnectivityProbe.DefaultEndpoints[0].Url);   // endpoint Microsoft
    }
}

public class ConnectivityMonitorTests
{
    private static ConnectivityMonitor Monitor(FakeProbe probe, FakeClock clock, ListLog log, TimeSpan? probeTimeout = null) =>
        new(probe, clock, log, TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(5), probeTimeout);

    // 19: lipsa alarmelor false
    [Fact]
    public async Task One_failed_check_followed_by_success_never_raises_a_confirmation_or_a_notification()
    {
        var clock = new FakeClock();
        var monitor = Monitor(new FakeProbe(ConnectivityResult.Offline, ConnectivityResult.Online), clock, new ListLog());
        var changes = new List<ConnectivityChange>();
        monitor.Changed += (_, c) => changes.Add(c);

        await monitor.CheckOnceAsync(CancellationToken.None);
        clock.Advance(TimeSpan.FromMinutes(5));
        await monitor.CheckOnceAsync(CancellationToken.None);

        Assert.Equal(new[] { ConnectivityTransition.SuspectStarted, ConnectivityTransition.Cleared }, changes.Select(c => c.Transition));

        using var r = new EngineRig();
        foreach (var c in changes) r.Coordinator.OnConnectivity(c);
        Assert.Empty(r.Toast.Shown);
        Assert.DoesNotContain(r.Types, t => t is HistoryEventType.ConnectionLost or HistoryEventType.ConnectionRestored);
    }

    // 15 + 16 cap la cap
    [Fact]
    public async Task Persistent_outage_notifies_once_and_restoration_resolves_it_without_a_toast()
    {
        var clock = new FakeClock();
        var monitor = Monitor(new FakeProbe(ConnectivityResult.Offline, ConnectivityResult.Offline, ConnectivityResult.Offline,
            ConnectivityResult.Online), clock, new ListLog());
        using var r = new EngineRig();
        monitor.Changed += (_, c) => r.Coordinator.OnConnectivity(c);

        await monitor.CheckOnceAsync(CancellationToken.None);            // prima observatie: fara notificare
        Assert.Empty(r.Toast.Shown);
        clock.Advance(TimeSpan.FromMinutes(5));
        await monitor.CheckOnceAsync(CancellationToken.None);            // confirmat
        var toast = Assert.Single(r.Toast.Shown);
        Assert.Equal("Meridian – Conexiune indisponibilă", toast.Title);
        Assert.Equal("Nu a fost detectată o conexiune funcțională la internet. Sincronizarea OneDrive ar putea fi temporar indisponibilă.", toast.Message);

        clock.Advance(TimeSpan.FromMinutes(5));
        await monitor.CheckOnceAsync(CancellationToken.None);            // aceeasi problema: fara duplicat
        Assert.Single(r.Toast.Shown);

        clock.Advance(TimeSpan.FromMinutes(5));
        await monitor.CheckOnceAsync(CancellationToken.None);            // restabilita
        Assert.Single(r.Toast.Shown);
        Assert.Contains(HistoryEventType.ConnectionLost, r.Types);
        Assert.Contains(HistoryEventType.ConnectionRestored, r.Types);
    }

    // 18
    [Fact]
    public async Task A_hanging_probe_times_out_as_inconclusive_without_blocking()
    {
        // Deterministic: nu se masoara timp real. Proba semnaleaza cand timeout-ul ii anuleaza jetonul; verificarea trebuie sa
        // se incheie ca neconcludenta fara ca apelantul sa anuleze ceva. Watchdog-ul larg prinde doar o blocare reala (deadlock),
        // nu performanta scheduler-ului.
        var timeoutObserved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var probe = new FakeProbe
        {
            Custom = async ct =>
            {
                using var _ = ct.Register(() => timeoutObserved.TrySetResult());
                await Task.Delay(Timeout.Infinite, ct);
                return ConnectivityResult.Online;
            },
        };
        var monitor = Monitor(probe, new FakeClock(), new ListLog(), TimeSpan.FromMilliseconds(150));
        var changes = new List<ConnectivityChange>();
        monitor.Changed += (_, c) => changes.Add(c);

        await monitor.CheckOnceAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(60));

        Assert.True(timeoutObserved.Task.IsCompletedSuccessfully, "proba trebuie sa fi fost anulata de timeout-ul propriu");
        Assert.Empty(changes);
        Assert.Equal(ConnectionState.Unknown, monitor.State);
    }

    [Fact]
    public async Task A_throwing_probe_is_inconclusive_and_logged_once_per_streak()
    {
        var log = new ListLog();
        var probe = new FakeProbe { Custom = _ => throw new InvalidOperationException("simulat") };
        var monitor = Monitor(probe, new FakeClock(), log);

        await monitor.CheckOnceAsync(CancellationToken.None);
        await monitor.CheckOnceAsync(CancellationToken.None);

        Assert.Equal(ConnectionState.Unknown, monitor.State);
        Assert.Single(log.Lines, l => l.Contains("neconcludentă"));
    }

    [Fact]
    public void Loop_waits_the_initial_delay_then_checks_every_five_minutes_and_stops_on_demand()
    {
        var clock = new FakeClock { GateLongDelays = true };
        var probe = new FakeProbe();
        var monitor = Monitor(probe, clock, new ListLog());

        monitor.Start();
        Wait.Until(() => clock.DelaysCopy().Count == 1);
        Assert.Equal(TimeSpan.FromMinutes(2), clock.DelaysCopy()[0]);
        Assert.Equal(0, probe.Calls);

        clock.ReleaseLongDelay();
        Wait.Until(() => probe.Calls == 1 && clock.DelaysCopy().Count == 2);
        Assert.Equal(TimeSpan.FromMinutes(5), clock.DelaysCopy()[1]);

        monitor.Stop();
        clock.ReleaseLongDelay();
        Thread.Sleep(100);
        Assert.Equal(1, probe.Calls);   // oprit: nu mai verifica
        monitor.Dispose();
    }

    [Fact]
    public void Stopped_monitor_can_be_started_again_and_keeps_its_state()
    {
        var clock = new FakeClock { GateLongDelays = true };
        var probe = new FakeProbe();
        var monitor = Monitor(probe, clock, new ListLog());

        monitor.Start();
        Wait.Until(() => clock.DelaysCopy().Count == 1);
        monitor.Stop();
        monitor.Start();
        Wait.Until(() => clock.DelaysCopy().Count == 2);   // o noua asteptare initiala
        clock.ReleaseLongDelay();
        Wait.Until(() => probe.Calls == 1);
        monitor.Dispose();
    }
}
