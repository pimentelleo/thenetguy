using TheNetGuy.Core.Interop;
using TheNetGuy.Core.Models;

namespace TheNetGuy.Core.Services;

public sealed class ConnectionsService
{
    public Task<List<ActiveConnectionEntry>> GetActiveConnectionsAsync(CancellationToken ct = default)
        => Task.Run(IpHelperNative.GetAllConnections, ct);
}
