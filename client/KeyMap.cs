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
    /// <returns>原本用這個鍵的動作，沒有則為 -1。</returns>
    public int Rebind(int action, int key)
    {
        int other = ActionFor(key), old = _keys[action][0];
        _keys[action] = [key];
        if (other < 0 || other == action) return -1;
        int[] left = [.. _keys[other].Where(k => k != key)];
        _keys[other] = left.Length > 0 ? left : [old];
        return other;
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
        var rows = new List<int[]>();
        foreach (string part in parts)
        {
            string[] cells = part.Split(',');
            var row = new int[cells.Length];
            for (int j = 0; j < cells.Length; j++)
                if (!int.TryParse(cells[j], out row[j]) || !allowed(row[j])) return;
            rows.Add(row);
        }
        Fill(rows);
    }

    /// <summary>讀取動作還不一樣時存的設定：拿掉一個動作、插入一個新的，其餘照玩家原本改的。後來不開放的鍵換成預設。</summary>
    public void LoadOld(string text, Func<int, bool> allowed, int removed, int added)
    {
        Reset();
        List<int[]> rows = [.. text.Split(';').Select(p => p.Split(',').Select(c => int.TryParse(c, out int k) && allowed(k) ? k : -1).Where(k => k >= 0).ToArray())];
        if (rows.Count <= Math.Max(removed, added) || rows.Count > defaults.Count) return;
        rows.RemoveAt(removed);
        rows.Insert(added, []);
        Fill(rows);
    }

    /// <summary>沒有鍵的動作補上還沒被用掉的預設鍵；同一個鍵出現兩次就維持預設。</summary>
    private void Fill(List<int[]> rows)
    {
        var used = new HashSet<int>();
        if (!rows.SelectMany(r => r).All(used.Add)) return;
        while (rows.Count < defaults.Count) rows.Add([]);
        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i].Length > 0) continue;
            // 自己的預設鍵可能已經給了別的動作，那個動作原本的鍵就空出來了
            rows[i] = [.. defaults[i].Concat(defaults.SelectMany(k => k)).Where(k => !used.Contains(k)).Take(1)];
            if (rows[i].Length == 0) return;
            used.Add(rows[i][0]);
        }
        _keys = [.. rows];
    }
}
