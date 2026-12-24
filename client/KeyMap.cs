namespace Luckfall.Client;

/// <summary>
/// 一種裝置的按鍵對應表。保證每個動作至少有一個鍵，而且同一個鍵不會屬於兩個動作。
/// 鍵以整數表示，不依賴 Godot，方便測試。
/// </summary>
public sealed class KeyMap(IReadOnlyList<int[]> defaults)
{
    private int[][] _keys = [.. defaults];

    public IReadOnlyList<int> this[int action] => _keys[action];
    public int ActionFor(int key) => Array.FindIndex(_keys, k => k.Contains(key));

    /// <summary>讓這個動作只用新的鍵。鍵若原本屬於別的動作且那是它唯一的鍵，就把舊鍵換給它。</summary>
    public void Rebind(int action, int key)
    {
        int other = ActionFor(key), old = _keys[action][0];
        _keys[action] = [key];
        if (other < 0 || other == action) return;
        int[] left = [.. _keys[other].Where(k => k != key)];
        _keys[other] = left.Length > 0 ? left : [old];
    }

    public void Reset() => _keys = [.. defaults];

    /// <summary>格式為「1,2;3;4,5」，每段對應一個動作。</summary>
    public string Save() => string.Join(';', _keys.Select(k => string.Join(',', k)));

    /// <summary>設定檔可能被手改或來自其他版本，內容不完整或有重複就整份改用預設。</summary>
    /// <param name="atLeast">舊版設定的動作比較少時，有這麼多個就保留，後面新增的動作補上還沒被用掉的預設鍵。</param>
    public void Load(string text, Func<int, bool> allowed, int? atLeast = null)
    {
        Reset();
        string[] parts = text.Split(';');
        if (parts.Length > defaults.Count || parts.Length < (atLeast ?? defaults.Count)) return;
        var loaded = new int[defaults.Count][];
        var used = new HashSet<int>();
        for (int i = 0; i < parts.Length; i++)
        {
            string[] cells = parts[i].Split(',');
            loaded[i] = new int[cells.Length];
            for (int j = 0; j < cells.Length; j++)
                if (!int.TryParse(cells[j], out loaded[i][j]) || !allowed(loaded[i][j]) || !used.Add(loaded[i][j])) return;
        }
        for (int i = parts.Length; i < loaded.Length; i++)
        {
            // 自己的預設鍵可能已經給了別的動作，那個動作原本的鍵就空出來了
            int[] free = [.. defaults[i].Concat(defaults.SelectMany(k => k)).Where(k => !used.Contains(k)).Take(1)];
            if (free.Length == 0) return;
            used.Add(free[0]);
            loaded[i] = free;
        }
        _keys = loaded;
    }
}
