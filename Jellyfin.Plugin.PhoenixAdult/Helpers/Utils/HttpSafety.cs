using System;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

namespace PhoenixAdult.Helpers.Utils
{
    /// <summary>
    /// Host and address checks shared by referer rules and the anonymous image proxy.
    /// </summary>
    internal static class HttpSafety
    {
        private static bool AllowFakeIpDns => Plugin.Instance?.Configuration?.AllowFakeIpDns == true;

        internal static bool TryGetHttpUri(string url, out Uri uri)
        {
            uri = null;
            if (!Uri.TryCreate(url, UriKind.Absolute, out var candidate)
                || (candidate.Scheme != Uri.UriSchemeHttp && candidate.Scheme != Uri.UriSchemeHttps)
                || string.IsNullOrEmpty(candidate.Host)
                || !string.IsNullOrEmpty(candidate.UserInfo))
            {
                return false;
            }

            uri = candidate;
            return true;
        }

        internal static bool HostMatches(Uri uri, string ruleHost)
        {
            if (uri == null || string.IsNullOrWhiteSpace(ruleHost))
            {
                return false;
            }

            var expected = NormalizeHost(ruleHost);
            if (expected.Length == 0 || expected.IndexOf('/') >= 0 || expected.IndexOf('@') >= 0)
            {
                return false;
            }

            var actual = NormalizeHost(uri.Host);
            if (actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return !IPAddress.TryParse(expected, out _)
                && actual.EndsWith("." + expected, StringComparison.OrdinalIgnoreCase);
        }

        internal static bool IsPublicAddress(IPAddress address)
            => IsPublicAddress(address, AllowFakeIpDns);

        /// <summary>
        /// Whether the address may be contacted by the server-side proxy.
        /// The fake-IP DNS range is accepted only when the configuration allows it: a LAN DNS
        /// with policy routing answers every host with 198.18.x, which would fail all image downloads.
        /// </summary>
        /// <param name="address">Address to classify.</param>
        /// <param name="allowFakeIpDns">Whether 198.18.0.0/15 counts as public.</param>
        /// <returns>True when the address may be contacted.</returns>
        internal static bool IsPublicAddress(IPAddress address, bool allowFakeIpDns)
        {
            if (address.IsIPv4MappedToIPv6)
            {
                address = address.MapToIPv4();
            }

            var bytes = address.GetAddressBytes();
            if (bytes.Length == 16)
            {
                return IsPublicIpv6Address(bytes);
            }

            var first = bytes[0];
            var second = bytes[1];

            if (allowFakeIpDns && first == 198 && (second == 18 || second == 19))
            {
                return true;
            }

            // Carrier-grade NAT, documentation, benchmarking, multicast and reserved ranges
            // are not valid origins for a server-side anonymous proxy.
            return !((first == 0)
                || (first == 10)
                || (first == 100 && second >= 64 && second <= 127)
                || (first == 127)
                || (first == 169 && second == 254)
                || (first == 172 && second >= 16 && second <= 31)
                || (first == 192 && second == 0 && (bytes[2] == 0 || bytes[2] == 2))
                || (first == 192 && second == 168)
                || (first == 198 && (second == 18 || second == 19 || (second == 51 && bytes[2] == 100)))
                || (first == 203 && second == 0 && bytes[2] == 113)
                || (first >= 224));
        }

        internal static Task ValidatePublicUriAsync(Uri uri, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!TryGetHttpUri(uri.AbsoluteUri, out var validated))
            {
                throw new UnsafeUrlException("Only absolute HTTP(S) URLs without user information are allowed.");
            }

            return ResolvePublicAddressAsync(validated.Host, cancellationToken);
        }

        internal static async Task<IPAddress> ResolvePublicAddressAsync(string host, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var normalizedHost = NormalizeHost(host);
            if (normalizedHost.Equals("localhost", StringComparison.OrdinalIgnoreCase)
                || normalizedHost.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase))
            {
                throw new UnsafeUrlException($"Host '{normalizedHost}' is not public.");
            }

            if (TryParseAddress(normalizedHost, out var literalAddress))
            {
                if (!IsPublicAddress(literalAddress))
                {
                    throw new UnsafeUrlException($"Host '{normalizedHost}' is not public.");
                }

                return literalAddress;
            }

            IPAddress[] addresses;
            try
            {
                addresses = await Dns.GetHostAddressesAsync(normalizedHost, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception e)
            {
                throw new UnsafeUrlException($"Host '{normalizedHost}' could not be resolved.", e);
            }

            if (addresses.Length == 0 || addresses.Any(address => !IsPublicAddress(address)))
            {
                throw new UnsafeUrlException($"Host '{normalizedHost}' resolves to a non-public address.");
            }

            return addresses[0];
        }

        private static bool IsPublicIpv6Address(byte[] bytes)
        {
            var first = bytes[0];
            var second = bytes[1];

            if (first == 0xFF
                || (first == 0xFE && (second & 0xC0) == 0x80)
                || (first == 0xFE && (second & 0xC0) == 0xC0)
                || (first & 0xFE) == 0xFC)
            {
                return false;
            }

            // ::/128, ::1/128 and the deprecated IPv4-compatible ::/96 block.
            if (bytes.Take(12).All(value => value == 0))
            {
                return false;
            }

            // Documentation and discard-only ranges.
            if ((first == 0x20 && second == 0x01 && bytes[2] == 0x0D && bytes[3] == 0xB8)
                || (first == 0x01 && second == 0x00 && bytes.Skip(2).Take(6).All(value => value == 0)))
            {
                return false;
            }

            // The well-known NAT64 prefix can embed a private IPv4 destination.
            if (first == 0x00 && second == 0x64 && bytes[2] == 0xFF && bytes[3] == 0x9B)
            {
                if (bytes.Skip(4).Take(4).Any(value => value != 0)
                    || bytes.Skip(8).Take(4).Any(value => value != 0))
                {
                    return false;
                }

                return IsPublicAddress(new IPAddress(bytes.Skip(12).ToArray()));
            }

            return true;
        }

        private static string NormalizeHost(string host)
            => host.Trim().Trim('[', ']').TrimEnd('.');

        private static bool TryParseAddress(string host, out IPAddress address)
            => IPAddress.TryParse(host.Trim('[', ']'), out address);
    }
}
