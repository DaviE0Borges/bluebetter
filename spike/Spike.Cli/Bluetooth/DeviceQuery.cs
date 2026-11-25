namespace Spike.Cli.Bluetooth;

/// <summary>Resolve o que o usuário digitou (parte do nome ou endereço) para dispositivos pareados.</summary>
public static class DeviceQuery
{
    public static IReadOnlyList<PairedDevice> Match(IEnumerable<PairedDevice> devices, string query)
    {
        var normalizedQuery = NormalizeAddress(query);
        var list = devices.ToList();

        // Endereço completo é exato e único; tem prioridade sobre o nome.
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
