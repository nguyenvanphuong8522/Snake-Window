using System.Text.Json;
using System.Text.Json.Serialization;

namespace SnakePet;

public enum Skin { Snake, Worm }

/// <summary>Vân trên da rắn.</summary>
public enum Pattern { Diamond, Net, Bands, Stripes, Spots, Plain }

/// <summary>Những gì cần nhớ về một con rắn.</summary>
public sealed class PetState
{
    /// <summary>Loài; tạm thời chỉ nuôi rắn nên chưa dùng tới, giữ lại cho dữ liệu cũ.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<Skin>))]
    public Skin Skin { get; set; }

    /// <summary>Số giờ con vật đã sống, chỉ tính lúc nó đang có mặt.</summary>
    public double Hours { get; set; }

    /// <summary>Màu người dùng chọn, dạng 0xRRGGBB; null là màu gốc.</summary>
    public int? SnakeColor { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter<Pattern>))]
    public Pattern Pattern { get; set; }

    /// <summary>Số lần đã được cho ăn; mỗi bữa làm con vật lớn nhanh thêm một chút.</summary>
    public int Meals { get; set; }

    /// <summary>Số giờ cộng thêm hay bớt đi vì các bữa không phải cỡ vừa.</summary>
    public double Bonus { get; set; }

    /// <summary>Đấu trường đã cho thêm mấy giờ nuôi nhờ ăn hạt, hay lấy bớt vì chết; máy chủ tính, ở đây chỉ nhớ lại.</summary>
    public double Arena { get; set; }

    /// <summary>Những gì còn trong bụng chưa tiêu, cái ăn trước nằm trước. Phải nhớ, không thì thoát ra mở lại là đói ngay và ăn tiếp được.</summary>
    public List<Eaten> Belly { get; set; } = [];

    /// <summary>Lần lột da gần nhất thì đã lớn bằng nuôi mấy giờ; và những lớp da đã lột, cũ trước mới sau.</summary>
    public double? ShedGrown { get; set; }
    /// <summary>Như trên, nhưng ghi bằng mức trưởng thành 0..1, từ trước bản 1.29.0.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double ShedAt { get; set; }
    public List<OldSkin> Skins { get; set; } = [];

    /// <summary>Vừa lột da xong.</summary>
    public void Shed()
    {
        ShedGrown = Grown;
        Skins.Add(new OldSkin(DateTime.Now, Growth.Maturity(Grown), Hours, SnakeColor, Pattern, Grown));
    }

    /// <summary>Ăn xong một icon cỡ này.</summary>
    public void Ate(float icon)
    {
        Meals++;
        Bonus += Config.MealHours * (Growth.Worth(icon) - 1);
    }

    /// <summary>Phần tự nuôi, chưa kể đấu trường.</summary>
    [JsonIgnore] public double Reared => Math.Max(0, Hours + Meals * Config.MealHours + Bonus);
    [JsonIgnore] public double Grown => Math.Max(0, Reared + Arena);
    [JsonIgnore] public float Size => Growth.SizeAt(Grown);

    internal bool Valid
    {
        get
        {
            if (!double.IsFinite(Hours) || !double.IsFinite(Bonus) || !double.IsFinite(Arena) || Hours < 0 || Meals < 0) return false;
            if (SnakeColor is < 0 or > 0xFFFFFF) SnakeColor = null;
            if (!Enum.IsDefined(Pattern)) Pattern = default;
            if (ShedGrown is not >= 0 || !double.IsFinite(ShedGrown.Value)) ShedGrown = double.IsFinite(ShedAt) ? Growth.HoursAt(ShedAt) : 0;
            ShedAt = 0;
            Belly ??= [];
            Belly.RemoveAll(e => e is not { Id: not null, Name: not null } || !Eaten.Whole(e.Id) || !float.IsFinite(e.Age) || !float.IsFinite(e.At) || !float.IsFinite(e.Size));
            Skins ??= [];
            Skins.RemoveAll(s => s is null || !double.IsFinite(s.Grown) || !double.IsFinite(s.Hours) || !Enum.IsDefined(s.Pattern));
            return true;
        }
    }
}

/// <summary>Một lớp da đã lột: hôm nào, lúc đó trưởng thành tới đâu (0..1), nuôi được mấy giờ, đang mặc màu gì, và lớn bằng nuôi mấy giờ (bản trước 1.29.0 không ghi).</summary>
public sealed record OldSkin(DateTime When, double Grown, double Hours, int? Color, [property: JsonConverter(typeof(JsonStringEnumConverter<Pattern>))] Pattern Pattern, double? Reared = null)
{
    [JsonIgnore] public double Length => Growth.LengthAt(Reared ?? Growth.HoursAt(Grown));
}

/// <summary>Một icon đang nằm trong bụng: icon nào, nuốt được mấy giây rồi, đã trôi tới đốt thứ mấy, và to cỡ nào.</summary>
public sealed record Eaten(byte[] Id, string Name, float Age, float At, float Size)
{
    /// <summary>Id sẽ được đưa cho Windows đọc, nên phải đúng khuôn: từng đoạn ghi độ dài ở đầu, hết thì là 0.</summary>
    internal static bool Whole(byte[] id)
    {
        for (int at = 0; at + 2 <= id.Length;)
        {
            int size = BitConverter.ToUInt16(id, at);
            if (size == 0) return true;
            if (size < 2) return false;
            at += size;
        }
        return false;
    }
}

/// <summary>Cả đàn rắn và những gì cần nhớ giữa các lần mở.</summary>
public sealed class Nest
{
    public const int Most = 1; // nuôi nhiều nhất chừng này con; danh sách bên dưới để dành cho lúc có thêm loài khác

    /// <summary>Mọi con từng nuôi, kể cả những con đang vắng mặt vì đã giảm số lượng.</summary>
    public List<PetState> Snakes { get; set; } = [];

    /// <summary>Con sóc bay, và đang nuôi con nào ngoài màn hình.</summary>
    public SquirrelState Squirrel { get; set; } = new();
    [JsonConverter(typeof(JsonStringEnumConverter<Kind>))] public Kind Shown { get; set; }

    /// <summary>Con sóc đã mở khoá chưa; null là bản lưu từ trước khi có khoá. Rắn có gầy đi thì sóc vẫn mở.</summary>
    public bool? SquirrelOpen { get; set; }
    /// <summary>Người nuôi rắn từ trước khi có sóc: lúc đó rắn đã dài mấy mét, phải nuôi thêm từ đấy. null là người mới.</summary>
    public double? SquirrelFrom { get; set; }
    /// <summary>Rắn phải dài mấy mét thì mở khoá con sóc.</summary>
    [JsonIgnore] public double SquirrelGoal => SquirrelFrom is { } from && Config.SquirrelUnlock > Config.NewbornSize ? Math.Max(Config.SquirrelUnlock, Growth.LengthAt(Growth.HoursTo(from) + Config.SquirrelMoreHours)) : Config.SquirrelUnlock;

    /// <summary>Con rắn này đã lớn sẵn từ trước chứ không phải nuôi lên từ đây: mốc mở khoá tính từ cỡ của nó.</summary>
    public void StartFrom(PetState snake) => SquirrelFrom = Math.Round(Growth.LengthAt(snake.Grown), 6); // rắn rất dài thì 1 cm cũng là nhiều giờ

    /// <summary>Số con đang có mặt, tính từ đầu danh sách.</summary>
    public int Count { get; set; } = 1;

    /// <summary>Cả đàn đang được cho ngủ ở góc màn hình.</summary>
    public bool Resting { get; set; }

    /// <summary>Chỉ nằm trên desktop, dưới mọi cửa sổ khác. Người mới thì chưa tích, để rắn leo cửa sổ cho thấy ngay.</summary>
    public bool DesktopOnly { get; set; }

    /// <summary>Có kêu khi thè lưỡi không.</summary>
    public bool Sound { get; set; } = true;

    /// <summary>Tên con rắn, cũng là biệt danh trên bảng xếp hạng; và khoá ngẫu nhiên để máy chủ nhận ra mình; khoá là null khi không tham gia.</summary>
    public string? RankName { get; set; }
    public string? RankKey { get; set; }

    /// <summary>Tài khoản dùng gần nhất, và thẻ đăng nhập máy chủ cấp cho máy này; thẻ là null khi chưa đăng nhập.</summary>
    public string? User { get; set; }
    public string? Token { get; set; }

    /// <summary>vi hoặc en. Bản lưu từ trước khi có tiếng Anh thì không ghi, tức là vẫn nói tiếng Việt.</summary>
    public string Language { get; set; } = "vi";

    /// <summary>Đã được chỉ cách mở lại cửa sổ chính.</summary>
    public bool Introduced { get; set; }

    /// <summary>Chữ ký của phần lớn lên; null là bản lưu từ trước khi có chữ ký.</summary>
    public string? Seal { get; set; }

    /// <summary>Con thứ i; chưa có thì là con mới nở, mỗi con một màu và một vân cho dễ phân biệt.</summary>
    public PetState Get(int i)
    {
        while (Snakes.Count <= i)
        {
            int n = Snakes.Count;
            Snakes.Add(new PetState { SnakeColor = n == 0 ? null : Colors[(n - 1) % Colors.Length], Pattern = (Pattern)(n % Enum.GetValues<Pattern>().Length) });
        }
        return Snakes[i];
    }

    static readonly int[] Colors = [0x3F78D0, 0xE39A32, 0x8A5CC8, 0xCF4636, 0x2FA39A, 0xD65A8C, 0x5B5F66];

    // Để cạnh file exe, nên chép cả thư mục sang chỗ khác là mang theo được cả đàn; bản Microsoft Store thì ở thư mục riêng, xem Store.cs.
#if TUNE
    static string Folder => Twin.Folder;
#else
    static string Folder => Store.Folder;
#endif
    static string FilePath => Path.Combine(Folder, "save.json");
    static string BackupPath => FilePath + ".bak";
    static string OldPath => Path.Combine(Folder, "save.old.json"); // bản lưu từ thời chỉ nuôi một con

    static string EditedPath => Path.Combine(Folder, "save.edited.json"); // file bị sửa tay, giữ lại phòng khi nhầm

    public static Nest Load()
    {
        var nest = Open();
        if (nest.SquirrelOpen == null) // bản lưu từ trước khi có khoá
        {
            nest.SquirrelOpen = nest.Squirrel.Hours > 0; // đã nuôi sóc rồi thì thôi, không khoá nữa
            if (nest.SquirrelOpen == false) nest.StartFrom(nest.Get(0));
        }
        if (nest.SquirrelOpen == false) nest.Shown = Kind.Snake;
        return nest;
    }

    static Nest Open()
    {
#if !TUNE
        Store.Bring();
#endif
        string from = FilePath;
        var nest = Read(from) ?? Read(from = BackupPath);
        if (nest == null) return new Nest { Language = Foreign() ? "en" : "vi", SquirrelOpen = false };
#if !TUNE // người làm game thì sửa thoải mái để thử
        var real = SnakePet.Seal.Recall();
        if (nest.Seal == null && real == null || nest.Genuine) return nest;
        // Bị sửa tay: trả về tuổi thật, còn màu, vân và mọi thứ khác thì giữ nguyên.
        try { File.Copy(from, EditedPath, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        if (real == null && Read(BackupPath) is { Genuine: true } backup) real = backup.Snakes;
        for (int i = 0; i < nest.Snakes.Count; i++)
        {
            var s = nest.Snakes[i];
            var was = i < real?.Count ? real[i] : new PetState();
            (s.Hours, s.Meals, s.Bonus, s.Arena, s.Belly) = (was.Hours, was.Meals, was.Bonus, was.Arena, was.Belly);
        }
#endif
        return nest;
    }

    [JsonIgnore] bool Genuine => Seal != null && Seal == SnakePet.Seal.Of(Snakes);

    static Nest? Read(string path)
    {
        try
        {
            string text = File.ReadAllText(path);
            var nest = JsonSerializer.Deserialize<Nest>(text);
            if (nest == null) return null;
            if (!text.Contains("\"Snakes\""))
            {
                // Bản lưu cũ chỉ có một con, ghi thẳng ở ngoài: đưa nó vào làm con đầu đàn.
                if (JsonSerializer.Deserialize<PetState>(text) is not { } only) return null;
                nest.Snakes = [only];
                nest.Count = 1;
                if (only.Valid && !File.Exists(OldPath)) File.Copy(path, OldPath);
            }
            if (nest.Snakes is null || nest.Snakes.Any(s => s is not { Valid: true })) return null;
            nest.Count = Math.Clamp(nest.Count, 1, Most);
            nest.Squirrel = (nest.Squirrel ?? new()).Tidy();
            if (!Enum.IsDefined(nest.Shown)) nest.Shown = default;
            if (nest.SquirrelFrom is { } from && !(double.IsFinite(from) && from >= 0)) nest.SquirrelFrom = null;
            return nest;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    /// <summary>Cất một con không nuôi nữa vào file riêng; đổi tên file đó thành save.json là nuôi lại được.</summary>
    internal static void PutAway(SavedSnake snake, PetState? whole = null)
    {
        var nest = new Nest { Snakes = [whole ?? snake.ToState()], RankName = snake.RankName, Language = Tr("vi", "en") };
        nest.Seal = SnakePet.Seal.Of(nest.Snakes);
        try { File.WriteAllText(Path.Combine(Folder, $"save.{DateTime.Now:yyyyMMdd-HHmmss}.json"), JsonSerializer.Serialize(nest)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Ghi ra file tạm rồi mới thay thế, để mất điện giữa chừng cũng không hỏng bản đang có.</summary>
    public bool Save()
    {
        try
        {
            Seal = SnakePet.Seal.Of(Snakes);
            string temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this));
            if (File.Exists(FilePath)) File.Replace(temp, FilePath, BackupPath);
            else File.Move(temp, FilePath);
#if !TUNE
            SnakePet.Seal.Remember(Snakes);
#endif
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}

/// <summary>Tốc độ lớn: lúc đầu nhanh, về sau chậm dần nhưng không bao giờ dừng.</summary>
public static class Growth
{
    /// <summary>Icon cỡ này đáng giá mấy bữa: nhỏ (32) được 0,67, vừa (48) được 1, lớn (96) được 2.</summary>
    public static double Worth(float icon) => Math.Clamp(icon / 48, 0.5, 3);

    /// <summary>Mức trưởng thành từ 0 tới 1: quyết định màu da, mặt mũi, sức ăn, chứ không phải chiều dài.</summary>
    public static double Maturity(double hours) => 1 - Math.Exp(-hours / Config.GrowHours);
    /// <summary>Ngược lại: trưởng thành tới đó là lớn bằng nuôi mấy giờ.</summary>
    public static double HoursAt(double maturity) => -Config.GrowHours * Math.Log(1 - Math.Clamp(maturity, 0, 0.9999));

    static double Pace => Config.AdultSize - Config.NewbornSize;
    /// <summary>Dài mấy mét; cỡ 1 là một mét. Khớp fit() trong server/arena.js.</summary>
    public static double LengthAt(double hours) => Config.NewbornSize + Pace * Math.Log(1 + Math.Max(0, hours) / Config.GrowHours);
    /// <summary>Nuôi mấy giờ thì dài tới đó.</summary>
    public static double HoursTo(double metres) => Pace <= 0 ? 0 : Config.GrowHours * (Math.Exp(Math.Max(0, metres - Config.NewbornSize) / Pace) - 1);

    /// <summary>Chiều dài cho người chơi đọc.</summary>
    public static string Metres(double hours) => Written(LengthAt(hours));
    public static string Written(double metres) => metres.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture).Replace('.', English ? '.' : ',') + " m";

    public static float SizeAt(double hours) => (float)LengthAt(hours);
    /// <summary>Dài thêm mấy mét thì lột da một lần.</summary>
    public static double ShedStep => Math.Max(0.01, Pace * Config.ShedEvery / 100);
}

/// <summary>Sức ăn.</summary>
public static class Appetite
{
    /// <summary>Con vật lớn cỡ này (0..1) thì ăn mấy icon là no.</summary>
    public static int IconsAt(double maturity) => maturity >= Config.ThirdAt ? Config.MostIcons : maturity >= Config.SecondAt ? Math.Min(2, Config.MostIcons) : 1;
}
