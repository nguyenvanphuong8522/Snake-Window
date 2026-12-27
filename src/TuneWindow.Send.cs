#if TUNE // chỉ có khi chạy "dotnet run -c Tune", như TuneWindow.cs
using System.Diagnostics;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace SnakePet;

/// <summary>Ghi các số lên nhánh config của kho mã trên GitHub. Nhánh này chỉ có một file; thư mục đang làm và nhánh main không bị đụng tới.</summary>
static class Post
{
    /// <summary>Lần gửi gần nhất, để gửi nối vào sau nó; null là chưa gửi lần nào.</summary>
    public sealed record Last(string Commit, Numbers.Sheet? Sheet);

    public static Last? Look(string root)
    {
        if (Git(root, null, "ls-remote", "origin", "refs/heads/" + Numbers.Branch).Length == 0) return null;
        Git(root, null, "fetch", "--quiet", "origin", "refs/heads/" + Numbers.Branch);
        string commit = Git(root, null, "rev-parse", "FETCH_HEAD");
        return new(commit, Numbers.Read(Git(root, null, "show", $"{commit}:{Numbers.FileName}")));
    }

    public static void Send(string root, Numbers.Sheet sheet, Last? last)
    {
        string text = JsonSerializer.Serialize(sheet, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }) + "\n";
        string blob = Git(root, text, "hash-object", "-w", "--stdin"), tree = Git(root, $"100644 blob {blob}\t{Numbers.FileName}\n", "mktree");
        string[] after = last == null ? [] : ["-p", last.Commit];
        string commit = Git(root, null, ["commit-tree", tree, .. after, "-m", "Số trong Config gửi cho người chơi, bản " + sheet.Version]);
        Git(root, null, "push", "--quiet", "origin", $"{commit}:refs/heads/{Numbers.Branch}"); // không ép: có ai gửi chen vào thì báo lỗi
    }

    /// <summary>Gọi sân thật đọc số ngay, thay vì đợi tới lượt. Trả về các số sân đang dùng; null là không hỏi được.</summary>
    public static async Task<Dictionary<string, double>?> Call()
    {
        try
        {
            using var web = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            using var answer = await web.PostAsync(new Uri(new Uri(Config.RankServer), "/arena/pull"), null);
            if (!answer.IsSuccessStatusCode) return null;
            using var json = JsonDocument.Parse(await answer.Content.ReadAsStringAsync());
            return json.RootElement.TryGetProperty("numbers", out var numbers) ? numbers.Deserialize<Dictionary<string, double>>() : null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException) { return null; }
    }

    static string Git(string root, string? input, params string[] words)
    {
        var start = new ProcessStartInfo("git", words)
        {
            WorkingDirectory = root, CreateNoWindow = true, UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
        };
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        try
        {
            using var git = Process.Start(start)!;
            var wrong = git.StandardError.ReadToEndAsync();
            git.StandardInput.Write(input);
            git.StandardInput.Close();
            string said = git.StandardOutput.ReadToEnd();
            git.WaitForExit();
            return git.ExitCode == 0 ? said.Trim() : throw new IOException(wrong.Result.Trim());
        }
        catch (System.ComponentModel.Win32Exception) { throw new IOException("Máy này chưa có git."); }
    }
}

sealed partial class TuneWindow
{
    async void Send()
    {
        string root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Source)!, ".."));
        _send.Enabled = false;
        Say(_server ? "Đang xem lần trước đưa lên số nào…" : "Đang xem người chơi đang dùng số nào…");
        try
        {
            var last = await Task.Run(() => Post.Look(root));
            string version = Numbers.Mine.ToString(3);
            var mine = Numbers.Current(_server);
            var old = last?.Sheet?.Numbers ?? [];
            // Số của bảng kia thì giữ nguyên như lần gửi trước. Riêng số của app gửi từ hồi bản cũ thì bỏ, không thì chúng đè lên số mới hơn đi kèm bản này.
            var rest = old.Where(n => Numbers.OnServer(n.Key) != _server && (!_server || last!.Sheet!.Version == version));
            var now = new Numbers.Sheet(version, mine.Concat(rest).ToDictionary());
            var changed = mine.Where(n => !old.TryGetValue(n.Key, out double was) || Math.Abs(was - n.Value) > 1e-4).ToList();
            bool stay = _rows.Any(r => r.Changed && Numbers.Fixed.Contains(r.Field.Name));
            if (_server)
            {
                if (_rows.Any(r => r.Changed) && !Write()) return;
                // Đếm theo số sân thật đang dùng, không theo lần đưa lên trước: lần đầu chưa có gì để so thì số nào cũng thành "đã đổi".
                int count = await Post.Call() is { } live ? mine.Count(n => !live.TryGetValue(n.Key, out double value) || Math.Abs(value - n.Value) > 1e-4) : changed.Count;
                if (changed.Count > 0)
                {
                    Say("Đang đưa lên…");
                    await Task.Run(() => Post.Send(root, now, last));
                }
                await Confirm(mine, count);
                return;
            }
            if (last != null && changed.Count == 0 && last.Sheet?.Version == now.Version)
            {
                Say(stay ? "Các số \"Lớn lên\" không gửi được, phải ra bản mới." : "Người chơi đang có đúng các số này rồi.");
                return;
            }
            string list = last == null ? $"Lần đầu gửi: cả {mine.Count} số."
                : changed.Count == 0 ? $"Số không đổi, chỉ ghi lại là dùng cho cả bản {now.Version}."
                : string.Join("\n", changed.Take(15).Select(n => $"•  {Numbers.Title(n.Key)}: {(old.TryGetValue(n.Key, out double was) ? was : "chưa có")} → {n.Value}")) + (changed.Count > 15 ? $"\n…và {changed.Count - 15} số nữa." : "");
            if (stay) list += "\n\nCác số trong nhóm \"Lớn lên\" không gửi được: máy chủ cũng tính theo chúng, nên phải ra bản mới.";
            if (MessageBox.Show(this, $"Gửi tới mọi người chơi?\n\n{list}\n\nAi đang mở app sẽ có trong chừng mười phút. Số cũng được ghi vào src\\Config.cs.", Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) { Say("Chưa gửi gì."); return; }
            if (_rows.Any(r => r.Changed) && !Write()) return; // mã nguồn phải khớp với số đã gửi, không thì bản sau lại về số cũ
            Say("Đang gửi…");
            await Task.Run(() => Post.Send(root, now, last));
            Say("Đã gửi. Ai đang mở app sẽ có trong chừng mười phút.");
        }
        catch (IOException e)
        {
            Say("Chưa gửi được.");
            MessageBox.Show(this, "Chưa gửi được:\n\n" + e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally { _send.Enabled = true; }
    }

    /// <summary>Gọi sân thật đọc số vừa đưa lên, và chỉ báo xong khi chính nó nói là đang dùng đúng các số đó.</summary>
    async Task Confirm(Dictionary<string, double> mine, int count)
    {
        for (int i = 0; i < 6; i++)
        {
            Say("Đã đưa lên, đang đợi sân thật đổi…");
            if (await Post.Call() is { } live && mine.All(n => live.TryGetValue(n.Key, out double value) && Math.Abs(value - n.Value) < 1e-4))
            {
                Say(count > 0 ? $"Xong: sân thật đã đổi {count} số." : "Sân thật vốn đã dùng đúng các số này, không có gì phải đổi.");
                return;
            }
            await Task.Delay(3500);
            if (IsDisposed) return;
        }
        Say("Đã đưa lên. Sân thật chưa trả lời, nó sẽ tự đổi khi có người chơi.");
    }
}
#endif
