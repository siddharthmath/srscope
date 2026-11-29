namespace SRScope.Protocol.Cli;

public sealed class CliArgs
{
    private static readonly HashSet<string> Flags = ["help", "quiet", "no-color"];
    private readonly Dictionary<string, string?> _values;

    private CliArgs(Dictionary<string, string?> values) => _values = values;

    public static CliArgs Parse(string[] args, IEnumerable<string> valueOptions)
    {
        ArgumentNullException.ThrowIfNull(args);
        HashSet<string> values = new(valueOptions, StringComparer.Ordinal);
        Dictionary<string, string?> parsed = new(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (!arg.StartsWith("--", StringComparison.Ordinal) || arg.Length == 2)
                throw new ArgumentException($"Unexpected argument '{arg}'.");
            string name = arg[2..];
            if (!values.Contains(name) && !Flags.Contains(name)) throw new ArgumentException($"Unknown option '--{name}'.");
            if (!parsed.TryAdd(name, null)) throw new ArgumentException($"Duplicate option '--{name}'.");
            if (Flags.Contains(name)) continue;
            if (++i >= args.Length || args[i].StartsWith("--", StringComparison.Ordinal))
                throw new ArgumentException($"Option '--{name}' requires a value.");
            parsed[name] = args[i];
        }
        return new CliArgs(parsed);
    }

    public bool Has(string name) => _values.ContainsKey(name);
    public string? Get(string name) => _values.TryGetValue(name, out string? value) ? value : null;
    public int GetInt(string name, int defaultValue, int min, int max)
    {
        string? raw = Get(name);
        if (raw is null) return defaultValue;
        if (!int.TryParse(raw, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int value) || value < min || value > max)
            throw new ArgumentException($"Option '--{name}' must be an integer from {min} to {max}.");
        return value;
    }
}
