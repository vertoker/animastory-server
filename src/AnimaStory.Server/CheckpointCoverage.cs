using System.Runtime.CompilerServices;
using Bit.Bcrdt;

[assembly: InternalsVisibleTo("CheckpointSmoke")]

internal static class CheckpointCoverage
{
    internal static bool Covers(BcrdtSnapshot persisted, BcrdtSnapshot captured)
    {
        if (!persisted.StateVector.IsSupersetOf(captured.StateVector)) return false;
        foreach (var (client, ranges) in captured.DeleteSet.Clients)
        {
            if (!persisted.DeleteSet.Clients.TryGetValue(client, out var saved)) return false;
            foreach (var range in ranges)
                if (!saved.Any(item => item.Clock <= range.Clock && item.End >= range.End)) return false;
        }
        return true;
    }
}
