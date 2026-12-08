using System;
using System.Threading;
using System.Threading.Tasks;
using Mizon.Windows.Integrations.Explorer;
using Mizon.Windows.Shell.Navigation;
using System.Linq;
using Mizon.Windows.Mcp.Contracts;

namespace Mizon.Windows.Integrations.Mcp;

internal sealed class McpExplorerMenuService(Func<ExplorerMenuSnapshot?> read,
    Func<AppActivationRequest, CancellationToken, Task<AppNavigationOutcome>> open)
{
    internal async Task<McpResponse> ExecuteAsync(McpRequest request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var menu = read();
        if (menu is null)
            return new() { Code = "menu_unavailable", Message = "The signed-in account has no current Explorer menu." };
        if (request.Operation == "get_explorer_menu")
            return new()
            {
                Success = true, Code = "explorer_menu", Message = "Current Mizon entries in Windows Explorer.",
                ExplorerMenu = new(menu.Language, menu.Items.Select(item =>
                    new McpExplorerMenuItem(item.Key, item.Title, item.Route, item.Logo)).ToArray())
            };
        if (request.Operation != "open_explorer_menu_item" || !ExplorerMenuSnapshot.IsKey(request.ExplorerMenuItemKey))
            return new() { Code = "invalid_arguments", Message = "Supply a listed Explorer menu item key." };
        if (menu.Find(request.ExplorerMenuItemKey) is not { } entry ||
            !ExplorerMenuSnapshot.TryGetDestination(entry.Route, out var destination))
            return new() { Code = "item_unavailable", Message = "This item is absent from the current Explorer menu." };
        var result = await open(destination, token);
        token.ThrowIfCancellationRequested();
        return new() { Success = result.Success, Code = result.Code, Message = result.Message };
    }
}
