using System.Net;

internal sealed record BotSettings(string Token, IPAddress Address)
{
    internal static BotSettings Load(string directory)
    {
        var file = Path.Combine(directory, ".env");
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        if (File.Exists(file))
        {
            foreach (var line in File.ReadLines(file))
            {
                var entry = line.Trim();
                if (entry.Length == 0 || entry.StartsWith('#')) continue;
                int separator = entry.IndexOf('=');
                if (separator < 1) throw new FormatException("Expected KEY=value in .env.");
                var value = entry[(separator + 1)..].Trim();
                if (value.Length >= 2 && value[0] is '"' or '\'' && value[^1] == value[0])
                    value = value[1..^1];
                values[entry[..separator].Trim()] = value;
            }
        }

        string? Read(string key) => Environment.GetEnvironmentVariable(key) ?? values.GetValueOrDefault(key);
        var token = Read("TELEGRAM_BOT_TOKEN");
        if (string.IsNullOrWhiteSpace(token))
            throw new FormatException("Set TELEGRAM_BOT_TOKEN in .env or in the environment.");
        var ip = Read("MONITOR_IP") ?? (File.Exists(file) ? null : "192.168.3.21");
        if (!IPAddress.TryParse(ip, out var address))
            throw new FormatException("Set MONITOR_IP to the IPv4 or IPv6 address of your device.");
        return new(token, address);
    }
}
