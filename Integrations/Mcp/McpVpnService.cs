using System;
using System.Threading;
using System.Threading.Tasks;
using Mizon.Windows.Mcp.Contracts;

namespace Mizon.Windows.Integrations.Mcp;

/// <summary>Uses the active VPN page's existing operations. Never creates a page, starts a tunnel or changes OS settings.</summary>
internal sealed class McpVpnService(Func<IMcpVpnPage?> getActivePage, Func<bool> hasSession) : IMcpVpnService, IDisposable
{
    private readonly CancellationTokenSource _lifetime = new();
    private bool _disposed;

    public async Task<McpResponse> ExecuteAsync(McpRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_disposed) return Unavailable();
        if (request.Operation is not ("get_vpn_state" or "set_vpn_particles" or "open_vpn_settings"))
            return new() { Code = "unsupported_operation", Message = "This VPN operation is not supported." };
        if (request.Form is not null || request.Page is not null || request.Language is not null
            || request.Appearance is not null || request.Navigation is not null || request.MusicHome is not null
            || request.FullScreen is not null
            || (request.Operation == "set_vpn_particles" ? request.Vpn?.Enabled is null : request.Vpn is not null))
            return new() { Code = "invalid_arguments", Message = "Use only the arguments declared by this VPN tool." };
        try
        {
            if (!hasSession()) return new() { Code = "requires_sign_in", Message = "Sign in to Mizon before using its VPN page." };
            if (getActivePage() is not { IsActive: true } page || page.Lifetime.IsCancellationRequested)
                return Unavailable();
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, page.Lifetime, _lifetime.Token);
            linked.Token.ThrowIfCancellationRequested();
            if (request.Operation != "get_vpn_state" && page.GetState().IsBusy)
                return new() { Code = "busy", Message = "The VPN page is already opening Windows settings." };
            linked.Token.ThrowIfCancellationRequested();
            var opened = true;
            if (request.Operation == "set_vpn_particles") page.SetParticlesEnabled(request.Vpn!.Enabled!.Value);
            else if (request.Operation == "open_vpn_settings")
                opened = await page.OpenWindowsSettingsAsync(linked.Token);
            linked.Token.ThrowIfCancellationRequested();
            // A completed launch cannot make data from an unloaded/replaced page current again.
            if (_disposed || !hasSession() || !page.IsActive || !ReferenceEquals(page, getActivePage())) return Unavailable();
            var state = page.GetState();
            linked.Token.ThrowIfCancellationRequested();
            if (_disposed || !hasSession() || !page.IsActive || !ReferenceEquals(page, getActivePage())) return Unavailable();
            // Only documented page codes cross the protocol boundary, never native error text.
            state = state with { LastErrorCode = SanitizeErrorCode(state.LastErrorCode) };
            var appliedNotSaved = request.Operation == "set_vpn_particles" && !state.IsPreferenceSaved;
            return new()
            {
                Success = opened, Code = appliedNotSaved ? "applied_not_saved" : opened ? "ok" : "launch_failed",
                Message = appliedNotSaved ? "The particle preference was applied for this session but could not be saved on this device."
                    : opened ? "The VPN page operation completed." : "Windows VPN settings could not be opened.",
                Vpn = state
            };
        }
        catch (OperationCanceledException) { throw; }
        catch (ObjectDisposedException) { return Unavailable(); }
        catch (Exception) { return new() { Code = "operation_failed", Message = "The VPN page operation could not be completed." }; }
    }

    private static McpResponse Unavailable() => new() { Code = "page_unavailable", Message = "Open the VPN page in Mizon first." };

    private static string? SanitizeErrorCode(string? code) => code switch
    {
        null or "" => null,
        "preference_save_failed" or "environment_unavailable" or "settings_timeout"
            or "settings_unavailable" or "settings_failed" or "operation_failed" => code,
        _ => "operation_failed"
    };

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _lifetime.Cancel();
        _lifetime.Dispose();
    }
}
