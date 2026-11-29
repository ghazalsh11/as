using System.Net;
using ABRESAN.Application.Common.Options;
using ABRESAN.Domain.Contracts;
using ABRESAN.Domain.Enums;
using Microsoft.Extensions.Options;

namespace ABRESAN.Infrastructure.Security;

/// <summary>
/// Evaluates factory network access policies against configured CIDRs and Trusted Reverse Proxies.
/// Never blindly trusts X-Forwarded-For unless the direct peer IP belongs to TrustedProxies.
/// </summary>
public sealed class NetworkAccessPolicyService : INetworkAccessPolicy
{
    private readonly NetworkPolicyOptions _options;
    private readonly List<IPNetwork> _trustedProxies;
    private readonly List<IPNetwork> _factoryLanNetworks;
    private readonly List<IPNetwork> _managerVpnNetworks;

    public NetworkAccessPolicyService(IOptions<NetworkPolicyOptions> options)
    {
        _options = options.Value;
        _trustedProxies = ParseNetworks(_options.TrustedProxies);
        _factoryLanNetworks = ParseNetworks(_options.FactoryLanCidrs);
        _managerVpnNetworks = ParseNetworks(_options.ManagerVpnCidrs);
    }

    public NetworkAccessEvaluation Evaluate(IPAddress? remoteIpAddress, string? forwardedForHeader)
    {
        if (remoteIpAddress is null)
        {
            return new NetworkAccessEvaluation(
                null,
                false,
                NetworkZone.PublicUntrusted,
                IsAllowedForStandardAttendance: false,
                IsAllowedForManagerRemoteAccess: false,
                ReasonCode: "REMOTE_IP_MISSING");
        }

        var normalizedRemote = NormalizeIp(remoteIpAddress);
        var isViaTrustedProxy = ContainsIp(_trustedProxies, normalizedRemote);
        var effectiveIp = normalizedRemote;

        if (isViaTrustedProxy && !string.IsNullOrWhiteSpace(forwardedForHeader))
        {
            // Walk right-to-left skipping trusted proxies to find the first untrusted client hop.
            var candidates = forwardedForHeader
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            for (var i = candidates.Length - 1; i >= 0; i--)
            {
                if (IPAddress.TryParse(candidates[i], out var parsed))
                {
                    var normalizedCandidate = NormalizeIp(parsed);
                    if (!ContainsIp(_trustedProxies, normalizedCandidate))
                    {
                        effectiveIp = normalizedCandidate;
                        break;
                    }
                }
            }
        }

        if (ContainsIp(_factoryLanNetworks, effectiveIp))
        {
            return new NetworkAccessEvaluation(
                effectiveIp,
                isViaTrustedProxy,
                NetworkZone.FactoryInternalNetwork,
                IsAllowedForStandardAttendance: true,
                IsAllowedForManagerRemoteAccess: true,
                ReasonCode: "FACTORY_LAN_VERIFIED");
        }

        if (ContainsIp(_managerVpnNetworks, effectiveIp))
        {
            return new NetworkAccessEvaluation(
                effectiveIp,
                isViaTrustedProxy,
                NetworkZone.TrustedVpnGateway,
                IsAllowedForStandardAttendance: !_options.EnforceFactoryLanForStandardAttendance,
                IsAllowedForManagerRemoteAccess: true,
                ReasonCode: "TRUSTED_VPN_GATEWAY");
        }

        return new NetworkAccessEvaluation(
            effectiveIp,
            isViaTrustedProxy,
            NetworkZone.PublicUntrusted,
            IsAllowedForStandardAttendance: !_options.EnforceFactoryLanForStandardAttendance,
            IsAllowedForManagerRemoteAccess: !_options.EnforceManagerNetworkPolicy,
            ReasonCode: "OUTSIDE_FACTORY_AND_VPN");
    }

    private static List<IPNetwork> ParseNetworks(IEnumerable<string> cidrs)
    {
        var list = new List<IPNetwork>();
        foreach (var raw in cidrs)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            if (IPNetwork.TryParse(raw.Trim(), out var network))
            {
                list.Add(network);
            }
            else if (IPAddress.TryParse(raw.Trim(), out var singleIp))
            {
                var normalized = NormalizeIp(singleIp);
                var prefixLength = normalized.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork ? 32 : 128;
                list.Add(new IPNetwork(normalized, prefixLength));
            }
        }

        return list;
    }

    private static bool ContainsIp(List<IPNetwork> networks, IPAddress ip)
    {
        foreach (var net in networks)
        {
            if (net.BaseAddress.AddressFamily == ip.AddressFamily && net.Contains(ip))
            {
                return true;
            }
        }

        return false;
    }

    private static IPAddress NormalizeIp(IPAddress address) =>
        address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
}
