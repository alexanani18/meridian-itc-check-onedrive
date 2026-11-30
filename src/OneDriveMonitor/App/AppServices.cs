using Meridian.OneDriveMonitor.Diagnostics;
using Meridian.OneDriveMonitor.History;
using Meridian.OneDriveMonitor.Settings;

namespace Meridian.OneDriveMonitor.App;

public enum ExitReason { None, UserRequested, SessionEnding, InstallerRequested }

/// <param name="ExitMessage">Textul din dialogul de inchidere, calculat din starea reala a supravegherii.</param>
public sealed record AppServices(IHistoryStore HistoryStore, SettingsService Settings, Func<string>? ExitMessage = null,
    DiagnosticsService? Diagnostics = null);
