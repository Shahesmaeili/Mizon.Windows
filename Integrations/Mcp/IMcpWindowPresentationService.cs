using System.Threading;
using System.Threading.Tasks;
using Mizon.Windows.Mcp.Contracts;

namespace Mizon.Windows.Integrations.Mcp;

internal interface IMcpWindowPresentationService
{
    Task<McpResponse> ExecuteAsync(McpRequest request, CancellationToken cancellationToken);
}
