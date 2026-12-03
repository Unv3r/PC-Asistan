using System.Text;

namespace PCAsistan.Core;

public class UpdateItem : Observable
{
    public string Name { get; init; } = "";
    public string Id { get; init; } = "";
    public string Current { get; init; } = "";
    public string Available { get; init; } = "";
    public string Source { get; init; } = "";
    private string _state = ""; public string State { get => _state; set => Set(ref _state, value); }
}

/// <summary>Windows Paket Yöneticisi (winget) ile güncellemeleri listeler ve kurar.</summary>
public static class UpdatesService
{
    public static string? Winget => Shell.FindOnPath("winget.exe",
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\winget.exe"));

    public static List<UpdateItem> List(out string? error)
    {
        error = null;
        var exe = Winget;
        if (exe == null) { error = Tr("Windows Paket Yöneticisi (winget) bulunamadı. Microsoft Store'dan “Uygulama Yükleyicisi”ni güncelleyerek kurabilirsin."); return new(); }
        var r = Shell.Run(exe, "upgrade --include-unknown --accept-source-agreements --disable-interactivity", Encoding.UTF8, 180_000);
        return Parse(r.Output);
    }

    /// <summary>winget'in sabit genişlikli tablo çıktısını başlık sütun konumlarına göre ayrıştırır.</summary>
    public static List<UpdateItem> Parse(string output)
    {
        // İlerleme göstergesi "\r" ile aynı satırın üstüne yazılabilir: son "\r" sonrası görünen metindir
        var lines = output.Split('\n').Select(l =>
        {
            var t = l.TrimEnd('\r');
            int c = t.LastIndexOf('\r');
            return (c >= 0 ? t[(c + 1)..] : t).TrimEnd();
        }).ToList();
        var list = new List<UpdateItem>();
        int dash = lines.FindIndex(l => l.Length > 20 && l.All(c => c == '-'));
        if (dash < 1) return list;
        var header = lines[dash - 1];
        var starts = new List<int>();
        for (int i = 0; i < header.Length; i++)
            if (header[i] != ' ' && (i == 0 || header[i - 1] == ' ')) starts.Add(i);
        // İlk sütun başlığının ("Name"/"Ad") gerçek başlangıcı
        if (starts.Count < 4) return list;

        for (int li = dash + 1; li < lines.Count; li++)
        {
            var l = lines[li];
            if (string.IsNullOrWhiteSpace(l)) break;
            if (l.Length < starts[2]) continue;
            string Col(int idx)
            {
                int s = starts[idx];
                if (s >= l.Length) return "";
                int e = idx + 1 < starts.Count ? Math.Min(starts[idx + 1], l.Length) : l.Length;
                return l[s..e].Trim();
            }
            var item = new UpdateItem
            {
                Name = Col(0).TrimEnd('…'),
                Id = Col(1).TrimEnd('…'),
                Current = Col(2),
                Available = Col(3),
                Source = starts.Count > 4 ? Col(4) : ""
            };
            if (item.Id == "" || item.Id.Contains(' ')) continue;
            list.Add(item);
        }
        return list;
    }

    /// <summary>Güncellemeyi görünür bir konsol penceresinde çalıştırır; kullanıcı winget'in sorularını kendisi yanıtlar.</summary>
    public static void UpgradeInConsole(IEnumerable<UpdateItem> items)
    {
        var exe = Winget ?? "winget";
        var cmds = items.Select(i => $"\"{exe}\" upgrade --id {i.Id} --exact").ToList();
        if (cmds.Count == 0) return;
        var title = Tr("title PC Asistan - Guncellemeler");
        Shell.OpenConsole(Trf("\"{0} & {1} & echo. & echo Bitti. Pencereyi kapatabilirsin.\"", title, string.Join(" & ", cmds)));
    }

    public static void UpgradeAllInConsole()
    {
        var exe = Winget ?? "winget";
        Shell.OpenConsole(Trf("\"title PC Asistan - Tum guncellemeler & \"{0}\" upgrade --all --include-unknown & echo. & echo Bitti. Pencereyi kapatabilirsin.\"", exe));
    }
}
