using System.Collections.ObjectModel;
using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace HmiConnectionStartup;

public sealed partial class MainWindow : Window
{
    private readonly ObservableCollection<PortalChoice> _portals = new();
    private readonly BridgeClient _bridge = new();
    private bool? _loadedValue;
    private bool _busy;

    public MainWindow()
    {
        InitializeComponent();
        PortalComboBox.ItemsSource = _portals;
        PortalComboBox.SelectionChanged += PortalComboBox_SelectionChanged;
        DisabledAtStartupCheckBox.Checked += DisabledAtStartupCheckBox_Changed;
        DisabledAtStartupCheckBox.Unchecked += DisabledAtStartupCheckBox_Changed;
        RootGrid.Loaded += MainWindow_Loaded;
        Closed += MainWindow_Closed;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs args) =>
        await RefreshPortalsAsync();

    private async void MainWindow_Closed(object sender, WindowEventArgs args) =>
        await _bridge.DisposeAsync();

    private async void RefreshButton_Click(object sender, RoutedEventArgs args) =>
        await RefreshPortalsAsync();

    private async Task RefreshPortalsAsync()
    {
        SetBusy(true, "Suche nach geöffneten TIA-Portal-Projekten …");
        ResetReadState();
        try
        {
            var response = await _bridge.SendAsync(new BridgeRequest { Operation = "listPortals" });
            if (!response.Success)
            {
                throw new InvalidOperationException(response.Error ?? "Projektliste konnte nicht gelesen werden.");
            }

            _portals.Clear();
            foreach (var portal in response.Portals)
            {
                _portals.Add(new PortalChoice(portal));
            }

            var selectable = _portals.Where(portal => portal.IsSelectable).ToList();
            if (selectable.Count == 1)
            {
                PortalComboBox.SelectedItem = selectable[0];
            }

            StatusText.Text = selectable.Count switch
            {
                0 => "Kein geeignetes geöffnetes Projekt gefunden. Öffne das Projekt in TIA Portal und aktualisiere die Liste.",
                1 => "Ein geöffnetes Projekt gefunden. Lies den Verbindungswert vor einer Änderung zuerst aus.",
                _ => $"{selectable.Count} geöffnete Projekte gefunden. Wähle das gewünschte Projekt aus.",
            };
        }
        catch (Exception exception)
        {
            StatusText.Text = $"Fehler beim Suchen der Projekte: {exception.GetBaseException().Message}";
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void ReadButton_Click(object sender, RoutedEventArgs args)
    {
        var target = SelectedPortal();
        if (target is null)
        {
            StatusText.Text = "Wähle zuerst ein geöffnetes Projekt aus.";
            return;
        }

        SetBusy(true, "Lese HMI-Verbindung aus dem geöffneten Projekt …");
        ResetReadState();
        try
        {
            var response = await _bridge.SendAsync(target.CreateRequest("read"));
            ApplyReadResponse(response);
            StatusText.Text = $"Wert erfolgreich aus „{response.ProjectName}“ gelesen. Es wurde nichts geändert.";
        }
        catch (Exception exception)
        {
            StatusText.Text = $"Lesen fehlgeschlagen: {exception.GetBaseException().Message}";
        }
        finally
        {
            SetBusy(false);
            UpdateSaveButton();
        }
    }

    private async void SaveFalseButton_Click(object sender, RoutedEventArgs args)
    {
        var target = SelectedPortal();
        if (target is null || _loadedValue is not true || DisabledAtStartupCheckBox.IsChecked is not true)
        {
            StatusText.Text = "Lies den aktuellen Wert und aktiviere die Checkbox, bevor du false speicherst.";
            return;
        }

        var confirmation = new ContentDialog
        {
            Title = "Geänderte Konfiguration speichern?",
            Content = "DisabledAtStartup für HMI_Verbindung_1 wird auf false gesetzt und im geöffneten Projekt gespeichert.",
            PrimaryButtonText = "Speichern",
            CloseButtonText = "Abbrechen",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = RootGrid.XamlRoot,
        };
        if (await confirmation.ShowAsync() != ContentDialogResult.Primary)
        {
            StatusText.Text = "Speichern abgebrochen. Das Projekt wurde nicht geändert.";
            return;
        }

        SetBusy(true, "Speichere DisabledAtStartup=false im Projekt …");
        try
        {
            var response = await _bridge.SendAsync(target.CreateRequest("setFalse"));
            ApplyReadResponse(response);
            StatusText.Text =
                $"Gespeichert und zurückgelesen: DisabledAtStartup=false in „{response.ProjectName}“ / {response.HmiName} / {response.ConnectionName}.";
        }
        catch (Exception exception)
        {
            ResetReadState();
            StatusText.Text =
                $"Speichern oder Rücklesen fehlgeschlagen: {exception.GetBaseException().Message} Lies den Wert erneut, um den Projektzustand zu prüfen.";
        }
        finally
        {
            SetBusy(false);
            UpdateSaveButton();
        }
    }

    private void PortalComboBox_SelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        ResetReadState();
        UpdateSaveButton();
    }

    private void DisabledAtStartupCheckBox_Changed(object sender, RoutedEventArgs args) =>
        UpdateSaveButton();

    private PortalChoice? SelectedPortal() => PortalComboBox.SelectedItem as PortalChoice;

    private void ApplyReadResponse(BridgeResponse response)
    {
        if (!response.Success)
        {
            throw new InvalidOperationException(response.Error ?? "TIA Portal hat die Anfrage abgelehnt.");
        }

        if (response.DisabledAtStartup is not bool value)
        {
            throw new InvalidOperationException("TIA Portal hat keinen DisabledAtStartup-Wert zurückgegeben.");
        }

        _loadedValue = value;
        DisabledAtStartupCheckBox.IsEnabled = true;
        DisabledAtStartupCheckBox.IsChecked = !value;
        ValueText.Text = $"Gelesener Projektwert: DisabledAtStartup = {value.ToString().ToLowerInvariant()}";
        ProjectDetailsText.Text =
            $"Projekt: {response.ProjectName}\nPfad: {response.ProjectPath}\nHMI: {response.HmiName}\nVerbindung: {response.ConnectionName}";
        UpdateSaveButton();
    }

    private void ResetReadState()
    {
        _loadedValue = null;
        DisabledAtStartupCheckBox.IsChecked = null;
        DisabledAtStartupCheckBox.IsEnabled = false;
        ValueText.Text = "Noch nicht aus dem Projekt gelesen.";
        ProjectDetailsText.Text = string.Empty;
        SaveFalseButton.IsEnabled = false;
    }

    private void UpdateSaveButton() =>
        SaveFalseButton.IsEnabled =
            !_busy && _loadedValue is true && DisabledAtStartupCheckBox.IsChecked is true;

    private void SetBusy(bool busy, string? message = null)
    {
        _busy = busy;
        RefreshButton.IsEnabled = !busy;
        ReadButton.IsEnabled = !busy && SelectedPortal()?.IsSelectable == true;
        PortalComboBox.IsEnabled = !busy;
        if (message is not null)
        {
            StatusText.Text = message;
        }

        UpdateSaveButton();
    }
}

internal sealed class PortalChoice
{
    private readonly PortalTarget _target;

    public PortalChoice(PortalTarget target)
    {
        _target = target;
    }

    public bool IsSelectable =>
        _target.ProjectPath is not null && _target.Error is null;

    public BridgeRequest CreateRequest(string operation) =>
        new()
        {
            Operation = operation,
            PortalProcessId = _target.ProcessId,
            ProjectPath = _target.ProjectPath,
        };

    public override string ToString()
    {
        if (!IsSelectable)
        {
            return $"PID {_target.ProcessId}: {_target.Error ?? "Projektpfad nicht verfügbar"}";
        }

        return $"{_target.ProjectName}  —  PID {_target.ProcessId}";
    }
}

internal sealed class BridgeClient : IAsyncDisposable
{
    private readonly SemaphoreSlim _requestLock = new(1, 1);
    private Process? _process;

    public async Task<BridgeResponse> SendAsync(BridgeRequest request)
    {
        await _requestLock.WaitAsync();
        try
        {
            EnsureStarted();
            var process = _process!;
            var json = System.Text.Json.JsonSerializer.Serialize(request);
            await process.StandardInput.WriteLineAsync(json);
            await process.StandardInput.FlushAsync();

            var responseTask = process.StandardOutput.ReadLineAsync();
            var responseLine = await responseTask.WaitAsync(TimeSpan.FromMinutes(3));
            if (responseLine is null)
            {
                throw new InvalidOperationException(
                    $"Die Openness-Bridge wurde beendet (Exitcode {process.ExitCode})."
                );
            }

            return System.Text.Json.JsonSerializer.Deserialize<BridgeResponse>(
                    responseLine,
                    new System.Text.Json.JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true,
                    }
                ) ?? throw new InvalidOperationException("Die Openness-Bridge lieferte eine ungültige Antwort.");
        }
        finally
        {
            _requestLock.Release();
        }
    }

    private void EnsureStarted()
    {
        if (_process is { HasExited: false })
        {
            return;
        }

        var bridgePath = Path.Combine(
            AppContext.BaseDirectory,
            "HmiConnectionStartupBridge",
            "HmiConnectionStartupBridge.exe"
        );
        if (!File.Exists(bridgePath))
        {
            throw new FileNotFoundException(
                "Die Openness-Bridge fehlt. Baue die gesamte HmiConnectionStartup.slnx-Lösung.",
                bridgePath
            );
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = bridgePath,
            WorkingDirectory = Path.GetDirectoryName(bridgePath)!,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        _process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Die Openness-Bridge konnte nicht gestartet werden.");
        _ = DrainStandardErrorAsync(_process);
    }

    private static async Task DrainStandardErrorAsync(Process process)
    {
        while (await process.StandardError.ReadLineAsync() is { } line)
        {
            Debug.WriteLine($"Openness bridge: {line}");
        }
    }

    public async ValueTask DisposeAsync()
    {
        var process = _process;
        _process = null;
        if (process is null)
        {
            return;
        }

        try
        {
            process.StandardInput.Close();
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (TimeoutException)
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
        }
        finally
        {
            process.Dispose();
        }
    }
}

internal sealed class BridgeRequest
{
    public string Operation { get; set; } = string.Empty;
    public int? PortalProcessId { get; set; }
    public string? ProjectPath { get; set; }
}

internal sealed class BridgeResponse
{
    public bool Success { get; set; }
    public string? Error { get; set; }
    public List<PortalTarget> Portals { get; set; } = new();
    public int? PortalProcessId { get; set; }
    public string? ProjectName { get; set; }
    public string? ProjectPath { get; set; }
    public string? HmiName { get; set; }
    public string? ConnectionName { get; set; }
    public bool? DisabledAtStartup { get; set; }
}

internal sealed class PortalTarget
{
    public int ProcessId { get; set; }
    public string? ProjectName { get; set; }
    public string? ProjectPath { get; set; }
    public string? Error { get; set; }
}
