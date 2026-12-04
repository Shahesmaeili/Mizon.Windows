using System;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Mizon.Windows.Controls.TrackDetails;

// Keep the native dropdown button and expose the actual detached popup to UIA.
public sealed partial class AudioOutputMenuButton : DropDownButton
{
    public event EventHandler<bool>? ExpansionRequested;
    private bool _expanded;

    public AudioOutputMenuButton() => Click += (_, _) => RequestExpansion(!_expanded);

    private void RequestExpansion(bool value)
    {
        if (IsEnabled && value != _expanded) ExpansionRequested?.Invoke(this, value);
    }

    internal void SetExpanded(bool value)
    {
        if (_expanded == value) return;
        var old = _expanded;
        _expanded = value;
        if (FrameworkElementAutomationPeer.FromElement(this) is AudioOutputPeer peer)
            peer.RaisePropertyChangedEvent(ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty,
                ToState(old), ToState(value));
    }

    protected override void OnKeyDown(KeyRoutedEventArgs args)
    {
        if (args.Key == VirtualKey.F4 || (args.Key == VirtualKey.Down && args.KeyStatus.IsMenuKeyDown))
        {
            if (!args.KeyStatus.WasKeyDown) RequestExpansion(!_expanded);
            args.Handled = true;
            return;
        }
        base.OnKeyDown(args);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new AudioOutputPeer(this);
    private static ExpandCollapseState ToState(bool value) => value ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;

    private sealed partial class AudioOutputPeer(AudioOutputMenuButton button) : ButtonAutomationPeer(button), IExpandCollapseProvider
    {
        protected override object GetPatternCore(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.ExpandCollapse ? this : base.GetPatternCore(patternInterface);
        public ExpandCollapseState ExpandCollapseState => ToState(button._expanded);
        public void Expand() => button.RequestExpansion(true);
        public void Collapse() => button.RequestExpansion(false);
    }
}
