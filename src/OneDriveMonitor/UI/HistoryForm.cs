using Meridian.OneDriveMonitor.App;
using Meridian.OneDriveMonitor.History;
using Meridian.OneDriveMonitor.Logging;

namespace Meridian.OneDriveMonitor.UI;

/// <summary>Istoricul evenimentelor: cele mai recente primele, filtrare dupa tip, reimprospatare si export CSV.</summary>
public sealed class HistoryForm : Form
{
    /// <summary>Limita incarcarii in interfata (evenimente cele mai recente), pentru a nu bloca fereastra.</summary>
    public const int MaxEvents = 500;

    private static readonly Color MutedText = Color.FromArgb(107, 114, 128);

    private readonly IHistoryStore _store;
    private readonly ILog _log;
    private readonly ComboBox _filter = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160 };
    private readonly Button _refresh = new() { Text = "Reîmprospătează", Width = 130, Height = 28 };
    private readonly Button _export = new() { Text = "Exportă CSV", Width = 110, Height = 28 };
    private readonly ListView _list = new()
    {
        View = View.Details, FullRowSelect = true, GridLines = false, HideSelection = false, Dock = DockStyle.Fill, VirtualMode = true,
        BorderStyle = BorderStyle.FixedSingle,
    };
    private readonly Label _status = new() { AutoSize = true, ForeColor = MutedText };
    private readonly Label _empty = new()
    {
        Text = "Nu există evenimente în istoric.", ForeColor = MutedText, AutoSize = true, Visible = false,
    };

    // Ciclul de viata al incarcarilor: o singura incarcare in zbor (cererile suprapuse se unesc intr-o reluare), anulata la inchidere.
    // Starea ferestrei se atinge NUMAI pe thread-ul UI; continuarile de pe thread-uri din fundal sunt readuse explicit (RunOnUi).
    private readonly CancellationTokenSource _lifetime = new();
    private readonly int _uiThreadId = Environment.CurrentManagedThreadId;
    private List<HistoryEvent> _all = new();
    private int _skipped;
    private Task? _current;
    private bool _reloadRequested;
    private volatile bool _closing;

    public HistoryForm(IHistoryStore store, ILog log)
    {
        _store = store;
        _log = log;

        Text = "Istoric – " + AppInfo.Name;
        Font = new Font("Segoe UI", 9.5f);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(820, 520);
        MinimumSize = new Size(640, 360);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(243, 244, 246);

        _filter.Items.AddRange(new object[] { "Toate", "Informare", "Atenție", "Problemă" });
        _filter.SelectedIndex = 0;
        _filter.SelectedIndexChanged += (_, _) => ApplyFilter();
        _list.RetrieveVirtualItem += (_, e) =>
        {
            var events = VisibleEvents;
            e.Item = e.ItemIndex >= 0 && e.ItemIndex < events.Count ? BuildItem(events[e.ItemIndex]) : new ListViewItem("");
        };
        _refresh.Click += (_, _) => _ = LoadAsync();
        _export.Click += (_, _) => ExportWithDialog();

        _list.Columns.Add("Data și ora", 150);
        _list.Columns.Add("Tip", 85);
        _list.Columns.Add("Eveniment", 230);
        _list.Columns.Add("Detalii", 330);

        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 46, Padding = new Padding(12, 9, 12, 0), WrapContents = false };
        bar.Controls.Add(new Label { Text = "Tip:", AutoSize = true, Margin = new Padding(0, 6, 6, 0) });
        bar.Controls.Add(_filter);
        bar.Controls.Add(_refresh);
        bar.Controls.Add(_export);

        var footer = new Panel { Dock = DockStyle.Bottom, Height = 32, Padding = new Padding(12, 6, 12, 0) };
        footer.Controls.Add(_status);

        var center = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 0, 12, 0) };
        _empty.Location = new Point(20, 14);
        center.Controls.Add(_empty);
        center.Controls.Add(_list);
        _empty.BringToFront();

        Controls.Add(center);
        Controls.Add(footer);
        Controls.Add(bar);

        Shown += (_, _) => _ = LoadAsync();
    }

    /// <summary>
    /// Citeste istoricul pe un thread din fundal si actualizeaza lista fara a bloca interfata. Task-ul intors se termina cand
    /// incarcarea (inclusiv o eventuala reluare ceruta intre timp) s-a incheiat sau fereastra s-a inchis; nu arunca exceptii.
    /// O cerere facuta cat timp ruleaza o incarcare nu porneste una paralela: cere o reluare, deci un rezultat vechi nu poate
    /// suprascrie niciodata unul mai nou.
    /// </summary>
    public Task LoadAsync()
    {
        if (_closing) return Task.CompletedTask;
        if (!OnUiThread()) return RunOnUi(LoadAsync).ContinueWith(t => t.Result ?? Task.CompletedTask, TaskScheduler.Default).Unwrap();

        if (_current is { IsCompleted: false })
        {
            _reloadRequested = true;
            return _current;
        }

        return _current = RunLoadsAsync();
    }

    private async Task RunLoadsAsync()
    {
        var token = _lifetime.Token;
        try
        {
            bool again;
            do
            {
                if (await RunOnUi(BeginLoad).ConfigureAwait(false) != true) return;

                HistoryReadResult? result = null;
                Exception? error = null;
                try { result = await Task.Run(() => _store.ReadRecent(MaxEvents), token).ConfigureAwait(false); }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
                catch (Exception ex) { error = ex; }

                again = await RunOnUi(() => CompleteLoad(result, error, token)).ConfigureAwait(false) == true;
            }
            while (again);
        }
        catch (Exception ex)
        {
            if (!_closing) _log.Error("Actualizarea ferestrei de istoric a eșuat.", ex);
        }
    }

    private bool BeginLoad()
    {
        _reloadRequested = false;
        _refresh.Enabled = false;
        _status.Text = "Se încarcă…";
        return true;
    }

    /// <returns>true daca s-a cerut o reluare cat timp incarcarea era in zbor.</returns>
    private bool CompleteLoad(HistoryReadResult? result, Exception? error, CancellationToken token)
    {
        if (token.IsCancellationRequested || IsDisposed) return false;

        _refresh.Enabled = true;
        if (error is not null)
        {
            _log.Error("Istoricul nu a putut fi citit.", error);
            _all = new List<HistoryEvent>();
            _skipped = 0;
            ApplyFilter(keepStatus: true);
            _status.Text = "Istoricul nu a putut fi citit.";
        }
        else
        {
            _all = result!.Events.ToList();
            _skipped = result.SkippedCorruptLines;
            ApplyFilter();
        }

        return _reloadRequested;
    }

    private bool OnUiThread() => Environment.CurrentManagedThreadId == _uiThreadId;

    /// <summary>
    /// Executa <paramref name="action"/> pe thread-ul UI. Daca fereastra este inchisa/distrusa (sau se inchide inainte de executie),
    /// actiunea nu ruleaza si rezultatul este default: niciun control distrus nu este actualizat si niciun handle nu este creat.
    /// </summary>
    private Task<T?> RunOnUi<T>(Func<T> action)
    {
        if (_closing || IsDisposed) return Task.FromResult<T?>(default);

        if (OnUiThread())
        {
            try { return Task.FromResult<T?>(action()); }
            catch (Exception ex) { return Task.FromException<T?>(ex); }
        }

        var tcs = new TaskCompletionSource<T?>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationTokenRegistration registration = default;

        try
        {
            registration = _lifetime.Token.Register(() => tcs.TrySetResult(default));   // inchiderea deblocheaza orice asteptare
            tcs.Task.ContinueWith(_ => registration.Dispose(), TaskScheduler.Default);
            if (!IsHandleCreated) tcs.TrySetResult(default);
            else
                BeginInvoke(() =>
                {
                    try { tcs.TrySetResult(_closing || IsDisposed ? default : action()); }
                    catch (Exception ex) { tcs.TrySetException(ex); }
                });
        }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException)
        {
            tcs.TrySetResult(default);   // handle distrus intre verificare si apel
        }

        return tcs.Task;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_closing)
        {
            _closing = true;
            try { _lifetime.Cancel(); }
            catch (AggregateException) { /* inregistrari de anulare care au esuat: nimic de facut la inchidere */ }
            _lifetime.Dispose();
        }

        base.Dispose(disposing);
    }

    [System.ComponentModel.Browsable(false)]
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public IReadOnlyList<HistoryEvent> VisibleEvents { get; private set; } = Array.Empty<HistoryEvent>();


    /// <summary>Exporta evenimentele afisate (dupa filtru) intr-un fisier CSV.</summary>
    public void ExportTo(string path) => HistoryCsv.Export(path, VisibleEvents);

    private static ListViewItem BuildItem(HistoryEvent e)
    {
        var item = new ListViewItem(e.Timestamp.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss"));
        item.SubItems.Add(HistoryText.Label(e.Severity));
        item.SubItems.Add(e.Title);
        item.SubItems.Add(e.Details ?? "");
        item.ForeColor = e.Severity switch
        {
            HistorySeverity.Problem => Color.FromArgb(185, 28, 28),
            HistorySeverity.Warning => Color.FromArgb(146, 100, 0),
            _ => SystemColors.WindowText,
        };
        return item;
    }

    private void ApplyFilter(bool keepStatus = false)
    {
        if (_closing || IsDisposed) return;

        IEnumerable<HistoryEvent> items = _all;
        items = _filter.SelectedIndex switch
        {
            1 => items.Where(e => e.Severity == HistorySeverity.Info),
            2 => items.Where(e => e.Severity == HistorySeverity.Warning),
            3 => items.Where(e => e.Severity == HistorySeverity.Problem),
            _ => items,
        };
        VisibleEvents = items.OrderByDescending(e => e.Timestamp).ToList();

        // Mod virtual: lista nu mai contine ListViewItem-uri gestionate (mai rapid si fara starea interna fragila a ListView).
        _list.VirtualListSize = 0;
        _list.VirtualListSize = VisibleEvents.Count;
        _list.Invalidate();

        _empty.Visible = VisibleEvents.Count == 0;
        _list.Visible = VisibleEvents.Count > 0;
        if (keepStatus) return;

        _status.Text = _all.Count == 0
            ? "Istoric gol."
            : $"{VisibleEvents.Count} din {_all.Count} evenimente (maximum {MaxEvents} cele mai recente; retenție 30 de zile)."
              + (_skipped > 0 ? $" {_skipped} intrări ilizibile omise." : "");
        _empty.Text = _all.Count == 0
            ? "Nu există evenimente în istoric."
            : "Niciun eveniment pentru filtrul ales.";
    }

    private void ExportWithDialog()
    {
        using var dialog = new SaveFileDialog
        {
            Filter = "CSV (*.csv)|*.csv",
            FileName = $"istoric-onedrive-{DateTime.Now:yyyyMMdd}.csv",
            Title = "Exportă istoricul",
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            ExportTo(dialog.FileName);
            _status.Text = $"Exportat: {VisibleEvents.Count} evenimente.";
        }
        catch (Exception ex)
        {
            _log.Error("Exportul istoricului a eșuat.", ex);
            _status.Text = "Exportul a eșuat (verifică locația și drepturile de scriere).";
        }
    }
}
