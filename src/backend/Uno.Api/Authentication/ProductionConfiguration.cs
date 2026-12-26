using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Configuration;

namespace Uno.Api.Authentication;

public static class ProductionConfiguration
{
    public static bool IsTrustedProxyAddress(string? value)
    {
        if (!System.Net.IPAddress.TryParse(value, out var ip)) return false;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (ip.Equals(System.Net.IPAddress.Any) || ip.Equals(System.Net.IPAddress.IPv6Any) || ip.IsIPv6Multicast) return false;
        var bytes = ip.GetAddressBytes();
        return bytes.Length != 4 || (bytes[0] != 0 && bytes[0] < 224);
    }

    public static void Validate(IConfiguration config)
    {
        string Required(string name) => !string.IsNullOrWhiteSpace(config[name])
            ? config[name]! : throw new InvalidOperationException(name + " is required in production.");
        static bool SecureOrigin(string value) => Uri.TryCreate(value, UriKind.Absolute, out var uri)
            && uri.Scheme == Uri.UriSchemeHttps && !uri.IsLoopback && uri.UserInfo.Length == 0
            && uri.AbsolutePath == "/" && uri.Query.Length == 0 && uri.Fragment.Length == 0;
        var connection = new Npgsql.NpgsqlConnectionStringBuilder(Required("ConnectionStrings:DefaultConnection"));
        if (connection.SslMode != Npgsql.SslMode.VerifyFull)
            throw new InvalidOperationException("Production database TLS must use VerifyFull.");
        if (string.IsNullOrWhiteSpace(connection.Username) || connection.Username.Split('.')[0].ToLowerInvariant() is "postgres" or "service_role" or "supabase_admin")
            throw new InvalidOperationException("Use a dedicated database runtime login.");
        // Existing production deployments default to the lower-cost shared mode.
        // Set the mode explicitly in deployment configuration for operational clarity.
        var anchorMode = config["Security:CheckpointAnchorMode"];
        if (string.IsNullOrWhiteSpace(anchorMode)) anchorMode = "SharedDatabase";
        if (!anchorMode.Equals("SharedDatabase", StringComparison.OrdinalIgnoreCase) &&
            !anchorMode.Equals("IndependentDatabase", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Security:CheckpointAnchorMode must be SharedDatabase or IndependentDatabase.");
        var anchorValue = config["Security:AnchorConnectionString"];
        if (anchorMode.Equals("IndependentDatabase", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(anchorValue))
                throw new InvalidOperationException("Security:AnchorConnectionString is required when checkpoint anchor mode is IndependentDatabase.");
            var anchor = new Npgsql.NpgsqlConnectionStringBuilder(anchorValue);
            if (anchor.SslMode != Npgsql.SslMode.VerifyFull ||
                string.IsNullOrWhiteSpace(anchor.Host) ||
                string.Equals(anchor.Host,connection.Host,StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Independent checkpoint anchor must use VerifyFull TLS on a distinct database host.");
            if (string.IsNullOrWhiteSpace(anchor.Username) ||
                anchor.Username.Split('.')[0].ToLowerInvariant() is "postgres" or "service_role" or "supabase_admin")
                throw new InvalidOperationException("Use a dedicated least-privilege login for the independent checkpoint anchor.");
        }
        else if (!string.IsNullOrWhiteSpace(anchorValue))
            throw new InvalidOperationException("Remove Security:AnchorConnectionString while checkpoint anchor mode is SharedDatabase.");
        var hosts = Required("AllowedHosts").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (hosts.Length == 0 || hosts.Any(h => h.Contains('*') || Uri.CheckHostName(h) != UriHostNameType.Dns))
            throw new InvalidOperationException("AllowedHosts must list explicit DNS host names.");
        foreach (var proxy in config.GetSection("Security:TrustedProxies").GetChildren())
            if (!IsTrustedProxyAddress(proxy.Value))
                throw new InvalidOperationException("Trusted proxies must be explicit IP addresses.");
        if (System.Text.Encoding.UTF8.GetByteCount(Required("Jwt:SigningKey")) < 32)
            throw new InvalidOperationException("Jwt:SigningKey must contain at least 32 bytes.");
        var checkpoint = Required("Security:CheckpointKey");
        if (!Convert.TryFromBase64String(checkpoint, new byte[32], out var length) || length != 32)
            throw new InvalidOperationException("Security:CheckpointKey must encode 32 bytes.");
        Required("Email:BrevoApiKey");
        if (!new EmailAddressAttribute().IsValid(Required("Email:Sender")))
            throw new InvalidOperationException("Email:Sender must be an email address.");
        var frontend = Required("Email:FrontendUrl");
        var origins = config.GetSection("Cors:AllowedOrigins").GetChildren().Select(x => x.Value ?? "").ToArray();
        if (!SecureOrigin(frontend) || origins.Length == 0 || origins.Any(x => !SecureOrigin(x) || x.EndsWith('/')) ||
            !origins.Contains(frontend.TrimEnd('/'), StringComparer.Ordinal))
            throw new InvalidOperationException("Email:FrontendUrl and Cors:AllowedOrigins must specify matching HTTPS origins.");
    }
}
