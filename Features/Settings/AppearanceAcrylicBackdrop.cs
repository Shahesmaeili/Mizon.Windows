using System;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace Mizon.Windows.Features.Settings;

// DesktopAcrylicBackdrop has no Kind selector. Keep the prior glass defaults,
// using the native controller and configuration with deterministic cleanup.
internal sealed partial class AppearanceAcrylicBackdrop(DesktopAcrylicKind kind, bool keepInputActive = false) : SystemBackdrop, IDisposable
{
    private DesktopAcrylicController? _controller;
    private SystemBackdropConfiguration? _alwaysActiveConfiguration;
    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop target, XamlRoot xamlRoot)
    {
        base.OnTargetConnected(target, xamlRoot);
        Dispose();
        var controller = new DesktopAcrylicController { Kind = kind };
        try
        {
            controller.SetSystemBackdropConfiguration(GetConfiguration(target, xamlRoot));
            controller.AddSystemBackdropTarget(target);
            _controller = controller;
        }
        catch
        {
            controller.Dispose();
            throw;
        }
    }
    protected override void OnDefaultSystemBackdropConfigurationChanged(ICompositionSupportsSystemBackdrop target, XamlRoot xamlRoot)
    {
        base.OnDefaultSystemBackdropConfigurationChanged(target, xamlRoot);
        _controller?.SetSystemBackdropConfiguration(GetConfiguration(target, xamlRoot));
    }
    private SystemBackdropConfiguration GetConfiguration(ICompositionSupportsSystemBackdrop target, XamlRoot root)
    {
        var native = GetDefaultSystemBackdropConfiguration(target, root);
        if (!keepInputActive) return native;

        // WinUI owns and updates its default configuration when focus changes.
        // Keep a separate configuration so only this window keeps its glass.
        var configuration = _alwaysActiveConfiguration ??= new() { IsInputActive = true };
        configuration.Theme = native.Theme;
        configuration.IsHighContrast = native.IsHighContrast;
        configuration.HighContrastBackgroundColor = native.HighContrastBackgroundColor;
        return configuration;
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop target)
    {
        Dispose();
        base.OnTargetDisconnected(target);
    }
    public void Dispose()
    {
        _controller?.Dispose();
        _controller = null;
        _alwaysActiveConfiguration = null;
    }
}
