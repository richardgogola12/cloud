using System.Text.Json;

namespace CloudWin;

/// <summary>Aktivita pre panel pri hodinách: čo sa práve nahráva a čo sa nahralo (posledných 100, uložené v %LOCALAPPDATA%\Cloud\activity.json).</summary>
public static class Activity
{
    public class Item
    {
        public string Name { get; set; } = "";
        public string Folder { get; set; } = "";
        public int FolderId { get; set; }
        public long Time { get; set; }
        /// <summary>up = nahraté, ver = nová verzia, same = bez zmeny, shot = screenshot, err = chyba</summary>
        public string Kind { get; set; } = "up";
        public string Local { get; set; }
        public string Msg { get; set; }
        public long Size { get; set; }
    }

    public class Active { public string Name; public string Folder; public long Size; public int Pct; }

    private static readonly object L = new();
    private static List<Item> _items;
    private static readonly Dictionary<string, Active> _active = new();
    /// <summary>zmena aktivity (volá sa z ľubovoľného vlákna)</summary>
    public static event Action Changed;
    private static string FilePath => Path.Combine(AppInfo.DataDir, "activity.json");

    public static List<Item> Items
    {
        get
        {
            lock (L)
            {
                if (_items == null)
                {
                    try { _items = File.Exists(FilePath) ? JsonSerializer.Deserialize<List<Item>>(File.ReadAllText(FilePath)) : null; } catch { }
                    _items ??= new List<Item>();
                }
                return _items.ToList();
            }
        }
    }

    public static void Add(Item it)
    {
        if (it.Time == 0) it.Time = AppInfo.Now;
        _ = Items;
        lock (L)
        {
            // rovnaký súbor znova nahraný – starší záznam nahradíme
            _items.RemoveAll(x => x.Name == it.Name && x.Folder == it.Folder);
            _items.Insert(0, it);
            if (_items.Count > 100) _items.RemoveRange(100, _items.Count - 100);
            try { Directory.CreateDirectory(AppInfo.DataDir); File.WriteAllText(FilePath, JsonSerializer.Serialize(_items)); } catch { }
        }
        Fire();
    }

    public static void Begin(string key, string name, string folder, long size)
    {
        lock (L) _active[key] = new Active { Name = name, Folder = folder, Size = size };
        Fire();
    }

    private static long _lastFire;
    public static void Progress(string key, long done, long total)
    {
        lock (L) { if (_active.TryGetValue(key, out var a)) a.Pct = total > 0 ? (int)(done * 100 / total) : 0; }
        if (AppInfo.Now - _lastFire > 400) Fire();
    }

    public static void End(string key) { lock (L) _active.Remove(key); Fire(); }

    public static List<Active> ActiveList() { lock (L) return _active.Values.Select(a => new Active { Name = a.Name, Folder = a.Folder, Size = a.Size, Pct = a.Pct }).ToList(); }

    public static void Clear() { lock (L) { _items = new(); try { File.Delete(FilePath); } catch { } } Fire(); }

    private static void Fire() { _lastFire = AppInfo.Now; try { Changed?.Invoke(); } catch { } }
}
