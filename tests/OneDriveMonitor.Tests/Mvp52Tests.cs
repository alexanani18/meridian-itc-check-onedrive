using System.Diagnostics;
using Meridian.OneDriveMonitor.Notifications;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Meridian.OneDriveMonitor.App;
using Meridian.OneDriveMonitor.History;
using Meridian.OneDriveMonitor.Migration;
using Meridian.OneDriveMonitor.Monitoring;
using Meridian.OneDriveMonitor.Startup;
using Meridian.OneDriveMonitor.UI;

namespace Meridian.OneDriveMonitor.Tests;

// MVP 5.2 – ciclul de viata al ferestrei Istoric si protectia intre versiunea anterioara si Meridian.

[CollectionDefinition("UiStress", DisableParallelization = true)]
public class UiStressCollection { }

// ---------------------------------------------------------------- HistoryForm

public class HistoryFormLifecycleTests
{
    private static IEnumerable<Control> All(Control root)
    {
        foreach (Control c in root.Controls)
        {
            yield return c;
            foreach (var child in All(c)) yield return child;
        }
    }

    private static HistoryEvent Evt(string title, int minutes = 0, HistorySeverity severity = HistorySeverity.Info) =>
        new(Snapshots.T.AddMinutes(minutes), severity, HistoryEventType.OneDriveActive, title);

    /// <summary>Magazin controlabil: fiecare citire asteapta o poarta, numara citirile si intoarce date dependente de numarul citirii.</summary>
    private sealed class GatedStore : IHistoryStore
    {
        private readonly List<ManualResetEventSlim> _gates = new();
        public int Reads;
        public int MaxConcurrent;
        private int _active;
        public bool Gated = true;
        public Func<int, HistoryReadResult> Result { get; set; } = n => new(new[] { Evt("citirea " + n, n) }, 0);

        public void Append(HistoryEvent evt) { }
        public int Purge(DateTimeOffset cutoff) => 0;

        public HistoryReadResult ReadRecent(int max)
        {
            var n = Interlocked.Increment(ref Reads);
            var now = Interlocked.Increment(ref _active);
            lock (this) MaxConcurrent = Math.Max(MaxConcurrent, now);
            ManualResetEventSlim? gate = null;
            if (Gated)
            {
                gate = new ManualResetEventSlim(false);
                lock (_gates) _gates.Add(gate);
                if (!Gated) gate.Set();                      // ReleaseAll a rulat intre verificare si inregistrare: nu asteptam degeaba
                gate.Wait(TimeSpan.FromSeconds(5));
            }

            Interlocked.Decrement(ref _active);
            return Result(n);
        }

        public void ReleaseAll()
        {
            Gated = false;
            lock (_gates) foreach (var g in _gates) g.Set();
        }

        public void WaitForReads(int count) => Pump.Until(() => Volatile.Read(ref Reads) >= count);
    }

    private sealed class FailingStore : IHistoryStore
    {
        public void Append(HistoryEvent evt) { }
        public int Purge(DateTimeOffset cutoff) => 0;
        public HistoryReadResult ReadRecent(int max) => throw new IOException("disc indisponibil (simulat)");
    }

    private static Label Status(HistoryForm f) => All(f).OfType<Panel>().SelectMany(p => p.Controls.OfType<Label>()).Single(l => l.AutoSize && l.Parent!.Dock == DockStyle.Bottom);
    private static Button Refresh(HistoryForm f) => All(f).OfType<Button>().Single(b => b.Text == "Reîmprospătează");
    private static ComboBox Filter(HistoryForm f) => All(f).OfType<ComboBox>().Single();

    // Deschidere, inchidere imediata, redeschidere
    [Fact]
    public void Opening_and_closing_immediately_does_not_throw_and_a_later_load_is_a_no_op()
    {
        Sta.Run(() =>
        {
            var store = new GatedStore { Gated = false };
            var form = new HistoryForm(store, new ListLog());
            form.ShowQuietly();
            form.Dispose();                       // fara nicio pompare: Shown nu a rulat

            var task = form.LoadAsync();
            Assert.True(task.IsCompleted);
            Assert.Equal(0, store.Reads);
            Application.DoEvents();               // evenimentele ramase in coada nu mai ating fereastra distrusa

            using var again = new HistoryForm(store, new ListLog());
            again.ShowQuietly();
            var load = again.LoadAsync();
            Pump.Until(() => load.IsCompleted && again.VisibleEvents.Count == 1);
        });
    }

    // Inchidere in timpul unei operatii asincrone
    [Fact]
    public void Closing_during_an_in_flight_load_completes_the_task_and_never_updates_the_closed_window()
    {
        Sta.Run(() =>
        {
            var store = new GatedStore();
            var log = new ListLog();
            var form = new HistoryForm(store, log);
            form.ShowQuietly();
            var load = form.LoadAsync();
            store.WaitForReads(1);

            form.Dispose();
            store.ReleaseAll();

            Assert.True(load.Wait(5000), "task-ul de incarcare trebuie sa se termine dupa inchidere");
            Assert.Null(load.Exception);
            Assert.Empty(form.VisibleEvents);                       // rezultatul tardiv nu a fost aplicat
            Assert.DoesNotContain(log.Lines, l => l.StartsWith("ERROR"));
            Application.DoEvents();
        });
    }

    // Reimprospatare in timpul incarcarii: nicio citire paralela, o singura reluare, rezultatul cel mai nou ramane
    [Fact]
    public void Refreshing_during_a_load_coalesces_into_one_serial_reload_and_the_newest_result_wins()
    {
        Sta.Run(() =>
        {
            var store = new GatedStore();
            using var form = new HistoryForm(store, new ListLog());
            form.ShowQuietly();
            var first = form.LoadAsync();
            store.WaitForReads(1);

            var second = form.LoadAsync();
            var third = form.LoadAsync();
            Assert.Same(first, second);                              // cererile suprapuse nu pornesc operatii paralele
            Assert.Same(first, third);

            store.ReleaseAll();
            Pump.Until(() => first.IsCompleted);

            Assert.Equal(2, store.Reads);                           // citirea initiala + o singura reluare
            Assert.Equal(1, store.MaxConcurrent);                   // niciodata doua citiri simultane
            Assert.Equal(new[] { "citirea 2" }, form.VisibleEvents.Select(e => e.Title));
        });
    }

    // Rezultate sosite in ordine inversa: prima citire (lenta) nu poate suprascrie a doua
    [Fact]
    public void A_slow_older_read_cannot_overwrite_a_newer_one()
    {
        Sta.Run(() =>
        {
            var store = new GatedStore { Result = n => new(new[] { Evt(n == 1 ? "vechi" : "nou", n) }, 0) };
            using var form = new HistoryForm(store, new ListLog());
            form.ShowQuietly();
            var load = form.LoadAsync();
            store.WaitForReads(1);
            _ = form.LoadAsync();
            store.ReleaseAll();
            Pump.Until(() => load.IsCompleted);

            Assert.Equal("nou", form.VisibleEvents.Single().Title);
        });
    }

    // Filtrare in timpul incarcarii + schimbare rapida a filtrelor
    [Fact]
    public void Filtering_during_a_load_and_rapid_filter_changes_are_safe()
    {
        Sta.Run(() =>
        {
            var store = new GatedStore
            {
                Result = _ => new(new[] { Evt("i", 1), Evt("a", 2, HistorySeverity.Warning), Evt("p", 3, HistorySeverity.Problem) }, 0),
            };
            using var form = new HistoryForm(store, new ListLog());
            form.ShowQuietly();
            var load = form.LoadAsync();
            store.WaitForReads(1);

            var filter = Filter(form);
            filter.SelectedIndex = 3;                                // in timpul incarcarii: lista este inca goala
            Assert.Empty(form.VisibleEvents);

            store.ReleaseAll();
            Pump.Until(() => load.IsCompleted);
            Assert.Equal(new[] { "p" }, form.VisibleEvents.Select(e => e.Title));   // filtrul ales in timpul incarcarii se aplica rezultatului

            for (var i = 0; i < 200; i++) filter.SelectedIndex = i % 4;       // ultimul indice: 199 % 4 = 3 (Problemă)
            Assert.Equal(new[] { "p" }, form.VisibleEvents.Select(e => e.Title));
        });
    }

    // Reimprospatari succesive
    [Fact]
    public void Many_successive_refreshes_end_with_the_latest_data_and_an_enabled_button()
    {
        Sta.Run(() =>
        {
            var store = new GatedStore { Gated = false };
            using var form = new HistoryForm(store, new ListLog());
            form.ShowQuietly();
            var load = form.LoadAsync();
            Pump.Until(() => load.IsCompleted);

            for (var i = 0; i < 25; i++)
            {
                var t = form.LoadAsync();
                Pump.Until(() => t.IsCompleted);
            }

            Assert.True(Refresh(form).Enabled);
            Assert.Equal("citirea " + store.Reads, form.VisibleEvents.Single().Title);
        });
    }

    // Istoric gol / sute de evenimente / date invalide / eroare de citire
    [Fact]
    public void Empty_hundreds_invalid_and_failing_histories_are_presented_without_crashing()
    {
        Sta.Run(() =>
        {
            // gol
            using (var empty = new HistoryForm(new GatedStore { Gated = false, Result = _ => new(Array.Empty<HistoryEvent>(), 0) }, new ListLog()))
            {
                empty.ShowQuietly();
                var t = empty.LoadAsync();
                Pump.Until(() => t.IsCompleted);
                Assert.Contains("Istoric gol", Status(empty).Text);
            }

            // sute de evenimente (plafonate la MaxEvents)
            var many = Enumerable.Range(0, 800).Select(i => Evt("e" + i, i)).ToList();
            using (var big = new HistoryForm(new GatedStore { Gated = false, Result = _ => new(many.Take(HistoryForm.MaxEvents).ToList(), 0) }, new ListLog()))
            {
                big.ShowQuietly();
                var t = big.LoadAsync();
                Pump.Until(() => t.IsCompleted);
                Assert.Equal(HistoryForm.MaxEvents, big.VisibleEvents.Count);
            }

            // date invalide: liniile ilizibile sunt omise si semnalate
            using (var dir = new TempDir())
            {
                var file = Path.Combine(dir.Path, "history.jsonl");
                var good = JsonSerializer.Serialize(new { Timestamp = Snapshots.T, Severity = "Info", Type = "OneDriveActive", Title = "bun" });
                File.WriteAllText(file, good + "\n{{ stricat\n" + good + "\nnu-i-json\n");
                using var bad = new HistoryForm(new JsonLinesHistoryStore(file), new ListLog());
                bad.ShowQuietly();
                var t = bad.LoadAsync();
                Pump.Until(() => t.IsCompleted);
                Assert.Equal(2, bad.VisibleEvents.Count);
                Assert.Contains("2 intrări ilizibile omise", Status(bad).Text);
            }

            // eroare de citire: mesaj clar, jurnal, buton reactivat
            var log = new ListLog();
            using (var failing = new HistoryForm(new FailingStore(), log))
            {
                failing.ShowQuietly();
                var t = failing.LoadAsync();
                Pump.Until(() => t.IsCompleted);
                Assert.Equal("Istoricul nu a putut fi citit.", Status(failing).Text);
                Assert.True(Refresh(failing).Enabled);
                Assert.Contains(log.Lines, l => l.StartsWith("ERROR") && l.Contains("Istoricul nu a putut fi citit"));
            }
        });
    }

    // Continuare executata in afara contextului UI (ipoteza crash-ului): fereastra se actualizeaza tot pe thread-ul UI
    [Fact]
    public void A_continuation_without_a_synchronization_context_is_marshalled_back_to_the_ui_thread()
    {
        Sta.Run(() =>
        {
            var uiThread = Environment.CurrentManagedThreadId;
            var store = new GatedStore { Gated = false };
            using var form = new HistoryForm(store, new ListLog());
            form.ShowQuietly();
            var offenders = new List<int>();
            var status = Status(form);
            status.TextChanged += (_, _) => { if (Environment.CurrentManagedThreadId != uiThread) lock (offenders) offenders.Add(Environment.CurrentManagedThreadId); };

            SynchronizationContext.SetSynchronizationContext(null);   // simuleaza pierderea contextului UI de catre continuare
            var load = form.LoadAsync();
            Pump.Until(() => load.IsCompleted);

            Assert.Empty(offenders);
            Assert.Equal(1, form.VisibleEvents.Count);
            Assert.Contains("1 din 1", status.Text);
        });
    }

    // LoadAsync apelat de pe alt thread este readus pe thread-ul UI
    [Fact]
    public void LoadAsync_called_from_a_background_thread_runs_on_the_ui_thread()
    {
        Sta.Run(() =>
        {
            var store = new GatedStore { Gated = false };
            using var form = new HistoryForm(store, new ListLog());
            form.ShowQuietly();
            Pump.Until(() => form.IsHandleCreated);

            var bg = Task.Run(() => form.LoadAsync());
            Pump.Until(() => bg.IsCompleted && form.VisibleEvents.Count == 1);
        });
    }

    // Fara exceptii neobservate
    [Fact]
    public void No_unobserved_task_exceptions_come_from_the_history_window()
    {
        var seen = new List<string>();
        void Handler(object? s, UnobservedTaskExceptionEventArgs e)
        {
            var text = e.Exception.ToString();
            if (text.Contains("HistoryForm")) lock (seen) seen.Add(text);
        }

        TaskScheduler.UnobservedTaskException += Handler;
        try
        {
            Sta.Run(() =>
            {
                for (var i = 0; i < 30; i++)
                {
                    var store = new GatedStore { Gated = i % 2 == 0 };
                    var form = new HistoryForm(i % 3 == 0 ? new FailingStore() : store, new ListLog());
                    form.ShowQuietly();
                    var t = form.LoadAsync();
                    _ = form.LoadAsync();
                    if (i % 2 == 0) form.Dispose();
                    store.ReleaseAll();
                    if (i % 2 != 0) { Pump.Until(() => t.IsCompleted); form.Dispose(); }
                    Application.DoEvents();
                }
            });

            for (var i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
            lock (seen) Assert.Empty(seen);
        }
        finally { TaskScheduler.UnobservedTaskException -= Handler; }
    }

    // Anularea: sursa de anulare este eliberata o singura data (Dispose repetat nu arunca)
    [Fact]
    public void Disposing_twice_is_safe()
    {
        Sta.Run(() =>
        {
            var form = new HistoryForm(new GatedStore { Gated = false }, new ListLog());
            form.ShowQuietly();
            form.Dispose();
            Assert.Null(Record.Exception(form.Dispose));
        });
    }
}

// ---------------------------------------------------------------- Stres HistoryForm (100 de cicluri, handle-uri, memorie)

[Collection("UiStress")]
public class HistoryFormStressTests
{
    [DllImport("user32.dll")]
    private static extern uint GetGuiResources(IntPtr hProcess, uint uiFlags);

    private static (int Handles, uint Gdi, uint User, long Memory) Snapshot()
    {
        for (var i = 0; i < 3; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
        using var p = Process.GetCurrentProcess();
        return (p.HandleCount, GetGuiResources(p.Handle, 0), GetGuiResources(p.Handle, 1), GC.GetTotalMemory(true));
    }

    private static IEnumerable<Control> AllControls(Control root)
    {
        foreach (Control c in root.Controls)
        {
            yield return c;
            foreach (var child in AllControls(c)) yield return child;
        }
    }

    private sealed class SlowStore : IHistoryStore
    {
        public int Reads;
        public void Append(HistoryEvent evt) { }
        public int Purge(DateTimeOffset cutoff) => 0;
        public HistoryReadResult ReadRecent(int max)
        {
            var n = Interlocked.Increment(ref Reads);
            if (n % 3 == 0) Thread.Sleep(2);
            return new HistoryReadResult(Enumerable.Range(0, 120).Select(i =>
                new HistoryEvent(Snapshots.T.AddSeconds(i), (HistorySeverity)(i % 3), HistoryEventType.OneDriveActive, "e" + i)).ToList(), 0);
        }
    }

    [Fact]
    public void One_hundred_open_load_filter_refresh_close_cycles_leak_nothing_and_never_throw()
    {
        const int Cycles = 100;
        var seen = new List<string>();
        void Handler(object? s, UnobservedTaskExceptionEventArgs e) { lock (seen) seen.Add(e.Exception.ToString()); }
        TaskScheduler.UnobservedTaskException += Handler;

        var completedCycles = 0;
        var tasks = new List<Task>();
        // Incalzire: prima fereastra dintr-un proces rece initializeaza WinForms (clase de fereastra, fonturi, thread-uri), ~100 de
        // handle-uri o singura data (masurat: 447 -> ~560 dupa primul ciclu, apoi constant pana la 300 de cicluri). Baza se ia dupa ea,
        // altfel testul masoara pornirea la rece, nu o scurgere, si pica doar cand ruleaza singur.
        Sta.Run(() =>
        {
            for (var w = 0; w < 3; w++)
            {
                var warm = new HistoryForm(new SlowStore(), new ListLog());
                warm.ShowQuietly();
                var warmLoad = warm.LoadAsync();
                Pump.Until(() => warmLoad.IsCompleted && warm.VisibleEvents.Count == 120);
                warm.Dispose();
                Application.DoEvents();
            }
        });
        Snapshot();
        var before = Snapshot();

        try
        {
            Sta.Run(() =>
            {
                var log = new ListLog();
                for (var i = 0; i < Cycles; i++)
                {
                    var form = new HistoryForm(new SlowStore(), log);
                    form.ShowQuietly();
                    var load = form.LoadAsync();
                    tasks.Add(load);
                    Pump.Until(() => load.IsCompleted && form.VisibleEvents.Count == 120);

                    var filter = AllControls(form).OfType<ComboBox>().Single();
                    filter.SelectedIndex = 1 + i % 3;
                    var refresh = form.LoadAsync();                  // reimprospatare ...
                    tasks.Add(refresh);
                    filter.SelectedIndex = 0;                        // ... si filtrare in timpul ei
                    if (i % 2 == 0) Pump.Until(() => refresh.IsCompleted);   // fiecare al doilea ciclu se inchide in plina incarcare
                    form.Dispose();
                    Application.DoEvents();
                    completedCycles++;
                }

                Assert.DoesNotContain(log.Lines, l => l.StartsWith("ERROR"));
            });

            Assert.Equal(Cycles, completedCycles);                    // nu doar ultimul ciclu: toate au rulat
            Assert.True(Task.WaitAll(tasks.ToArray(), 10000), "nicio operatie nu a ramas abandonata");
            Assert.All(tasks, t => Assert.Null(t.Exception));

            var after = Snapshot();
            // Praguri largi: un scurs real ar adauga cel putin cateva obiecte pe ciclu (>= 100).
            // Diferentele se calculeaza cu semn: GDI/USER sunt uint, iar o scadere (resurse eliberate) ar da underflow si un fals esec.
            Assert.True(after.Handles - before.Handles < 60, $"handle-uri: {before.Handles} -> {after.Handles}");
            Assert.True((long)after.Gdi - before.Gdi < 40, $"obiecte GDI: {before.Gdi} -> {after.Gdi}");
            Assert.True((long)after.User - before.User < 40, $"obiecte USER: {before.User} -> {after.User}");
            Assert.True(after.Memory - before.Memory < 16_000_000, $"memorie: {before.Memory} -> {after.Memory}");
            lock (seen) Assert.Empty(seen);
        }
        finally { TaskScheduler.UnobservedTaskException -= Handler; }
    }
}

// ---------------------------------------------------------------- Alte ferestre

public class OtherFormsLifecycleTests
{
    // MainForm: o reimprospatare programata cu BeginInvoke poate ajunge dupa inchidere
    [Fact]
    public void MainForm_refresh_after_dispose_is_a_no_op()
    {
        Sta.Run(() =>
        {
            var monitor = new FakeMonitor();
            var form = new MainForm(monitor, null);
            form.ShowQuietly();
            form.Dispose();

            var refresh = typeof(MainForm).GetMethod("RefreshStatus", BindingFlags.Instance | BindingFlags.NonPublic)!;
            Assert.Null(Record.Exception(() => refresh.Invoke(form, null)));
            Assert.Null(Record.Exception(() => monitor.Set(new MonitorSnapshot(MonitorStatus.Healthy, "x", null))));   // abonarea a fost eliminata la Dispose
        });
    }
}

// ---------------------------------------------------------------- Conflict intre versiuni (1-3, 13-17, 19)

public class VersionConflictTests
{
    private static string Unique() => @"Local\Meridian.Tests.M52." + Guid.NewGuid().ToString("N");

    // 1 + 13: Meridian porneste fara aplicatia veche (manual)
    [Fact]
    public void Meridian_starts_when_the_legacy_app_is_not_running_and_holds_both_mutexes()
    {
        var (name, legacy) = (Unique(), Unique());
        var decision = Program.Decide(name, legacy, uninstall: false, out var guard, out var legacyGuard);
        try
        {
            Assert.Equal(Program.StartDecision.Proceed, decision);
            Assert.NotNull(guard);
            Assert.NotNull(legacyGuard);
            Assert.True(SingleInstanceGuard.IsHeldElsewhere(legacy));   // numele anterior este ocupat cat timp Meridian ruleaza
        }
        finally { legacyGuard?.Dispose(); guard?.Dispose(); }
    }

    // 2: aplicatia veche ruleaza inainte
    [Fact]
    public void Legacy_running_first_makes_meridian_exit_without_keeping_any_mutex()
    {
        var (name, legacy) = (Unique(), Unique());
        Assert.True(SingleInstanceGuard.TryAcquire(legacy, out var oldApp));      // simuleaza aplicatia veche (mutex de test, nu cel real)
        using (oldApp)
        {
            var decision = Program.Decide(name, legacy, uninstall: false, out var guard, out var legacyGuard);

            Assert.Equal(Program.StartDecision.LegacyRunning, decision);
            Assert.Null(guard);
            Assert.Null(legacyGuard);
            Assert.False(SingleInstanceGuard.IsHeldElsewhere(name));             // mutex-ul nou a fost eliberat
        }
    }

    // 3 + 15 + 16: Meridian ruleaza, apoi versiunea veche este lansata (manual sau de sarcina veche): iese singura
    [Fact]
    public void Legacy_started_after_meridian_sees_an_existing_instance_and_cannot_run()
    {
        var (name, legacy) = (Unique(), Unique());
        Program.Decide(name, legacy, uninstall: false, out var guard, out var legacyGuard);
        try
        {
            // exact ce face versiunea veche la pornire: creeaza mutex-ul sau si verifica "createdNew"
            Assert.False(SingleInstanceGuard.TryAcquire(legacy, out var oldApp));
            Assert.Null(oldApp);
        }
        finally { legacyGuard?.Dispose(); guard?.Dispose(); }
    }

    // 17: conflictul dispare dupa ce Meridian se inchide
    [Fact]
    public void After_meridian_exits_the_legacy_name_is_free_again()
    {
        var (name, legacy) = (Unique(), Unique());
        Program.Decide(name, legacy, uninstall: false, out var guard, out var legacyGuard);
        legacyGuard!.Dispose();
        guard!.Dispose();

        Assert.False(SingleInstanceGuard.IsHeldElsewhere(legacy));
        Assert.True(SingleInstanceGuard.TryAcquire(legacy, out var oldApp));
        oldApp!.Dispose();
    }

    // dupa ce versiunea veche se inchide, Meridian poate porni
    [Fact]
    public void Meridian_can_start_after_the_legacy_app_closes()
    {
        var (name, legacy) = (Unique(), Unique());
        SingleInstanceGuard.TryAcquire(legacy, out var oldApp);
        Assert.Equal(Program.StartDecision.LegacyRunning, Program.Decide(name, legacy, false, out _, out _));
        oldApp!.Dispose();

        var decision = Program.Decide(name, legacy, false, out var guard, out var legacyGuard);
        Assert.Equal(Program.StartDecision.Proceed, decision);
        legacyGuard?.Dispose(); guard?.Dispose();
    }

    // 12 + 19: a doua instanta Meridian este refuzata; dezinstalarea nu este blocata de versiunea veche
    [Fact]
    public void Second_meridian_is_refused_and_uninstall_ignores_the_legacy_app()
    {
        var (name, legacy) = (Unique(), Unique());
        Program.Decide(name, legacy, false, out var first, out var firstLegacy);
        try
        {
            Assert.Equal(Program.StartDecision.AnotherInstance, Program.Decide(name, legacy, false, out _, out _));
        }
        finally { firstLegacy?.Dispose(); first?.Dispose(); }

        SingleInstanceGuard.TryAcquire(legacy, out var oldApp);
        using (oldApp)
        {
            var decision = Program.Decide(name, legacy, uninstall: true, out var guard, out var legacyGuard);
            Assert.Equal(Program.StartDecision.Proceed, decision);
            Assert.Null(legacyGuard);
            guard?.Dispose();
        }
    }

    // 14: pornire programata – aceeasi decizie, fara fereastra (mesajul se afiseaza doar la pornirea manuala)
    [Fact]
    public void Scheduled_and_manual_launches_are_distinguished_only_by_the_message()
    {
        Assert.True(Program.IsScheduledLaunch(new[] { "--scheduled" }));
        Assert.False(Program.IsScheduledLaunch(Array.Empty<string>()));
        Assert.Contains("Închide-o din meniul System Tray", Program.LegacyRunningMessage);
        Assert.DoesNotContain("ROCKTRANS", Program.LegacyRunningMessage, StringComparison.OrdinalIgnoreCase);
    }
}

// ---------------------------------------------------------------- Sarcina anterioara: inspectie, blocare, scenarii A-F (4-8, 9-11, 18-20)

public class LegacyTaskScenarioTests
{
    private sealed class Rig : IDisposable
    {
        public TestExeDir Dir = new();
        public FakeTaskScheduler Scheduler = new();
        public ListLog Log = new();
        public string User = @"PC-BIROU\operator";
        public StableLocation Stable;
        public string Exe;
        public LegacyTaskInspector Inspector;
        public StartupService Startup;
        public LegacyTaskMigrator Migrator;

        public Rig(bool runningFromStable = true, ITaskSchedulerClient? client = null)
        {
            Stable = new StableLocation(Path.Combine(Dir.Path, "Meridian-ITC", "App"));
            if (runningFromStable)
            {
                Directory.CreateDirectory(Stable.Directory);
                Exe = Stable.ExecutablePath;
                File.WriteAllText(Exe, "exe-nou");
            }
            else Exe = Dir.CreateExe("portabil");

            var c = client ?? Scheduler;
            Inspector = new LegacyTaskInspector(c, () => User, () => FakeTaskScheduler.Sid);
            Startup = new StartupService(c, Stable, () => Exe, () => User, Log, () => new DateTime(2026, 10, 22, 12, 0, 0),
                TaskDefinition.DefaultTaskName, () => FakeTaskScheduler.Sid, Inspector.ActiveConflict);
            Migrator = new LegacyTaskMigrator(c, Startup, () => User, () => FakeTaskScheduler.Sid, Log, enable: Startup.EnableForMigration);
        }

        public string LegacyXml(bool supervise = true, string? exe = null, bool withMarker = true)
        {
            var xml = TaskDefinition.Build(new TaskSpec(User, exe ?? @"C:\Vechi\App\RocktransOneDriveMonitor.exe", supervise, new DateTime(2026, 10, 22, 12, 5, 0)));
            return withMarker ? xml.Replace(TaskDefinition.OwnershipMarker, LegacyIdentity.TaskOwnershipMarker) : xml.Replace(TaskDefinition.OwnershipMarker, "nimic");
        }

        public void SeedLegacy(bool enabled = true, bool supervise = true, string? exe = null, bool withMarker = true) =>
            Scheduler.Seed(LegacyIdentity.TaskName, LegacyXml(supervise, exe, withMarker), enabled);

        public int ActiveTasks() =>
            Scheduler.Names.Count(n => Scheduler.Get(n)!.Enabled);

        public void Dispose() => Dir.Dispose();
    }

    // 4 (A): fara sarcina veche, pornirea automata normala functioneaza
    [Fact]
    public void A_no_legacy_task_allows_normal_startup_configuration()
    {
        using var r = new Rig();
        Assert.Equal(LegacyTaskKind.Absent, r.Inspector.Inspect().Kind);
        Assert.Null(r.Inspector.ActiveConflict());

        Assert.True(r.Startup.Enable(copyToStableLocation: false, monitoringEnabled: true).Success);
        Assert.Equal(new[] { TaskDefinition.DefaultTaskName }, r.Scheduler.Names);
    }

    // 5 + 9 (B): sarcina veche verificata si migrabila
    [Fact]
    public void B_verified_legacy_task_is_migrated_leaving_one_active_task()
    {
        using var r = new Rig();
        r.SeedLegacy();
        Assert.Equal(LegacyTaskKind.OwnedActive, r.Inspector.Inspect().Kind);

        Assert.Equal(LegacyTaskOutcome.Migrated, r.Migrator.Run().Outcome);
        Assert.Equal(new[] { TaskDefinition.DefaultTaskName }, r.Scheduler.Names);
        Assert.Equal(1, r.ActiveTasks());
    }

    // 12: prevenirea dublei supravegheri – activarea Meridian este blocata cat timp sarcina veche proprie este activa
    [Fact]
    public void Enabling_meridian_startup_is_blocked_while_the_legacy_task_is_active()
    {
        using var r = new Rig();
        r.SeedLegacy();

        var result = r.Startup.Enable(copyToStableLocation: false, monitoringEnabled: true);

        Assert.False(result.Success);
        Assert.Equal(LegacyTaskInspector.ActiveConflictMessage, result.Error);
        Assert.Equal(new[] { LegacyIdentity.TaskName }, r.Scheduler.Names);        // nimic creat
        Assert.DoesNotContain(r.Scheduler.Calls, c => c.StartsWith("Register") || c.StartsWith("Delete"));
        Assert.Contains(r.Log.Lines, l => l.StartsWith("WARN") && l.Contains("blocată"));
    }

    // 7 (D, modificata) – sarcina proprie dar modificata si activa: nu se migreaza, dar nici nu se activeaza a doua
    [Fact]
    public void D_modified_but_provably_owned_legacy_task_is_left_alone_and_blocks_a_second_active_task()
    {
        using var r = new Rig();
        r.SeedLegacy(supervise: true);
        var modified = r.Scheduler.Xml(LegacyIdentity.TaskName).Replace("<MultipleInstancesPolicy>IgnoreNew", "<MultipleInstancesPolicy>Parallel");
        r.Scheduler.Seed(LegacyIdentity.TaskName, modified, enabled: true);
        var before = r.Scheduler.Xml(LegacyIdentity.TaskName);

        Assert.Equal(LegacyTaskOutcome.NotMigratable, r.Migrator.Run().Outcome);
        Assert.Equal(before, r.Scheduler.Xml(LegacyIdentity.TaskName));
        Assert.False(r.Startup.Enable(false, true).Success);
        Assert.Equal(1, r.ActiveTasks());
    }

    // 8 (D, neverificabila) + 19: sarcina cu numele vechi, dar fara marcaj/actiune proprie: nu se atinge, nu blocheaza
    [Theory]
    [InlineData(false, null)]
    [InlineData(true, @"C:\Programe\AltProgram.exe")]
    public void D_unprovable_or_foreign_task_is_never_touched_and_never_blocks(bool withMarker, string? exe)
    {
        using var r = new Rig();
        r.SeedLegacy(withMarker: withMarker, exe: exe);
        var before = r.Scheduler.Xml(LegacyIdentity.TaskName);

        Assert.Equal(LegacyTaskKind.Foreign, r.Inspector.Inspect().Kind);
        Assert.Equal(LegacyTaskOutcome.ForeignLeftUntouched, r.Migrator.Run().Outcome);
        Assert.Null(r.Inspector.ActiveConflict());
        Assert.Equal(before, r.Scheduler.Xml(LegacyIdentity.TaskName));
        Assert.DoesNotContain(r.Scheduler.Calls, c => c.StartsWith("Delete"));
        Assert.True(r.Startup.Enable(false, true).Success);                          // Meridian isi poate crea sarcina; cea straina ramane
        Assert.Contains(LegacyIdentity.TaskName, r.Scheduler.Names);
    }

    // 6 + 7 (E): sarcina veche dezactivata – nu se reactiveaza, nu se sterge, nu blocheaza, nu poate interfera
    [Fact]
    public void E_disabled_legacy_task_is_not_reactivated_deleted_or_blocking()
    {
        using var r = new Rig();
        r.SeedLegacy(enabled: false);
        var before = r.Scheduler.Xml(LegacyIdentity.TaskName);

        Assert.Equal(LegacyTaskKind.OwnedDisabled, r.Inspector.Inspect().Kind);
        Assert.Equal(LegacyTaskOutcome.NotMigratable, r.Migrator.Run().Outcome);
        Assert.Null(r.Inspector.ActiveConflict());
        Assert.True(r.Startup.Enable(false, true).Success);

        Assert.False(r.Scheduler.Get(LegacyIdentity.TaskName)!.Enabled);
        Assert.Equal(before, r.Scheduler.Xml(LegacyIdentity.TaskName));
        Assert.Equal(1, r.ActiveTasks());                                           // numai sarcina Meridian este activa
    }

    [Fact]
    public void E_disabled_legacy_task_is_kept_even_when_the_new_task_is_already_active()
    {
        using var r = new Rig();
        r.SeedLegacy(enabled: false);
        Assert.True(r.Startup.Enable(false, true).Success);

        Assert.Equal(LegacyTaskOutcome.NotMigratable, r.Migrator.Run().Outcome);
        Assert.Contains(LegacyIdentity.TaskName, r.Scheduler.Names);
    }

    // 10 + 11 (F): migrare esuata + rollback, nicio dubla supraveghere
    [Fact]
    public void F_failed_creation_keeps_only_the_legacy_task_active()
    {
        using var r = new Rig();
        r.SeedLegacy();
        r.Scheduler.ThrowOnRegister = new OsSchedulerException("simulat", null) { AccessDenied = true };

        Assert.Equal(LegacyTaskOutcome.Failed, r.Migrator.Run().Outcome);
        Assert.Equal(new[] { LegacyIdentity.TaskName }, r.Scheduler.Names);
        Assert.Equal(1, r.ActiveTasks());
    }

    [Fact]
    public void F_failed_legacy_removal_rolls_back_only_the_new_task()
    {
        var inner = new FakeTaskScheduler();
        var guarded = new UndeletableScheduler(inner, LegacyIdentity.TaskName);
        using var r = new Rig(client: guarded);
        inner.Seed(LegacyIdentity.TaskName, r.LegacyXml());
        var legacyXml = inner.Xml(LegacyIdentity.TaskName);

        var result = r.Migrator.Run();

        Assert.Equal(LegacyTaskOutcome.Failed, result.Outcome);
        Assert.Equal(new[] { LegacyIdentity.TaskName }, inner.Names);               // rollback: sarcina noua anulata
        Assert.Equal(legacyXml, inner.Xml(LegacyIdentity.TaskName));                // sarcina veche neatinsa
        Assert.Equal(1, inner.Names.Count(n => inner.Get(n)!.Enabled));
    }

    // 18: lipsa permisiunilor Task Scheduler
    [Fact]
    public void Scheduler_access_denied_is_reported_without_changes_or_exceptions()
    {
        using var r = new Rig();
        r.SeedLegacy();
        r.Scheduler.ThrowOnGet = new OsSchedulerException("acces refuzat", null) { AccessDenied = true };

        Assert.Equal(LegacyTaskKind.Unreadable, r.Inspector.Inspect().Kind);
        Assert.Null(r.Inspector.ActiveConflict());                                   // starea necunoscuta nu blocheaza silentios
        Assert.Equal(LegacyTaskOutcome.Failed, r.Migrator.Run().Outcome);
    }

    // C: aplicatia veche ruleaza -> Meridian nu ajunge sa ruleze migrarea (iesire din Decide), deci nicio sarcina nu este creata
    [Fact]
    public void C_with_the_legacy_app_running_meridian_exits_before_touching_any_task()
    {
        using var r = new Rig();
        r.SeedLegacy();
        var (name, legacy) = (@"Local\Meridian.Tests.M52." + Guid.NewGuid().ToString("N"), @"Local\Meridian.Tests.M52." + Guid.NewGuid().ToString("N"));
        SingleInstanceGuard.TryAcquire(legacy, out var oldApp);
        using (oldApp)
        {
            var decision = Program.Decide(name, legacy, false, out var g, out var lg);
            Assert.Equal(Program.StartDecision.LegacyRunning, decision);
            Assert.Null(g); Assert.Null(lg);
        }

        Assert.Empty(r.Scheduler.Calls);                                             // niciun apel Task Scheduler
        Assert.Equal(new[] { LegacyIdentity.TaskName }, r.Scheduler.Names);
    }

    // Fereastra de concurenta: cat timp exista ambele sarcini, instanta Meridian detine ambele mutex-uri
    [Fact]
    public void During_the_window_with_both_tasks_a_launch_by_either_task_is_refused_by_the_mutexes()
    {
        var (name, legacy) = (@"LocalMeridian.Tests.M52." + Guid.NewGuid().ToString("N"), @"LocalMeridian.Tests.M52." + Guid.NewGuid().ToString("N"));
        Program.Decide(name, legacy, false, out var guard, out var legacyGuard);
        try
        {
            var observedBoth = false;
            var probing = new ProbingScheduler();
            probing.AfterRegister = () =>
            {
                if (probing.Inner.Names.Count != 2) return;
                observedBoth = true;                                                // fereastra: ambele sarcini exista
                Assert.False(SingleInstanceGuard.TryAcquire(legacy, out _));       // lansarea veche iese
                Assert.False(SingleInstanceGuard.TryAcquire(name, out _));         // lansarea noua iese
            };
            using var r = new Rig(client: probing);
            probing.Inner.Seed(LegacyIdentity.TaskName, r.LegacyXml());

            Assert.Equal(LegacyTaskOutcome.Migrated, r.Migrator.Run().Outcome);
            Assert.True(observedBoth);
            Assert.Equal(new[] { TaskDefinition.DefaultTaskName }, probing.Inner.Names);
        }
        finally { legacyGuard?.Dispose(); guard?.Dispose(); }
    }

    // 20: compatibilitate cu migrarea datelor – ordinea din Program: date inainte de sarcina, fara interferenta
    [Fact]
    public void Data_migration_and_task_migration_are_independent()
    {
        using var r = new Rig();
        r.SeedLegacy();
        using var data = new TestExeDir();
        var legacyDir = Path.Combine(data.Path, "v", "OneDriveMonitor");
        var newDir = Path.Combine(data.Path, "m", "OneDriveMonitor");
        Directory.CreateDirectory(legacyDir);
        File.WriteAllText(Path.Combine(legacyDir, "config.json"), "{\"StartWithWindows\":true}");

        var dataResult = new LegacyDataMigrator(r.Log).Run(legacyDir, newDir);
        var taskResult = r.Migrator.Run();

        Assert.Equal(MigrationOutcome.Migrated, dataResult.Item("config.json")!.Outcome);
        Assert.Equal(LegacyTaskOutcome.Migrated, taskResult.Outcome);
        Assert.True(File.Exists(Path.Combine(legacyDir, "config.json")));
    }

    private sealed class UndeletableScheduler : ITaskSchedulerClient
    {
        private readonly FakeTaskScheduler _inner;
        private readonly string _name;
        public UndeletableScheduler(FakeTaskScheduler inner, string name) { _inner = inner; _name = name; }
        public TaskSnapshot? Get(string taskName) => _inner.Get(taskName);
        public void Register(string taskName, string xml) => _inner.Register(taskName, xml);
        public void Delete(string taskName)
        {
            if (taskName == _name) throw new OsSchedulerException("simulat", null) { AccessDenied = true };
            _inner.Delete(taskName);
        }
    }

    private sealed class ProbingScheduler : ITaskSchedulerClient
    {
        public FakeTaskScheduler Inner { get; } = new();
        public Action? AfterRegister { get; set; }
        public TaskSnapshot? Get(string taskName) => Inner.Get(taskName);
        public void Register(string taskName, string xml) { Inner.Register(taskName, xml); AfterRegister?.Invoke(); }
        public void Delete(string taskName) => Inner.Delete(taskName);
    }
}

// ---------------------------------------------------------------- Identitatea notificarilor Windows (regresie)

public class ToastIdentityTests
{
    private static readonly string[] Keys =
    {
        Meridian.OneDriveMonitor.Notifications.IssueKeys.StartFailed, Meridian.OneDriveMonitor.Notifications.IssueKeys.NotInstalled,
        Meridian.OneDriveMonitor.Notifications.IssueKeys.NeedsSetup, Meridian.OneDriveMonitor.Notifications.IssueKeys.SecurityRejected,
        Meridian.OneDriveMonitor.Notifications.IssueKeys.NoConnection,
    };

    // Titlul, mesajul si butoanele fiecarei notificari: prefix "Meridian –" si nicio urma a identitatii vechi
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Every_notification_uses_the_meridian_prefix_and_no_legacy_text(bool reminder)
    {
        foreach (var key in Keys)
        {
            var toast = Meridian.OneDriveMonitor.Notifications.ToastContents.For(key, reminder);
            Assert.StartsWith("Meridian – ", toast.Title);
            var all = toast.Title + "|" + toast.Message + "|" + string.Join("|", toast.Buttons.Select(b => b.Label));
            Assert.DoesNotContain("rocktrans", all, StringComparison.OrdinalIgnoreCase);
        }
    }

    // Numele aplicatiei afisat de Windows este derivat de biblioteca Toast din metadatele executabilului (FileDescription = AssemblyTitle)
    [Fact]
    public void Display_name_source_metadata_equals_the_product_name()
    {
        var assembly = typeof(AppInfo).Assembly;
        Assert.Equal(AppInfo.Name, assembly.GetCustomAttribute<AssemblyTitleAttribute>()!.Title);
        Assert.Equal(AppInfo.Name, assembly.GetCustomAttribute<AssemblyProductAttribute>()!.Product);
        Assert.Equal(AppInfo.Name, ToastRegistrationMaintenance.OwnDisplayName);
        Assert.Equal(AppInfo.Name, FileVersionInfo.GetVersionInfo(assembly.Location).FileDescription);
        Assert.DoesNotContain("Rocktrans", assembly.GetName().Name!, StringComparison.OrdinalIgnoreCase);
    }

    // O inregistrare Toast a identitatii anterioare nu este niciodata considerata a executabilului curent
    [Fact]
    public void A_legacy_registration_never_counts_as_the_current_registration()
    {
        var registry = new FakeToastRegistry();
        registry.Items.Add(new ToastRegistration("OLD", LegacyIdentity.ToastDisplayNames[1], "{o}", @"C:\Nou\App\MeridianOneDriveMonitor.exe"));
        var maintenance = new ToastRegistrationMaintenance(registry, new ListLog(), _ => true);

        Assert.False(maintenance.HasRegistrationFor(@"C:\Nou\App\MeridianOneDriveMonitor.exe"));
    }

    // Grupul toast si cheile folosite la afisare nu contin identitatea veche
    [Fact]
    public void Toast_service_source_has_no_legacy_group_or_name()
    {
        var text = File.ReadAllText(Repo.Path_("src", "OneDriveMonitor", "Notifications", "WindowsToastService.cs"));
        Assert.Contains("toast.Group = \"Meridian\"", text);
        Assert.DoesNotContain("rocktrans", text, StringComparison.OrdinalIgnoreCase);
    }
}
