namespace NetCat.Core;

// Pure list logic for the traffic-prioritization list (UI panel). No WPF dependency:
// PriorityItem records are immutable, so every mutation replaces the item by Id.
// List order is the priority order (first item wins).
public sealed class PriorityListEditor
{
    private readonly List<PriorityItem> items = [];
    public IReadOnlyList<PriorityItem> Items => items;
    public static string MatchValue(PriorityItem item)
    {
        if (item.Type == PriorityItemType.Domain) return RuleValidation.Domain(item.Value);
        var name = Path.GetFileName(item.Value.Trim().Trim('"'));
        if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new FormatException("Укажите имя приложения, например Discord.exe.");
        return Path.HasExtension(name) ? name : name + ".exe";
    }

    public void Add(PriorityItem item) => items.Add(item);
    public void Remove(PriorityItem item)
    {
        var index = items.FindIndex(i => i.Id == item.Id);
        if (index >= 0) items.RemoveAt(index);
    }
    public void MoveUp(int index) { if (index > 0 && index < items.Count) (items[index - 1], items[index]) = (items[index], items[index - 1]); }
    public void MoveDown(int index) { if (index >= 0 && index < items.Count - 1) (items[index], items[index + 1]) = (items[index + 1], items[index]); }
    public void Move(int from, int to)
    {
        if ((uint)from >= (uint)items.Count || (uint)to >= (uint)items.Count || from == to) return;
        var item = items[from];
        items.RemoveAt(from);
        items.Insert(to, item);
    }

    // Presets set the guarantee floor (720p → 8, 1080p → 16, 1440p → 32 Mbit/s).
    public void ApplyPreset(PriorityItem item, int mbit) => Replace(item, current => current with { GuaranteeMbit = mbit });
    // Ceiling: null ⇒ protected entry (back to guarantee floor only), value ⇒ capped entry.
    public void SetLimit(PriorityItem item, double? mbit) => Replace(item, current => current with { LimitMbit = mbit });
    private void Replace(PriorityItem item, Func<PriorityItem, PriorityItem> update)
    {
        var index = items.FindIndex(i => i.Id == item.Id);
        if (index >= 0) items[index] = update(items[index]);
    }
}