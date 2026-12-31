using System;
using System.Threading;
using Mizon.Windows.Infrastructure.Localization;
using Mizon.Windows.Integrations.Taskbar;
using Mizon.Windows.Shared.Mvvm;
using Mizon.Windows.Mcp.Contracts;
using System.Globalization;

namespace Mizon.Windows.Integrations.Mcp;

public sealed class McpConnectionItemViewModel : ViewModelBase, IDisposable
{
    private McpAccessPolicy _policy = new();
    private CancellationTokenSource _authorization = new();
    private bool _allowRead = true;
    private bool _allowControl = true;
    private bool _allowSubmit;
    private bool _allowAppearanceRead;
    private bool _allowAppearanceControl;
    private bool _allowNavigationRead;
    private bool _allowNavigationControl;
    private bool _allowTaskbarRead;
    private bool _allowTaskbarControl;
    private bool _allowMusicHomeRead;
    private bool _allowMusicHomeControl;
    private bool _allowMusicHomeSubmit;
    private bool _allowPresenceRead;
    private bool _allowNearbyDevicesRead;
    private bool _allowDeviceSessionsRead;
    private bool _allowExplorerMenu;
    private bool _allowMusicRecognition;
    private bool _allowHeadsetControl;
    private bool _allowSpatialAudioControl;
    private bool _allowWindowRead;
    private bool _allowWindowControl;
    private bool _allowMessengerRead;
    private bool _allowMessengerControl;
    private bool _allowVpnRead;
    private bool _allowVpnControl;
    private bool _allowPersonProfileRead;
    private bool _allowPersonProfileControl;
    private bool _allowMusicDetailsRead;
    private bool _allowMusicDetailsControl;
    private bool _allowMusicDiscussionRead;
    private bool _allowMusicDiscussionControl;
    private bool _isBusy;
    private string _currentOperation = string.Empty;
    private DateTimeOffset? _lastActivity;
    private bool _disposed;
    private int _connectionCount;
    private int _activeOperations;
    private int _consentChanges;
    private bool _isRemembered;
    private long _consentRevision;

    internal McpConnectionItemViewModel(string name, string version, string? credentialId = null)
    {
        CredentialId = credentialId;
        Id = credentialId ?? Guid.NewGuid().ToString("N");
        Name = name;
        Version = version;
        var normalized = name.ToLowerInvariant();
        LogoPath = normalized.Contains("claude", StringComparison.Ordinal) ? "ms-appx:///Assets/Mcp/Claude.svg"
            : normalized.Contains("codex", StringComparison.Ordinal) || normalized.Contains("openai", StringComparison.Ordinal)
                ? "ms-appx:///Assets/Mcp/OpenAI.svg" : "ms-appx:///Assets/AppIcon/Square150x150Logo.png";
    }

    public string Id { get; }
    internal string? CredentialId { get; }
    public string Name { get; }
    public string Version { get; }
    public string LogoPath { get; }
    public string StatusCode => !IsConnected && !_isRemembered && _policy.Status == "pending" ? "disconnected" : _policy.Status;
    public string StatusText => Text(StatusCode switch
    {
        "approved" when !IsConnected && IsRemembered => "StatusApprovedOffline",
        "approved" => "StatusApproved", "denied" => "StatusDenied", "revoked" => "StatusRevoked",
        "disconnected" => "StatusDisconnected", _ => "StatusPending"
    });
    public bool IsConnected => _connectionCount > 0;
    public bool IsRemembered => _isRemembered;
    public bool IsSaving => _consentChanges > 0;
    public string GrantHelpText => Text(CredentialId is null ? "SessionScopeHint" : "ConsentScopeHint");
    public bool IsBusy => _isBusy;
    public bool IsWorking => IsBusy || IsSaving;
    public bool CanApprove => !IsSaving && IsConnected && StatusCode != "approved";
    public bool CanRevoke => !IsSaving && (IsRemembered || StatusCode == "approved");
    public string CurrentOperation => _currentOperation switch
    {
        "get_state" => Text("ReadState"), "open_page" => Text("OpenPage"),
        "set_form" => Text("FillForm"), "submit" => Text("SubmitForm"),
        "clear_form" => Text("ClearForm"), "retry_welcome" => Text("RetryWelcome"),
        "set_language" => Text("ChangeLanguage"), "get_appearance" => Text("ReadAppearance"),
        "set_appearance" => Text("ChangeAppearance"), "get_navigation" => Text("ReadNavigation"),
        "open_destination" => Text("OpenDestination"), "get_taskbar_pin_state" => Text("ReadTaskbarPin"),
        "request_taskbar_pin" => Text("RequestTaskbarPin"),
        "get_presence_state" => Text("ReadPresence"),
        "get_music_details" => Text("ReadMusicDetails"),
        "set_music_details" => Text("ChangeMusicDetails"),
        "set_headset_noise_cancellation" => Text("ChangeHeadsetNoiseCancellation"),
        "set_headset_spatial_audio" => Text("ChangeHeadsetSpatialAudio"),
        "get_music_discussion" => Text("PermissionMusicDiscussionRead"),
        "manage_music_discussion" => Text("PermissionMusicDiscussionControl"),
        "get_person_profile" => Text("ReadPersonProfile"),
        "set_person_following" => Text("ChangePersonFollow"),
        "load_person_tracks" or "open_person_track" => Text("BrowsePersonTracks"),
        "get_messenger_state" => Text("ReadMessenger"),
        "set_messenger_chat" => Text("ChangeMessenger"),
        "get_vpn_state" => Text("ReadVpn"),
        "set_vpn_particles" => Text("ChangeVpnParticles"),
        "open_vpn_settings" => Text("OpenVpnSettings"),
        "get_window_state" => Text("ReadWindow"),
        "set_fullscreen" => Text("ChangeWindow"),
        "get_music_home" => Text("ReadMusicHome"), "refresh_music_home" => Text("RefreshMusicHome"),
        "music_home_action" => Text("ControlMusicHome"), "music_home_submit" => Text("SubmitMusicHome"), _ => string.Empty
    };
    public string LastActivityText => _lastActivity?.ToLocalTime().ToString("g", CultureInfo.GetCultureInfo(LocalizationService.Current.LanguageTag)) ?? Text("NeverUsed");
    private DateTimeOffset ConnectedAt { get; } = DateTimeOffset.UtcNow;
    public string ConnectedAtText => ConnectedAt.ToLocalTime().ToString("g", CultureInfo.GetCultureInfo(LocalizationService.Current.LanguageTag));
    public bool AllowRead { get => _allowRead; set { if (CanApprove) SetField(ref _allowRead, value); } }
    public bool AllowControl
    {
        get => _allowControl;
        set
        {
            if (!CanApprove) return;
            SetField(ref _allowControl, value);
            if (!value) SetField(ref _allowSubmit, false, nameof(AllowSubmit));
        }
    }
    public bool AllowSubmit { get => _allowSubmit; set { if (CanApprove) SetField(ref _allowSubmit, AllowControl && value); } }
    public bool AllowAppearanceRead { get => _allowAppearanceRead; set { if (CanApprove) SetField(ref _allowAppearanceRead, value); } }
    public bool AllowAppearanceControl { get => _allowAppearanceControl; set { if (CanApprove) SetField(ref _allowAppearanceControl, value); } }
    public bool AllowNavigationRead { get => _allowNavigationRead; set { if (CanApprove) SetField(ref _allowNavigationRead, value); } }
    public bool AllowNavigationControl { get => _allowNavigationControl; set { if (CanApprove) SetField(ref _allowNavigationControl, value); } }
    public bool AllowTaskbarRead { get => _allowTaskbarRead; set { if (CanApprove) SetField(ref _allowTaskbarRead, value); } }
    public bool AllowTaskbarControl { get => _allowTaskbarControl; set { if (CanApprove) SetField(ref _allowTaskbarControl, value); } }
    public bool AllowPresenceRead { get => _allowPresenceRead; set { if (CanApprove) SetField(ref _allowPresenceRead, value); } }
    public bool AllowNearbyDevicesRead { get => _allowNearbyDevicesRead; set { if (CanApprove) SetField(ref _allowNearbyDevicesRead, value); } }
    public bool AllowDeviceSessionsRead { get => _allowDeviceSessionsRead; set { if (CanApprove) SetField(ref _allowDeviceSessionsRead, value); } }
    public bool AllowExplorerMenu { get => _allowExplorerMenu; set { if (CanApprove) SetField(ref _allowExplorerMenu, value); } }
    public bool AllowMusicRecognition { get => _allowMusicRecognition; set { if (CanApprove) SetField(ref _allowMusicRecognition, value); } }
    public bool AllowHeadsetControl { get => _allowHeadsetControl; set { if (CanApprove) SetField(ref _allowHeadsetControl, value); } }
    public bool AllowSpatialAudioControl { get => _allowSpatialAudioControl; set { if (CanApprove) SetField(ref _allowSpatialAudioControl, value); } }
    public bool AllowWindowRead { get => _allowWindowRead; set { if (CanApprove) SetField(ref _allowWindowRead, value); } }
    public bool AllowWindowControl { get => _allowWindowControl; set { if (CanApprove) SetField(ref _allowWindowControl, value); } }
    public bool AllowMessengerRead { get => _allowMessengerRead; set { if (CanApprove) SetField(ref _allowMessengerRead, value); } }
    public bool AllowMessengerControl { get => _allowMessengerControl; set { if (CanApprove) SetField(ref _allowMessengerControl, value); } }
    public bool AllowVpnRead { get => _allowVpnRead; set { if (CanApprove) SetField(ref _allowVpnRead, value); } }
    public bool AllowVpnControl { get => _allowVpnControl; set { if (CanApprove) SetField(ref _allowVpnControl, value); } }
    public bool AllowMusicDetailsRead { get => _allowMusicDetailsRead; set { if (CanApprove) SetField(ref _allowMusicDetailsRead, value); } }
    public bool AllowMusicDetailsControl { get => _allowMusicDetailsControl; set { if (CanApprove) SetField(ref _allowMusicDetailsControl, value); } }
    public bool AllowMusicDiscussionRead { get => _allowMusicDiscussionRead; set { if (CanApprove) SetField(ref _allowMusicDiscussionRead, value); } }
    public bool AllowMusicDiscussionControl { get => _allowMusicDiscussionControl; set { if (CanApprove) SetField(ref _allowMusicDiscussionControl, value); } }
    public bool AllowPersonProfileRead { get => _allowPersonProfileRead; set { if (CanApprove) SetField(ref _allowPersonProfileRead, value); } }
    public bool AllowPersonProfileControl { get => _allowPersonProfileControl; set { if (CanApprove) SetField(ref _allowPersonProfileControl, value); } }
    public bool AllowMusicHomeRead { get => _allowMusicHomeRead; set { if (CanApprove) SetField(ref _allowMusicHomeRead, value); } }
    public bool AllowMusicHomeControl
    {
        get => _allowMusicHomeControl;
        set
        {
            if (!CanApprove) return;
            SetField(ref _allowMusicHomeControl, value);
            if (!value) SetField(ref _allowMusicHomeSubmit, false, nameof(AllowMusicHomeSubmit));
        }
    }
    public bool AllowMusicHomeSubmit { get => _allowMusicHomeSubmit; set { if (CanApprove) SetField(ref _allowMusicHomeSubmit, AllowMusicHomeControl && value); } }
    internal CancellationToken AuthorizationToken => _authorization.Token;
    internal bool CanExecute(string operation) => !_disposed && IsConnected && _policy.CanExecute(operation);
    internal long ConsentRevision => _consentRevision;
    internal long BeginConsentChange() => ++_consentRevision;

    internal void Attach()
    {
        if (_disposed) return;
        if (_policy.Status == "disconnected") _policy = new();
        _connectionCount++;
        NotifyStatus();
    }

    internal void Detach()
    {
        if (_connectionCount > 0) _connectionCount--;
        // Closing one worker must not cancel the other workers or erase a saved
        // grant. Each pipe already cancels its own operation lifetime on EOF.
        if (!IsConnected && !IsRemembered)
        {
            _policy.Disconnect();
            CancelAuthorization();
        }
        NotifyStatus();
    }

    internal void Approve()
    {
        if (_disposed) return;
        if (!AllowControl) SetField(ref _allowSubmit, false, nameof(AllowSubmit));
        if (!AllowMusicHomeControl) SetField(ref _allowMusicHomeSubmit, false, nameof(AllowMusicHomeSubmit));
        if (_policy.Status == "disconnected") _policy = new();
        RenewAuthorization();
        _policy.Approve(AllowRead, AllowControl, AllowSubmit, AllowAppearanceRead, AllowAppearanceControl,
            AllowNavigationRead, AllowNavigationControl, AllowTaskbarRead, AllowTaskbarControl,
            AllowMusicHomeRead, AllowMusicHomeControl, AllowMusicHomeSubmit, AllowPresenceRead, AllowWindowRead, AllowWindowControl, AllowVpnRead, AllowVpnControl,
            AllowPersonProfileRead, AllowPersonProfileControl, AllowMusicDetailsRead, AllowMusicDetailsControl,
            AllowMusicDiscussionRead, AllowMusicDiscussionControl, AllowNearbyDevicesRead, AllowDeviceSessionsRead, AllowHeadsetControl, AllowSpatialAudioControl, AllowExplorerMenu, AllowMusicRecognition,
            AllowMessengerRead, AllowMessengerControl);
        NotifyStatus();
    }

    internal void RestoreGrant(McpRememberedGrant grant)
    {
        if (_disposed || grant.Id != CredentialId) return;
        SetField(ref _allowRead, grant.AllowRead, nameof(AllowRead));
        SetField(ref _allowControl, grant.AllowControl, nameof(AllowControl));
        SetField(ref _allowSubmit, grant.AllowControl && grant.AllowSubmit, nameof(AllowSubmit));
        SetField(ref _allowAppearanceRead, grant.AllowAppearanceRead, nameof(AllowAppearanceRead));
        SetField(ref _allowAppearanceControl, grant.AllowAppearanceControl, nameof(AllowAppearanceControl));
        SetField(ref _allowNavigationRead, grant.AllowNavigationRead, nameof(AllowNavigationRead));
        SetField(ref _allowNavigationControl, grant.AllowNavigationControl, nameof(AllowNavigationControl));
        SetField(ref _allowTaskbarRead, grant.AllowTaskbarRead, nameof(AllowTaskbarRead));
        SetField(ref _allowTaskbarControl, grant.AllowTaskbarControl, nameof(AllowTaskbarControl));
        SetField(ref _allowMusicHomeRead, grant.AllowMusicHomeRead, nameof(AllowMusicHomeRead));
        SetField(ref _allowPresenceRead, grant.AllowPresenceRead, nameof(AllowPresenceRead));
        SetField(ref _allowNearbyDevicesRead, grant.AllowNearbyDevicesRead, nameof(AllowNearbyDevicesRead));
        SetField(ref _allowDeviceSessionsRead, grant.AllowDeviceSessionsRead, nameof(AllowDeviceSessionsRead));
        SetField(ref _allowExplorerMenu, grant.AllowExplorerMenu, nameof(AllowExplorerMenu));
        SetField(ref _allowMusicRecognition, grant.AllowMusicRecognition, nameof(AllowMusicRecognition));
        SetField(ref _allowHeadsetControl, grant.AllowHeadsetControl, nameof(AllowHeadsetControl));
        SetField(ref _allowSpatialAudioControl, grant.AllowSpatialAudioControl, nameof(AllowSpatialAudioControl));
        SetField(ref _allowWindowRead, grant.AllowWindowRead, nameof(AllowWindowRead));
        SetField(ref _allowWindowControl, grant.AllowWindowControl, nameof(AllowWindowControl));
        SetField(ref _allowMessengerRead, grant.AllowMessengerRead, nameof(AllowMessengerRead));
        SetField(ref _allowMessengerControl, grant.AllowMessengerControl, nameof(AllowMessengerControl));
        SetField(ref _allowVpnRead, grant.AllowVpnRead, nameof(AllowVpnRead));
        SetField(ref _allowVpnControl, grant.AllowVpnControl, nameof(AllowVpnControl));
        SetField(ref _allowPersonProfileRead, grant.AllowPersonProfileRead, nameof(AllowPersonProfileRead));
        SetField(ref _allowPersonProfileControl, grant.AllowPersonProfileControl, nameof(AllowPersonProfileControl));
        SetField(ref _allowMusicDetailsRead, grant.AllowMusicDetailsRead, nameof(AllowMusicDetailsRead));
        SetField(ref _allowMusicDetailsControl, grant.AllowMusicDetailsControl, nameof(AllowMusicDetailsControl));
        SetField(ref _allowMusicDiscussionRead, grant.AllowMusicDiscussionRead, nameof(AllowMusicDiscussionRead));
        SetField(ref _allowMusicDiscussionControl, grant.AllowMusicDiscussionControl, nameof(AllowMusicDiscussionControl));
        SetField(ref _allowMusicHomeControl, grant.AllowMusicHomeControl, nameof(AllowMusicHomeControl));
        SetField(ref _allowMusicHomeSubmit, grant.AllowMusicHomeControl && grant.AllowMusicHomeSubmit, nameof(AllowMusicHomeSubmit));
        _isRemembered = true;
        Approve();
    }

    internal void ForgetGrant() { _isRemembered = false; NotifyStatus(); }
    internal void Suspend() => CancelAuthorization();
    internal void Resume() { if (_policy.Status == "approved") RenewAuthorization(); }
    private void RenewAuthorization()
    {
        _authorization.Cancel();
        _authorization.Dispose();
        _authorization = new();
    }

    internal void BeginSaving() { _consentChanges++; NotifyStatus(); }
    internal void EndSaving() { if (_consentChanges > 0) _consentChanges--; NotifyStatus(); }

    internal void Deny() { _policy.Deny(); CancelAuthorization(); NotifyStatus(); }
    internal void Revoke() { _policy.Revoke(); CancelAuthorization(); NotifyStatus(); }

    private void CancelAuthorization()
    {
        if (!_disposed) _authorization.Cancel();
    }

    internal void SetBusy(string? operation)
    {
        _lastActivity = DateTimeOffset.UtcNow;
        if (operation is not null) _activeOperations++;
        else if (_activeOperations > 0) _activeOperations--;
        SetField(ref _isBusy, _activeOperations > 0, nameof(IsBusy));
        if (operation is not null || _activeOperations == 0)
            SetField(ref _currentOperation, operation ?? string.Empty, nameof(CurrentOperation));
        OnPropertyChanged(nameof(LastActivityText));
        OnPropertyChanged(nameof(IsWorking));
    }

    internal McpConnectionStatus Snapshot() => new()
    {
        Id = Id, ClientName = Name, Status = StatusCode,
        IsConnected = IsConnected, IsRemembered = IsRemembered,
        AllowRead = _policy.AllowRead, AllowControl = _policy.AllowControl, AllowSubmit = _policy.AllowSubmit,
        AllowAppearanceRead = _policy.AllowAppearanceRead, AllowAppearanceControl = _policy.AllowAppearanceControl,
        AllowNavigationRead = _policy.AllowNavigationRead, AllowNavigationControl = _policy.AllowNavigationControl,
        AllowTaskbarRead = _policy.AllowTaskbarRead, AllowTaskbarControl = _policy.AllowTaskbarControl,
        AllowMusicHomeRead = _policy.AllowMusicHomeRead, AllowMusicHomeControl = _policy.AllowMusicHomeControl,
        AllowMusicHomeSubmit = _policy.AllowMusicHomeSubmit,
        AllowPresenceRead = _policy.AllowPresenceRead,
        AllowNearbyDevicesRead = _policy.AllowNearbyDevicesRead,
        AllowDeviceSessionsRead = _policy.AllowDeviceSessionsRead,
        AllowExplorerMenu = _policy.AllowExplorerMenu,
        AllowMusicRecognition = _policy.AllowMusicRecognition,
        AllowHeadsetControl = _policy.AllowHeadsetControl,
        AllowSpatialAudioControl = _policy.AllowSpatialAudioControl,
        AllowWindowRead = _policy.AllowWindowRead, AllowWindowControl = _policy.AllowWindowControl,
        AllowMessengerRead = _policy.AllowMessengerRead, AllowMessengerControl = _policy.AllowMessengerControl,
        AllowVpnRead = _policy.AllowVpnRead, AllowVpnControl = _policy.AllowVpnControl,
        AllowPersonProfileRead = _policy.AllowPersonProfileRead, AllowPersonProfileControl = _policy.AllowPersonProfileControl,
        AllowMusicDetailsRead = _policy.AllowMusicDetailsRead, AllowMusicDetailsControl = _policy.AllowMusicDetailsControl,
        AllowMusicDiscussionRead = _policy.AllowMusicDiscussionRead, AllowMusicDiscussionControl = _policy.AllowMusicDiscussionControl
    };

    internal void RefreshLocalization()
    {
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(LastActivityText));
        OnPropertyChanged(nameof(ConnectedAtText));
        OnPropertyChanged(nameof(CurrentOperation));
        OnPropertyChanged(nameof(GrantHelpText));
    }

    private static string Text(string key) => LocalizationService.Current.GetString("Mcp/" + key);
    private void NotifyStatus()
    {
        OnPropertyChanged(nameof(StatusCode)); OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(IsConnected)); OnPropertyChanged(nameof(CanApprove)); OnPropertyChanged(nameof(CanRevoke));
        OnPropertyChanged(nameof(IsRemembered)); OnPropertyChanged(nameof(IsSaving));
        OnPropertyChanged(nameof(IsWorking));
    }
    public void Dispose()
    {
        if (_disposed) return;
        _connectionCount = 0;
        _policy.Disconnect();
        CancelAuthorization();
        _disposed = true;
        _authorization.Dispose();
    }
}
