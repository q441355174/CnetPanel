using System.Net;

namespace CnetPanel.Supervisor.Daemon.Control;

public enum DnsRecordType
{
    A,
    Aaaa,
}

public sealed record DnsRecordUpdate(string Domain, string ResourceRecord, DnsRecordType Type, string Address, int Ttl);

public interface IDnsProvider
{
    Task UpsertAsync(DnsRecordUpdate update, CancellationToken cancellationToken);
}

public interface IPublicIpProbe
{
    Task<IPAddress?> GetAddressAsync(AddressFamilyKind addressFamily, CancellationToken cancellationToken);
}

public enum AddressFamilyKind
{
    IPv4,
    IPv6,
}

public sealed record PublicIpDetection(IPAddress? IPv4, IPAddress? IPv6)
{
    public bool IsCgnatSuspected => IPv4 is not null && IsCarrierGradeNat(IPv4);

    private static bool IsCarrierGradeNat(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        return bytes.Length == 4 && bytes[0] == 100 && bytes[1] is >= 64 and <= 127;
    }
}

public sealed class DdnsSyncService(IReadOnlyList<IPublicIpProbe> probes, IDnsProvider provider)
{
    public async Task<PublicIpDetection> DetectAsync(CancellationToken cancellationToken)
    {
        var ipv4 = await FindMajorityAsync(AddressFamilyKind.IPv4, cancellationToken).ConfigureAwait(false);
        var ipv6 = await FindMajorityAsync(AddressFamilyKind.IPv6, cancellationToken).ConfigureAwait(false);
        return new PublicIpDetection(ipv4, ipv6);
    }

    public async Task<bool> SynchronizeAsync(DdnsSyncRequest request, string? previousAddress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var detected = await DetectAsync(cancellationToken).ConfigureAwait(false);
        var address = request.Type == DnsRecordType.A ? detected.IPv4 : detected.IPv6;
        if (address is null || string.Equals(address.ToString(), previousAddress, StringComparison.Ordinal))
        {
            return false;
        }

        await provider.UpsertAsync(new DnsRecordUpdate(request.Domain, request.ResourceRecord, request.Type, address.ToString(), request.Ttl), cancellationToken).ConfigureAwait(false);
        return true;
    }

    private async Task<IPAddress?> FindMajorityAsync(AddressFamilyKind addressFamily, CancellationToken cancellationToken)
    {
        var results = await Task.WhenAll(probes.Select(probe => probe.GetAddressAsync(addressFamily, cancellationToken))).ConfigureAwait(false);
        return results.Where(address => address is not null)
            .GroupBy(address => address!, IPAddressComparer.Instance)
            .OrderByDescending(group => group.Count())
            .ThenBy(group => group.Key.ToString(), StringComparer.Ordinal)
            .Where(group => group.Count() >= 2 || probes.Count == 1)
            .Select(group => group.Key)
            .FirstOrDefault();
    }

    private sealed class IPAddressComparer : IEqualityComparer<IPAddress>
    {
        public static IPAddressComparer Instance { get; } = new();

        public bool Equals(IPAddress? x, IPAddress? y) => x?.Equals(y) ?? y is null;

        public int GetHashCode(IPAddress obj) => obj.GetHashCode();
    }
}

public sealed record DdnsSyncRequest
{
    public DdnsSyncRequest(string domain, string resourceRecord, DnsRecordType type, int ttl)
    {
        if (string.IsNullOrWhiteSpace(domain) || string.IsNullOrWhiteSpace(resourceRecord) || ttl is < 60 or > 86400)
        {
            throw new ArgumentException("DDNS synchronization request is invalid.");
        }

        Domain = domain;
        ResourceRecord = resourceRecord;
        Type = type;
        Ttl = ttl;
    }

    public string Domain { get; }

    public string ResourceRecord { get; }

    public DnsRecordType Type { get; }

    public int Ttl { get; }
}
