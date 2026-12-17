using System.Collections.ObjectModel;
using System.Linq;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Mizon.API;
using Mizon.Windows.Infrastructure.Localization;
using Mizon.Windows.Mcp.Contracts;
using Windows.System;

namespace Mizon.Windows.Shell.Search;

public sealed partial class MusicRecognitionPanel : UserControl
{
    private readonly ObservableCollection<RecognitionTrackRow> _rows = [];
    private CancellationTokenSource? _active;
    private TaskCompletionSource? _sessionEnded;
    private bool _humming;
    private int _presentationGeneration;
    private CancellationTokenSource? _finishCapture;
    private Window? _window;
    private string? _status;
    private RecognitionCaptureMode _mode;
    internal event Action<RecognitionTrackRow>? ResultChosen;
    internal event Action? DismissRequested;
    internal event Action<RecognitionLevelMeter?>? CaptureMeterChanged;

    public MusicRecognitionPanel()
    {
        InitializeComponent();
        Results.ItemsSource = _rows;
        Unloaded += (_, _) => EndPresentation();
    }

    private static string Text(string key) => LocalizationService.Current.GetString("MusicRecognition/" + key);

    internal async Task StartAsync(RecognitionCaptureMode mode, bool humming = false)
    {
        EndPresentation();
        _rows.Clear();
        Results.Visibility = Visibility.Collapsed;
        var active = new CancellationTokenSource(TimeSpan.FromSeconds(16));
        using var finish = new CancellationTokenSource();
        var sessionEnded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _sessionEnded = sessionEnded;
        _active = active;
        _humming = humming;
        _finishCapture = finish;
        _mode = mode;
        var token = active.Token;
        MusicRecognitionMcpSession.Current.Begin(this, CancelFromMcp);
        _window = App.MainMizonWindow;
        if (_window is not null)
            _window.Activated += Window_Activated;

        var localization = LocalizationService.Current;
        FlowDirection = localization.FlowDirection;
        FontFamily = localization.TextFontFamily;
        AutomationProperties.SetName(StopButton, Text("Stop"));
        ToolTipService.SetToolTip(StopButton, Text("Stop"));
        AutomationProperties.SetName(Results, Text("Results"));
        HumButton.Content = Text("Hum");
        HumButton.IsEnabled = !humming;
        SetStatus("connecting", busy: true);
        var canRecord = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var outcome = new CaptureOutcome();
        var meter = new RecognitionLevelMeter();
        CaptureMeterChanged?.Invoke(meter);

        try
        {
            var socket = ((App)Application.Current).Services.GetRequiredService<Lazy<MizonSocket>>().Value;
            var updates = humming
                ? socket.RecognizeMelodyAsync(CaptureAsync(
                    MicrophoneFingerprintCapture.ReadMelodyAsync(canRecord.Task, meter, finish.Token, token), outcome, token), token)
                : socket.RecognizeMusicAsync(CaptureAsync(
                    MicrophoneFingerprintCapture.ReadAsync(canRecord.Task, meter, finish.Token, token), outcome, token), token);
            await foreach (var update in updates)
            {
                if (_active != active)
                    break;
                if (update.Status == "listening")
                    canRecord.TrySetResult();
                Populate(update.Matches);
                var status = outcome.IsFailed ? "microphone_unavailable" : update.Status;
                SetStatus(status, status is "listening" or "searching");
                if (humming && status == "listening")
                    StatusText.Text = Text("HumListening");
                if (status is not ("listening" or "searching"))
                    break;
            }
            if (_active == active && _status is ("connecting" or "listening" or "searching"))
                SetStatus(outcome.IsFailed ? "microphone_unavailable" : _rows.Count > 0 ? "completed" : "connection_failed");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (_active == active && _status != "cancelled")
                SetStatus(outcome.IsFailed ? "microphone_unavailable" : _rows.Count > 0 ? "completed" : "connection_failed");
        }
        catch (Exception)
        {
            if (_active == active && _status != "cancelled")
                SetStatus(outcome.IsFailed ? "microphone_unavailable" : "connection_failed");
        }
        finally
        {
            await active.CancelAsync();
            if (_active == active)
            {
                _active = null;
                _finishCapture = null;
                HumButton.IsEnabled = true;
                CaptureMeterChanged?.Invoke(null);
                DetachWindow();
            }
            active.Dispose();
            sessionEnded.TrySetResult();
        }
    }

    private static async IAsyncEnumerable<T> CaptureAsync<T>(IAsyncEnumerable<T> input, CaptureOutcome outcome,
        [EnumeratorCancellation] CancellationToken token)
    {
        await using var reader = input.GetAsyncEnumerator(token);
        while (true)
        {
            try
            {
                if (!await reader.MoveNextAsync().ConfigureAwait(false))
                    break;
            }
            catch (Exception) when (!token.IsCancellationRequested)
            {
                outcome.Fail();
                break;
            }
            yield return reader.Current;
        }
    }

    private async void Hum_Click(object sender, RoutedEventArgs args)
    {
        HumButton.IsEnabled = false;
        int generation = _presentationGeneration;
        if (_active is { IsCancellationRequested: false } active && _sessionEnded is { } ended)
        {
            await active.CancelAsync();
            await ended.Task;
        }
        if (generation != _presentationGeneration || !IsLoaded)
            return;
        var recording = StartAsync(RecognitionCaptureMode.HandsFree, humming: true);
        FocusPrimary();
        await recording;
    }

    internal void FocusPrimary() => StopButton.Focus(FocusState.Programmatic);

    internal void SetLocked()
    {
        if (_active is null || _mode != RecognitionCaptureMode.Holding)
            return;
        _mode = RecognitionCaptureMode.Locked;
        RefreshStatus();
    }

    internal void FinishCapture()
    {
        if (_finishCapture is not { IsCancellationRequested: false } finish || _active is null)
            return;
        _mode = RecognitionCaptureMode.Finishing;
        finish.Cancel();
        CaptureMeterChanged?.Invoke(null);
        RefreshStatus();
    }

    private void RefreshStatus()
    {
        if (_status is { } status)
            SetStatus(status, Progress.IsActive);
    }

    private void Populate(AudioRecognitionTrack[] matches)
    {
        var index = 0;
        foreach (var match in matches)
        {
            var target = new RecognitionTrackRow(match.MusicPublicId, match.Title, match.PersianTitle, match.Artist, match.PositionMilliseconds);
            if (index >= _rows.Count)
                _rows.Add(target);
            else if (_rows[index] != target)
            {
                var old = _rows.IndexOf(target);
                if (old >= 0)
                    _rows.Move(old, index);
                else
                    _rows.Insert(index, target);
            }
            index++;
        }
        while (_rows.Count > index)
            _rows.RemoveAt(_rows.Count - 1);

        Results.Visibility = _rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SetStatus(string status, bool busy = false)
    {
        var message = busy && _mode == RecognitionCaptureMode.Finishing
            ? Text("Finishing")
            : busy && _mode == RecognitionCaptureMode.Locked && _rows.Count == 0
            ? Text("Locked")
            : status == "searching" && _rows.Count != 0
            ? LocalizationService.Current.Format("MusicRecognition/SearchingResults", _rows.Count)
            : Text(status switch
            {
                "connecting" => "Connecting",
                "listening" => "Listening",
                "searching" => "Searching",
                "completed" => "Completed",
                "no_match" => "NoMatch",
                "index_unavailable" => "IndexUnavailable",
                "busy" => "Busy",
                "microphone_unavailable" => "MicrophoneUnavailable",
                "cancelled" => "Cancelled",
                _ => "ConnectionFailed",
            });
        if (!string.Equals(StatusText.Text, message, StringComparison.Ordinal))
        {
            StatusText.Text = message;
            if (FrameworkElementAutomationPeer.FromElement(StatusText) is AutomationPeer peer)
                peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
        if (_status != status)
        {
            _status = status;
            Progress.IsActive = busy;
            Progress.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        }
        // The same native button becomes Close when capture ends. Its focus stays intact.
        var canStop = busy && _mode != RecognitionCaptureMode.Finishing;
        var symbol = canStop ? Symbol.Stop : Symbol.Cancel;
        if (StopButton.Content is SymbolIcon icon && icon.Symbol != symbol)
            icon.Symbol = symbol;
        var label = Text(canStop ? "Stop" : "Close");
        if (AutomationProperties.GetName(StopButton) != label)
        {
            ToolTipService.SetToolTip(StopButton, label);
            AutomationProperties.SetName(StopButton, label);
        }

        var mode = busy ? _mode switch
        {
            RecognitionCaptureMode.Holding => "hold",
            RecognitionCaptureMode.Locked => "locked",
            RecognitionCaptureMode.Finishing => "finishing",
            _ => "hands_free",
        } : "inactive";
        MusicRecognitionMcpSession.Current.Update(this, status, busy, _rows.Select(row => row.PublicId).ToArray(), mode,
            _humming ? "humming" : "recording", _rows.Select(row => row.PositionMilliseconds).ToArray());
    }

    private void Stop_Click(object sender, RoutedEventArgs args)
    {
        if (_active is { IsCancellationRequested: false } && Progress.IsActive && _mode != RecognitionCaptureMode.Finishing)
            FinishCapture();
        else
            DismissRequested?.Invoke();
    }

    private void CancelFromMcp()
    {
        if (_active is not { IsCancellationRequested: false } active || !Progress.IsActive)
            return;
        SetStatus("cancelled");
        CaptureMeterChanged?.Invoke(null);
        active.Cancel();
    }

    private void Result_Click(object sender, ItemClickEventArgs args)
    {
        if (args.ClickedItem is RecognitionTrackRow track)
            ResultChosen?.Invoke(track);
    }

    private void Panel_KeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.OriginalKey is not (VirtualKey.GamepadB or VirtualKey.NavigationCancel or VirtualKey.Escape))
            return;
        args.Handled = true;
        DismissRequested?.Invoke();
    }

    private void Window_Activated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState == WindowActivationState.Deactivated)
            DismissRequested?.Invoke();
    }

    internal void EndPresentation()
    {
        _presentationGeneration++;
        var active = _active;
        _active = null;
        _finishCapture = null;
        active?.Cancel();
        CaptureMeterChanged?.Invoke(null);
        DetachWindow();
        MusicRecognitionMcpSession.Current.End(this);
    }

    private void DetachWindow()
    {
        if (_window is not null)
            _window.Activated -= Window_Activated;
        _window = null;
    }

    private sealed class CaptureOutcome
    {
        private int _failed;
        public bool IsFailed => Volatile.Read(ref _failed) != 0;
        public void Fail() => Interlocked.Exchange(ref _failed, 1);
    }
}

public sealed record RecognitionTrackRow(Guid PublicId, string OriginalTitle, string? PersianTitle, string? Artist, int PositionMilliseconds)
{
    public string TimeLabel => TimeSpan.FromMilliseconds(PositionMilliseconds).ToString(@"m\:ss");
    public string Title => LocalizationService.Current.IsPersian
        && !string.IsNullOrWhiteSpace(PersianTitle) ? PersianTitle : OriginalTitle;
}
