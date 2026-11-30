namespace Spike.Cli.Bluetooth;

/// <summary>Resolves what the user typed (part of the name, or the address) to paired devices.</summary>
public static class DeviceQuery
{
    public static IReadOnlyList<PairedDevice> Match(IEnumerable<PairedDevice> devices, string query)
    {
        var normalizedQuery = NormalizeAddress(query);
        var list = devices.ToList();

        // A full address is exact and unique; it takes priority over the name.
        if (normalizedQuery.Length == 12 && normalizedQuery.All(Uri.IsHexDigit))
        {
            var byAddress = list.Where(d => NormalizeAddress(d.Address) == normalizedQuery).ToList();
            if (byAddress.Count > 0)
            {
                return byAddress;
            }
        }

        return [.. list.Where(d => d.Name.Contains(query, StringComparison.OrdinalIgnoreCase))];
    }

    private static string NormalizeAddress(string value) =>
        value.Replace(":", "", StringComparison.Ordinal)
             .Replace("-", "", StringComparison.Ordinal)
             .ToUpperInvariant();
}
