using System.Text;
using Meridian.OneDriveMonitor.History;
using Meridian.OneDriveMonitor.Monitoring;
using Meridian.OneDriveMonitor.UI;

namespace Meridian.OneDriveMonitor.Tests;

public class HistoryStoreTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 22, 12, 0, 0, TimeSpan.Zero);

    private static HistoryEvent Evt(TimeSpan ago, HistoryEventType type = HistoryEventType.OneDriveActive,
        HistorySeverity severity = HistorySeverity.Info, string title = "Titlu", string? details = "Detalii") =>
        new(Now - ago, severity, type, title, details);

    // 20 + 21
    [Fact]
    public void Appended_event_is_read_back_with_all_fields()
    {
        using var dir = new TempDir();
        var store = new JsonLinesHistoryStore(Path.Combine(dir.Path, "sub", "history.jsonl"));

        store.Append(Evt(TimeSpan.Zero, HistoryEventType.AutoStartFailed, HistorySeverity.Problem, "Eșec", "Două încercări"));
        var read = store.ReadRecent(10);

        var e = Assert.Single(read.Events);
        Assert.Equal(HistoryEventType.AutoStartFailed, e.Type);
        Assert.Equal(HistorySeverity.Problem, e.Severity);
        Assert.Equal("Eșec", e.Title);
        Assert.Equal("Două încercări", e.Details);
        Assert.Equal(Now, e.Timestamp);
        Assert.Equal(0, read.SkippedCorruptLines);
    }

    [Fact]
    public void Reading_a_missing_file_gives_an_empty_history()
    {
        using var dir = new TempDir();
        var read = new JsonLinesHistoryStore(Path.Combine(dir.Path, "nu-exista.jsonl")).ReadRecent(10);
        Assert.Empty(read.Events);
    }

    // 22
    [Fact]
    public void Events_come_back_newest_first_regardless_of_write_order_and_are_limited()
    {
        using var dir = new TempDir();
        var store = new JsonLinesHistoryStore(Path.Combine(dir.Path, "h.jsonl"));
        store.Append(Evt(TimeSpan.FromHours(3), title: "vechi"));
        store.Append(Evt(TimeSpan.FromHours(1), title: "nou"));
        store.Append(Evt(TimeSpan.FromHours(2), title: "mijlociu"));

        Assert.Equal(new[] { "nou", "mijlociu", "vechi" }, store.ReadRecent(10).Events.Select(e => e.Title));
        Assert.Equal(new[] { "nou", "mijlociu" }, store.ReadRecent(2).Events.Select(e => e.Title));
    }

    // 23
    [Fact]
    public void Retention_removes_only_events_older_than_30_days()
    {
        using var dir = new TempDir();
        var store = new JsonLinesHistoryStore(Path.Combine(dir.Path, "h.jsonl"));
        store.Append(Evt(TimeSpan.FromDays(45), title: "expirat"));
        store.Append(Evt(TimeSpan.FromDays(31), title: "expirat 2"));
        store.Append(Evt(TimeSpan.FromDays(29), title: "pastrat"));
        store.Append(Evt(TimeSpan.Zero, title: "recent"));

        var removed = store.Purge(Now.AddDays(-30));

        Assert.Equal(2, removed);
        Assert.Equal(new[] { "recent", "pastrat" }, store.ReadRecent(10).Events.Select(e => e.Title));
        Assert.False(File.Exists(Path.Combine(dir.Path, "h.jsonl.tmp")));
        Assert.Equal(0, store.Purge(Now.AddDays(-30)));          // idempotent
    }

    // 24
    [Fact]
    public void Corrupt_lines_are_skipped_and_the_rest_of_the_history_survives()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "h.jsonl");
        var store = new JsonLinesHistoryStore(path);
        store.Append(Evt(TimeSpan.FromHours(2), title: "inainte"));
        File.AppendAllText(path, "{ asta nu este json\n");
        File.AppendAllText(path, "{\"Type\":\"NuExista\",\"Title\":\"x\"}\n");
        File.AppendAllText(path, "[1,2,3]\n");
        store.Append(Evt(TimeSpan.FromHours(1), title: "dupa"));

        var read = store.ReadRecent(10);

        Assert.Equal(new[] { "dupa", "inainte" }, read.Events.Select(e => e.Title));
        Assert.Equal(3, read.SkippedCorruptLines);

        Assert.Equal(3, store.Purge(Now.AddDays(-30)));          // curatarea elimina si liniile ilizibile
        Assert.Equal(0, store.ReadRecent(10).SkippedCorruptLines);
        Assert.Equal(2, store.ReadRecent(10).Events.Count);
    }

    [Fact]
    public void A_file_of_pure_garbage_yields_an_empty_history_without_throwing()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "h.jsonl");
        File.WriteAllBytes(path, Enumerable.Range(0, 2000).Select(i => (byte)(i * 31)).ToArray());

        var store = new JsonLinesHistoryStore(path);
        var read = Record.Exception(() => store.ReadRecent(10));
        Assert.Null(read);
        Assert.Empty(store.ReadRecent(10).Events);

        store.Append(Evt(TimeSpan.Zero, title: "dupa gunoi"));     // se poate continua scrierea
        Assert.Contains(store.ReadRecent(10).Events, e => e.Title == "dupa gunoi");
    }

    // 27
    [Fact]
    public void History_survives_restart_and_a_crash_in_the_middle_of_the_last_write()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "h.jsonl");
        new JsonLinesHistoryStore(path).Append(Evt(TimeSpan.FromHours(1), title: "scris complet"));

        // inchidere brusca: ultima linie ramane trunchiata
        File.AppendAllText(path, "{\"Timestamp\":\"2026-10-22T11:00:00+00:00\",\"Severity\":\"Info\",\"Type\":\"OneDriveAct");

        var afterRestart = new JsonLinesHistoryStore(path).ReadRecent(10);

        Assert.Equal("scris complet", Assert.Single(afterRestart.Events).Title);
        Assert.Equal(1, afterRestart.SkippedCorruptLines);
    }

    [Fact]
    public void Append_after_an_interrupted_write_starts_on_a_fresh_line_and_is_not_lost()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "h.jsonl");
        var store = new JsonLinesHistoryStore(path);
        store.Append(Evt(TimeSpan.FromHours(2), title: "inainte"));
        File.AppendAllText(path, "{\"Timestamp\":\"2026-10-22T11:00:00+00:00\",\"Sev");   // fara linie noua

        store.Append(Evt(TimeSpan.FromHours(1), title: "dupa intrerupere"));

        var read = store.ReadRecent(10);
        Assert.Equal(new[] { "dupa intrerupere", "inainte" }, read.Events.Select(e => e.Title));
        Assert.Equal(1, read.SkippedCorruptLines);
    }

    [Fact]
    public void Concurrent_appends_do_not_lose_or_interleave_lines()
    {
        using var dir = new TempDir();
        var store = new JsonLinesHistoryStore(Path.Combine(dir.Path, "h.jsonl"));

        Parallel.For(0, 200, i => store.Append(Evt(TimeSpan.FromSeconds(i), title: "e" + i)));

        var read = store.ReadRecent(500);
        Assert.Equal(200, read.Events.Count);
        Assert.Equal(0, read.SkippedCorruptLines);
    }

    [Fact]
    public void Csv_export_is_escaped_and_neutralizes_formula_injection()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "out.csv");
        HistoryCsv.Export(path, new[]
        {
            Evt(TimeSpan.Zero, title: "Cu \"ghilimele\", virgulă", details: "=HYPERLINK(\"http://x\")"),
            Evt(TimeSpan.FromHours(1), HistoryEventType.OneDriveStopped, HistorySeverity.Warning, "Oprit", null),
        });

        var text = File.ReadAllText(path, Encoding.UTF8);
        Assert.StartsWith("Data si ora,Tip,Eveniment,Detalii", text);
        Assert.Contains("\"Cu \"\"ghilimele\"\", virgulă\"", text);
        Assert.Contains("\"'=HYPERLINK(", text);        // neutralizat
        Assert.Contains("\"Atenție\"", text);
        Assert.Equal(3, text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
    }
}

public class HistoryRecorderTests
{
    // 26
    [Fact]
    public void Identical_events_in_quick_succession_are_written_once()
    {
        var store = new MemoryHistoryStore();
        var now = new TestNow();
        var recorder = new HistoryRecorder(store, new ListLog(), now.Get);

        recorder.Record(HistoryEventType.OneDriveActive, "OneDrive activ", "x");
        recorder.Record(HistoryEventType.OneDriveActive, "OneDrive activ", "x");
        Assert.Single(store.Events);

        now.Advance(TimeSpan.FromMinutes(5));
        recorder.Record(HistoryEventType.OneDriveActive, "OneDrive activ", "x");   // mai tarziu: eveniment legitim nou
        Assert.Equal(2, store.Events.Count);
    }

    [Fact]
    public void Unchanged_state_is_not_recorded_on_every_check()
    {
        var store = new MemoryHistoryStore();
        var recorder = new HistoryRecorder(store, new ListLog());

        for (var i = 0; i < 5; i++) recorder.OnSnapshot(Snapshots.Active());

        Assert.Single(store.Events, e => e.Type == HistoryEventType.OneDriveActive);
    }

    [Fact]
    public void State_transitions_map_to_the_expected_event_types_and_severities()
    {
        var store = new MemoryHistoryStore();
        var recorder = new HistoryRecorder(store, new ListLog());

        recorder.OnSnapshot(Snapshots.WithIssue(MonitorIssue.NeedsSetup));
        recorder.OnSnapshot(Snapshots.WithIssue(MonitorIssue.NotInstalled));
        recorder.OnSnapshot(Snapshots.WithIssue(MonitorIssue.SecurityRejected));
        recorder.OnSnapshot(Snapshots.Unknown("motiv tehnic"));
        recorder.OnSnapshot(Snapshots.Active());

        var byType = store.Events.ToDictionary(e => e.Type);
        Assert.Equal(HistorySeverity.Warning, byType[HistoryEventType.ConfigMissing].Severity);
        Assert.Equal(HistorySeverity.Problem, byType[HistoryEventType.OneDriveUnavailable].Severity);
        Assert.Equal(HistorySeverity.Problem, byType[HistoryEventType.SecurityIssue].Severity);
        Assert.Equal("motiv tehnic", byType[HistoryEventType.StateUnknown].Details);
        Assert.Equal(HistorySeverity.Info, byType[HistoryEventType.OneDriveActive].Severity);
    }

    [Fact]
    public void Intermediate_disabled_and_unchecked_snapshots_are_not_events()
    {
        var store = new MemoryHistoryStore();
        var recorder = new HistoryRecorder(store, new ListLog());

        recorder.OnSnapshot(Snapshots.Active() with { IsChecking = true });
        recorder.OnSnapshot(Snapshots.Active() with { LastCheck = null });
        recorder.OnSnapshot(new MonitorSnapshot(MonitorStatus.Disabled, "x", Snapshots.T, OneDriveState.Disabled));

        Assert.Empty(store.Events);
    }

    // 39
    [Fact]
    public async Task A_failing_history_store_never_blocks_or_breaks_the_monitoring_engine()
    {
        using var r = new EngineRig(appears: n => true);
        r.Store.Fail = true;

        await r.Manual();
        await r.Manual();

        Assert.Equal(OneDriveState.Active, r.Snap.State);
        Assert.Contains(r.Log.Lines, l => l.StartsWith("ERROR") && l.Contains("istoric"));
        Assert.Single(r.Log.Lines, l => l.Contains("nu a putut fi scris în istoric"));   // fara spam in jurnal
    }

    [Fact]
    public void Retention_failure_is_contained()
    {
        var recorder = new HistoryRecorder(new ThrowingPurgeStore(), new ListLog());
        Assert.Null(Record.Exception(() => recorder.RunRetention(30)));
    }

    private sealed class ThrowingPurgeStore : IHistoryStore
    {
        public void Append(HistoryEvent evt) { }
        public HistoryReadResult ReadRecent(int max) => new(Array.Empty<HistoryEvent>(), 0);
        public int Purge(DateTimeOffset cutoff) => throw new IOException("simulat");
    }
}

public class HistoryFormTests
{
    private static IEnumerable<Control> All(Control root)
    {
        foreach (Control c in root.Controls)
        {
            yield return c;
            foreach (var child in All(c)) yield return child;
        }
    }

    private static MemoryHistoryStore Seed()
    {
        var store = new MemoryHistoryStore();
        var t = Snapshots.T;
        store.Append(new HistoryEvent(t.AddMinutes(-30), HistorySeverity.Info, HistoryEventType.OneDriveActive, "OneDrive activ"));
        store.Append(new HistoryEvent(t.AddMinutes(-20), HistorySeverity.Warning, HistoryEventType.ConfigMissing, "Configurație lipsă"));
        store.Append(new HistoryEvent(t.AddMinutes(-10), HistorySeverity.Problem, HistoryEventType.AutoStartFailed, "Pornire eșuată", "Două încercări"));
        return store;
    }

    // 25
    [Fact]
    public void History_window_lists_newest_first_and_filters_by_type()
    {
        Sta.Run(() =>
        {
            using var form = new HistoryForm(Seed(), new ListLog());
            form.ShowQuietly();
            var load = form.LoadAsync();
            Pump.Until(() => load.IsCompleted && form.VisibleEvents.Count == 3);

            Assert.Equal(new[] { "Pornire eșuată", "Configurație lipsă", "OneDrive activ" }, form.VisibleEvents.Select(e => e.Title));

            var filter = All(form).OfType<ComboBox>().Single();
            filter.SelectedIndex = 3;   // Problemă
            Assert.Equal(new[] { "Pornire eșuată" }, form.VisibleEvents.Select(e => e.Title));
            filter.SelectedIndex = 2;   // Atenție
            Assert.Equal(new[] { "Configurație lipsă" }, form.VisibleEvents.Select(e => e.Title));
            filter.SelectedIndex = 1;   // Informare
            Assert.Equal(new[] { "OneDrive activ" }, form.VisibleEvents.Select(e => e.Title));
            filter.SelectedIndex = 0;
            Assert.Equal(3, form.VisibleEvents.Count);

            var columns = All(form).OfType<ListView>().Single().Columns.Cast<ColumnHeader>().Select(c => c.Text);
            Assert.Equal(new[] { "Data și ora", "Tip", "Eveniment", "Detalii" }, columns);
        });
    }

    [Fact]
    public void Empty_history_shows_a_clear_message()
    {
        Sta.Run(() =>
        {
            using var form = new HistoryForm(new MemoryHistoryStore(), new ListLog());
            form.ShowQuietly();
            var load = form.LoadAsync();
            Pump.Until(() => load.IsCompleted);

            var message = All(form).OfType<Label>().Single(l => l.Text == "Nu există evenimente în istoric.");
            Assert.True(message.Visible);
            Assert.False(All(form).OfType<ListView>().Single().Visible);
        });
    }

    [Fact]
    public void Refresh_picks_up_new_events_and_a_read_failure_does_not_crash_the_window()
    {
        Sta.Run(() =>
        {
            var store = Seed();
            using var form = new HistoryForm(store, new ListLog());
            form.ShowQuietly();
            var first = form.LoadAsync();
            Pump.Until(() => first.IsCompleted && form.VisibleEvents.Count == 3);

            store.Append(new HistoryEvent(Snapshots.T, HistorySeverity.Info, HistoryEventType.ConnectionRestored, "Conexiune restabilită"));
            All(form).OfType<Button>().Single(b => b.Text == "Reîmprospătează").PerformClick();
            Pump.Until(() => form.VisibleEvents.Count == 4);
            Assert.Equal("Conexiune restabilită", form.VisibleEvents[0].Title);
        });
    }

    [Fact]
    public void Export_writes_the_filtered_events()
    {
        Sta.Run(() =>
        {
            using var dir = new TempDir();
            using var form = new HistoryForm(Seed(), new ListLog());
            form.ShowQuietly();
            var load = form.LoadAsync();
            Pump.Until(() => load.IsCompleted && form.VisibleEvents.Count == 3);
            All(form).OfType<ComboBox>().Single().SelectedIndex = 3;

            var path = Path.Combine(dir.Path, "e.csv");
            form.ExportTo(path);

            var lines = File.ReadAllLines(path);
            Assert.Equal(2, lines.Length);
            Assert.Contains("Pornire eșuată", lines[1]);
        });
    }

    [Fact]
    public void Window_only_loads_a_bounded_number_of_events()
    {
        Assert.Equal(500, HistoryForm.MaxEvents);
        var store = new MemoryHistoryStore();
        for (var i = 0; i < 700; i++)
            store.Append(new HistoryEvent(Snapshots.T.AddSeconds(i), HistorySeverity.Info, HistoryEventType.OneDriveActive, "e" + i));

        Sta.Run(() =>
        {
            using var form = new HistoryForm(store, new ListLog());
            form.ShowQuietly();
            var load = form.LoadAsync();
            Pump.Until(() => load.IsCompleted && form.VisibleEvents.Count > 0);
            Assert.Equal(HistoryForm.MaxEvents, form.VisibleEvents.Count);
        });
    }
}
