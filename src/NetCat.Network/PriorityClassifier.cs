using NetCat.Core;

namespace NetCat.Network;

// Keep the same first matching entry and process/domain semantics as SingBoxConfig.
public sealed class PriorityClassifier
{
    private readonly PriorityItem[] items;

    public PriorityClassifier(IReadOnlyList<PriorityItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        this.items = items.Where(i => !string.IsNullOrWhiteSpace(i.Value))
            .Select(i => i with { Value = PriorityListEditor.MatchValue(i) }).ToArray();
    }

    public bool IsPriority(string? host, string? process)
    {
        host = host?.TrimEnd('.');
        // Clash can append " (user)" to an executable path.
        var suffix = process?.LastIndexOf(".exe (", StringComparison.OrdinalIgnoreCase) ?? -1;
        if (suffix >= 0 && process!.EndsWith(')')) process = process[..(suffix + 4)];
        var name = Path.GetFileName(process);
        foreach (var item in items)
        {
            bool match = item.Type == PriorityItemType.Process
                ? string.Equals(name, item.Value, StringComparison.OrdinalIgnoreCase)
                : host != null && (host.Equals(item.Value, StringComparison.OrdinalIgnoreCase)
                    || host.EndsWith("." + item.Value, StringComparison.OrdinalIgnoreCase));
            if (match) return !item.LimitMbit.HasValue;
        }
        return false;
    }
}
