using System.Security.Cryptography;
using System.Text.Json;

namespace HibaIsland.Core;

internal static class LocalData
{
    internal static void Write<T>(string file, T data, bool protect = false)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(data);
        if (protect) bytes = ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string temporary = file + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, bytes);
            File.Move(temporary, file, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    internal static T Read<T>(string file, bool protect = false) where T : new()
    {
        if (!File.Exists(file)) return new();
        byte[] bytes = File.ReadAllBytes(file);
        if (protect) bytes = ProtectedData.Unprotect(bytes, null, DataProtectionScope.CurrentUser);
        return JsonSerializer.Deserialize<T>(bytes) ?? throw new InvalidDataException();
    }
}

internal record Entry(Guid Id, string Text, bool Pinned = false)
{
    public string Summary => (Pinned ? "◆  " : "") + Text.Trim().Split('\n', 2)[0].TrimEnd();
}

internal sealed class TextStore(string file, bool clipboard)
{
    private List<Entry> _items = [];
    public IReadOnlyList<Entry> Items => _items;
    internal bool Persistent { get; private set; } = !clipboard;
    internal int Limit { get; private set; } = int.MaxValue;
    public event Action? Changed;

    public void Load(bool persist = true, int limit = int.MaxValue)
    {
        List<Entry> data = persist ? LocalData.Read<List<Entry>>(file, clipboard) : [];
        if (data.Any(t => t == null || string.IsNullOrWhiteSpace(t.Text))) throw new InvalidDataException();
        (Persistent, Limit) = (persist, limit);
        _items = data.OrderByDescending(x => x.Pinned).Take(limit).ToList();
        Changed?.Invoke();
    }

    public void Configure(bool save, int limit)
    {
        if (!clipboard || limit < _items.Count(e => e.Pinned)) throw new InvalidOperationException();
        var next = _items.Take(limit).ToList();
        if (save && next.Count > 0) LocalData.Write(file, next, true);
        else if (File.Exists(file)) File.Delete(file);
        (Persistent, Limit, _items) = (save, limit, next);
        Changed?.Invoke();
    }

    private void Commit(IEnumerable<Entry> changed)
    {
        var next = changed.OrderByDescending(x => x.Pinned).Take(Limit).ToList();
        if (Persistent)
        {
            if (clipboard && next.Count == 0) File.Delete(file);
            else LocalData.Write(file, next, clipboard);
        }
        _items = next;
        Changed?.Invoke();
    }

    public Guid Save(string text, Guid? id = null)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new ArgumentException();
        var existing = _items.FirstOrDefault(e => clipboard ? e.Text == text : e.Id == id);
        var entry = existing == null ? new Entry(Guid.NewGuid(), text) : existing with { Text = text };
        Commit(_items.Where(x => x.Id != entry.Id).Prepend(entry));
        return entry.Id;
    }

    public void Pin(Guid id) => Commit(_items.Select(e => e.Id == id ? e with { Pinned = !e.Pinned } : e));
    public void Remove(Guid id) => Commit(_items.Where(x => x.Id != id));
    public void Clear() => Commit([]);
    public IEnumerable<Entry> Search(string query) => _items.Where(e => e.Text.Contains(query, StringComparison.OrdinalIgnoreCase));
}

internal record HistoryOptions(bool Enabled = false, bool Private = false, bool Save = false, int Limit = 25,
    string Exclusions = "KeePass; KeePassXC; Bitwarden; 1Password")
{
    public HistoryOptions() : this(false, false, false, 25, "KeePass; KeePassXC; Bitwarden; 1Password") { }

    public bool Excluded(string process) => Exclusions.Split([';', ',', '\n'], StringSplitOptions.RemoveEmptyEntries |
        StringSplitOptions.TrimEntries).Any(p => string.Equals(Path.GetFileNameWithoutExtension(p.EndsWith(".exe",
            StringComparison.OrdinalIgnoreCase) ? p : p + ".exe"), process, StringComparison.OrdinalIgnoreCase));
}
