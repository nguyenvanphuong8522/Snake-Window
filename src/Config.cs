namespace SnakePet;

/// <summary>
/// Mọi con số để chỉnh cho con vật. Sửa thẳng ở đây rồi build lại, hoặc chạy "dotnet run -c Tune" để kéo thử
/// ngay lúc nó đang bò rồi bấm "Ghi vào mã nguồn", hoặc "Gửi cho người chơi" để ai cũng có ngay mà không cần bản mới (xem Numbers.cs).
/// Các số Arena, trừ ArenaView, là luật do máy chủ giữ: chúng nằm ở bảng riêng, có nút "Đưa lên máy chủ".
/// Bản phát hành (Release) không có bảng chỉnh, người chơi không đổi được.
/// </summary>
static class Config
{
    // Né tay người chơi, chung cho cả rắn lẫn sóc
    [Tune("Né tay", "Trượt mấy lần thì tóm được", 0, 50, 1)] public static int DodgeTimes = 5; // 0 là bấm là tóm được ngay
    [Tune("Né tay", "Ấn nhanh mấy cái thì tóm được", 0, 30, 1)] public static int DodgeMash = 5; // hai cái liền nhau cách không quá 0,35 giây; con vật không phản ứng kịp. 0 là ấn nhanh cũng không được
    [Tune("Né tay", "Né cách con trỏ bao xa", 0.1, 6, 0.1)] public static float DodgeGap = 0.4f; // so với nửa bề dày thân rắn; to lên thì né xa hơn
    [Tune("Né tay", "Né nhanh cỡ nào", 0.4, 2.5, 0.1)] public static float DodgeSpeed = 1f;
    [Tune("Né tay", "Né xong trêu mấy giây (0: thôi)", 0, 6, 0.1)] public static float DodgeTaunt = 1.8f; // ngoái lại nhìn, thè lưỡi, vẩy đuôi; càng trượt nhiều thì trêu càng lâu
    [Tune("Né tay", "Né hụt thì chạy nhanh gấp mấy", 1, 8, 0.5)] public static float DodgeScurry = 3.5f; // chỉ con rắn
    [Tune("Né tay", "Nghỉ tay mấy giây thì đếm lại", 2, 300, 1)] public static float DodgeForget = 20f;

    // Con sóc
    [Tune("Con sóc", "Rắn dài mấy mét thì mở khoá", 1, 5, 0.1)] public static float SquirrelUnlock = 2f; // nuôi suông chừng 28 giờ; 1 là mở sẵn từ đầu. Đã mở rồi thì không khoá lại
    [Tune("Con sóc", "Người cũ nuôi thêm mấy giờ nữa", 0, 100, 1)] public static float SquirrelMoreHours = 7; // ai nuôi rắn từ trước khi có sóc thì tính thêm từ lúc cập nhật, không được mở luôn; cho ăn thì nhanh hơn
    [Tune("Con sóc", "Cỡ ban đầu", 0.5, 2, 0.05)] public static float SquirrelSize = 0.5f; // 1 là cỡ gốc, lớn dần tới 1,7 lần cỡ này
    [Tune("Con sóc", "Nuôi mấy giờ thì già hẳn", 5, 500, 5)] public static float SquirrelOldAt = 100f; // mỗi bữa ăn tính thêm một phần tư giờ
    [Tune("Con sóc", "Rón rén mỗi giây mấy bước", 0.4, 6, 0.1)] public static float SquirrelSteps = 0.8f;
    [Tune("Con sóc", "Bước dài cỡ nào", 0.6, 1.8, 0.05)] public static float SquirrelStride = 1.8f;
    [Tune("Con sóc", "Đi về ngủ thì nhanh gấp mấy", 1, 4, 0.1)] public static float SquirrelHurry = 1.8f; // lúc đi về chỗ ngủ
    [Tune("Con sóc", "Mang đồ ăn chạy nhanh cỡ nào", 0.5, 2.5, 0.1)] public static float SquirrelDash = 1.3f;
    [Tune("Con sóc", "Nhấc chân cao cỡ nào", 0, 1.6, 0.05)] public static float SquirrelLift = 1.6f;
    [Tune("Con sóc", "Đi mấy giây thì ngó ra sau", 3, 60, 1)] public static float SquirrelPeek = 14f;
    [Tune("Con sóc", "Ngồi nghỉ lâu nhất mấy giây", 0, 10, 0.5)] public static float SquirrelIdle = 0f; // 0 là không nghỉ: xong việc này làm việc khác luôn
    [Tune("Con sóc", "Hay bay ngang cỡ nào (0: thôi)", 0, 0.42, 0.02)] public static float SquirrelFly = 0.42f;
    [Tune("Con sóc", "Thả tay cao cỡ nào thì tự bay", 0, 1000, 20)] public static float SquirrelGlideHeight = 200f; // pixel từ chân nó xuống chỗ đứng bên dưới; thấp hơn thì rơi
    [Tune("Con sóc", "Ném mạnh cỡ nào thì rơi", 200, 3000, 50)] public static float SquirrelGlideThrow = 700f; // pixel mỗi giây

    // Lớn lên
    [Tune("Lớn lên (máy chủ cũng dùng, phải ra bản mới)", "Cỡ lúc mới nở", 0.4, 3, 0.05)] public static double NewbornSize = 1;      // 1 là cỡ chuẩn
    [Tune("Lớn lên (máy chủ cũng dùng, phải ra bản mới)", "Dài tới mấy mét thì thôi dày thêm", 1, 5, 0.05)] public static double AdultSize = 5;
    [Tune("Lớn lên (máy chủ cũng dùng, phải ra bản mới)", "Số to thì lớn chậm", 1, 100, 1)] public static double GrowHours = 100; // nuôi chừng này giờ thì dài 3,77 m, rồi chậm dần mà không dừng; xem Growth.LengthAt
    [Tune("Lớn lên (máy chủ cũng dùng, phải ra bản mới)", "Một bữa bằng mấy giờ nuôi", 0, 5, 0.05)] public static double MealHours = 0.1; // tính cho icon cỡ vừa

    // Lột da
    [Tune("Lột da", "Dài thêm mấy % thì lột một lần", 1, 30, 1)] public static float ShedEvery = 5f; // 100% là quãng từ mới nở tới lúc thôi dày thêm, tức 4 m
    [Tune("Lột da", "Da đục dần trong mấy giây", 1, 1800, 1)] public static float ShedCloudy = 120f; // nhanh nhất là chừng này
    [Tune("Lột da", "Cọ mõm mấy giây trước khi chui ra", 1.5, 15, 0.5)] public static float ShedRub = 4f;
    [Tune("Lột da", "Da cũ nằm lại mấy phút rồi tự cất", 0.2, 120, 0.1)] public static float HuskMinutes = 5f;

    // Sức ăn
    [Tune("Sức ăn", "Ăn nhiều nhất mấy icon", 1, 6, 1)] public static int MostIcons = 3;        // con mới nở ăn 1 cái là no
    [Tune("Sức ăn", "Lớn tới đâu thì ăn được 2", 0, 1, 0.01)] public static double SecondAt = 0.35; // mức trưởng thành: nuôi 43 giờ là 0,35, 120 giờ là 0,7
    [Tune("Sức ăn", "Lớn tới đâu thì ăn nhiều nhất", 0, 1, 0.01)] public static double ThirdAt = 0.7;
    [Tune("Sức ăn", "Tốc độ trôi xuống bụng", 0.1, 4, 0.05)] public static float SlideSpeed = 0.7f; // đốt thân mỗi giây; số nhỏ thì trôi chậm
    [Tune("Sức ăn", "Bao nhiêu giây thì tiêu hết", 5, 300, 1)] public static float DigestSeconds = 60; // tiêu xong thì icon hiện lại
    [Tune("Sức ăn", "Bò nhanh cỡ nào lúc chưa tiêu", 0.1, 1, 0.05)] public static float FullSpeed = 0.2f; // so với lúc bụng rỗng; 1 là không chậm đi

    // Động tác ăn, tính bằng giây. Từ ContactAt trở xuống là tính từ lúc siết xong.
    [Tune("Động tác ăn (giây)", "Cuốn quanh icon", 0.5, 6, 0.1)] public static float WrapTime = 1.5f;
    [Tune("Động tác ăn (giây)", "Siết", 0.2, 5, 0.1)] public static float SqueezeTime = 1.3f;
    [Tune("Động tác ăn (giây)", "Miệng chạm icon lúc", 0.8, 4, 0.1)] public static float ContactAt = 0.8f;
    [Tune("Động tác ăn (giây)", "Bắt đầu ngẩng đầu lúc", 0.8, 8, 0.1)] public static float RiseAt = 5f; // không sớm hơn ContactAt, để kịp ngoạm
    [Tune("Động tác ăn (giây)", "Ngẩng trong bao lâu", 0.3, 6, 0.1)] public static float RiseTime = 5f;
    [Tune("Động tác ăn (giây)", "Nuốt hết lúc", 1.3, 12, 0.1)] public static float SwallowAt = 5.5f;
    [Tune("Động tác ăn (giây)", "Xong bữa lúc", 1.7, 15, 0.1)] public static float BiteTime = 10f;
    [Tune("Động tác ăn (giây)", "Hàm nhích mấy lần", 1, 15, 1)] public static int JawSteps = 6;
    [Tune("Động tác ăn (giây)", "Cú nuốt cuối kéo dài", 0.5, 3, 0.1)] public static float LastGulp = 3f; // khựng lại, há rộng, đớp nốt rồi ngửa đầu nuốt ực; dài hơn một nấc thường thì nuốt hết trễ đi bấy nhiêu

    // Chóng mặt
    [Tune("Chóng mặt", "Choáng mấy giây (0 là tắt)", 0, 5, 0.1)] public static float DizzySeconds = 1f; // tính từ lúc đáp xuống
    [Tune("Chóng mặt", "Vung nhanh cỡ nào thì choáng", 200, 3000, 50)] public static float DizzyThrow = 1000; // pixel mỗi giây
    [Tune("Chóng mặt", "Xoay mấy vòng thì choáng", 0.3, 4, 0.1)] public static float DizzySpins = 0.8f;

    // Thè lưỡi
    [Tune("Thè lưỡi", "Trung bình mấy giây thè một lần", 1, 60, 0.1)] public static float LickEvery = 7.5f;
    [Tune("Thè lưỡi", "Mỗi lần thè khoảng mấy giây", 0.3, 4, 0.05)] public static float LickTime = 2.05f;

    // Đấu trường. Ba số đầu là cách nhìn; từ ArenaSpeed trở xuống là luật chơi do máy chủ giữ, tên và khoảng phải khớp KNOBS trong server/arena.js.
    [Tune("Đấu trường: cách nhìn", "Nhìn xa cỡ nào", 300, 1600, 10)] public static float ArenaView = 620f; // chiều cao cửa sổ thấy được chừng này đơn vị sân
    [Tune("Đấu trường: cách nhìn", "Rắn lớn thì nhìn xa thêm", 0, 400, 10)] public static float ArenaViewGrow = 130f; // nhân với cỡ rắn
    [Tune("Đấu trường: cách nhìn", "Đoán trước đường đi của rắn khác (0 là không)", 0, 1, 0.05)] public static float ArenaGuess = 0f; // 0 là diễn lại những gì đã nhận: trễ một nhịp nhưng mượt; 1 là đúng lúc với rắn của mình nhưng hay giật khi nó đổi hướng
    [Tune("Luật đấu trường", "Tốc độ bò trong sân", 100, 400, 5)] public static float ArenaSpeed = 230f;
    [Tune("Luật đấu trường", "Giữ chuột lao nhanh gấp mấy lần", 1, 6, 0.1)] public static float ArenaDash = 3f;
    [Tune("Luật đấu trường", "Lao được mấy giây thì hết sức", 0.5, 10, 0.1)] public static float ArenaDashFor = 2f;
    [Tune("Luật đấu trường", "Nghỉ mấy giây thì sức đầy lại", 1, 30, 0.5)] public static float ArenaRest = 6f;
    [Tune("Luật đấu trường", "Vòng quẹo rộng cỡ nào", 5, 60, 1)] public static float ArenaTurn = 14f; // số nhỏ thì quẹo gắt
    [Tune("Luật đấu trường", "Rắn lớn thì quẹo rộng thêm", 0, 40, 1)] public static float ArenaTurnGrow = 11f; // nhân với cỡ rắn
    [Tune("Luật đấu trường", "Thân dày cỡ nào (1 là như ngoài desktop)", 0.4, 1.5, 0.05)] public static float ArenaThick = 0.9f; // con mới nở; con lớn thì thon hơn nữa
    [Tune("Luật đấu trường", "Thân dài gấp mấy lần ngoài desktop", 0.5, 3, 0.05)] public static float ArenaLong = 1.1f;
    [Tune("Luật đấu trường", "Chết thì chờ mấy giây", 3, 120, 1)] public static float ArenaWait = 20f;
    [Tune("Luật đấu trường", "Vừa vào được che mấy giây", 0, 10, 0.5)] public static float ArenaShield = 3f;
    [Tune("Luật đấu trường", "Chết mất mấy phần giờ nuôi", 0, 0.3, 0.01)] public static float ArenaLose = 0.04f; // 0,04 là 4%
    [Tune("Luật đấu trường", "Luôn giữ được mấy phần", 0, 1, 0.05)] public static float ArenaKeep = 0.8f; // của số tự nuôi, chết bao nhiêu lần cũng vậy
    [Tune("Luật đấu trường", "Hạt chứa mấy phần số vừa mất", 0, 1, 0.05)] public static float ArenaDrop = 0.8f; // bằng 1 thì rủ nhau chết qua chết lại không lỗ
    [Tune("Luật đấu trường", "Con bé chết để lại mấy giờ nuôi", 0, 2, 0.05)] public static float ArenaLeast = 0.2f; // một icon cỡ vừa là 0,1
    [Tune("Luật đấu trường", "Ăn mấy giờ hạt thì bớt thấm", 1, 50, 1)] public static float ArenaSlow = 5f; // tính trong một ngày; số to thì mau lớn hơn
    [Tune("Luật đấu trường", "Hạt nằm mấy giây thì tan", 5, 120, 5)] public static float ArenaRot = 40f;

    // Âm thanh
    [Tune("Âm thanh", "Tiếng xì khi thè lưỡi to cỡ nào (0 là tắt)", 0, 1, 0.01)] public static float HissVolume = 0.01f;
    [Tune("Âm thanh", "Kiểu xì: 0 êm, 1 gắt, 2 trầm", 0, 2, 1)] public static int HissKind = 1;
    [Tune("Âm thanh", "Tiếng va đập to cỡ nào (0 là tắt)", 0, 1, 0.01)] public static float ThudVolume = 0.5f; // cú mạnh nhất
    [Tune("Âm thanh", "Tiếng của con sóc to cỡ nào (0 là tắt)", 0, 1, 0.01)] public static float SqueakVolume = 0.3f;

    /// <summary>Địa chỉ máy chủ xếp hạng (thư mục server). Để trống thì trò chơi không có phần xếp hạng.</summary>
    public static string RankServer = "https://ran.nvphuong.io.vn";

    // Chuyển động
    [Tune("Chuyển động", "Tốc độ bò", 20, 400, 5)] public static float CrawlSpeed = 80f; // pixel mỗi giây với con cỡ 1
    [Tune("Chuyển động", "Trọng lực", 400, 6000, 100)] public static float Gravity = 5000f;
    [Tune("Chuyển động", "Bò cạnh trên mấy giây thì tuột (0 là không)", 0, 600, 5)] public static float CeilingSlip = 60f; // trung bình, chỉ tính lúc đang ở cạnh trên màn hình

    // Lúc bị nắm lên bằng chuột
    [Tune("Khi bị nắm", "Nặng tay (0,1 là nhẹ tênh)", 0.1, 3, 0.1)] public static float HeldWeight = 1f; // con to tự nặng hơn con bé
    [Tune("Khi bị nắm", "Thân cứng cỡ nào (0 là như dây thừng)", 0, 2, 0.1)] public static float HeldFirm = 0.2f;
    [Tune("Khi bị nắm", "Quẫy mạnh cỡ nào (0 là buông xuôi)", 0, 2, 0.1)] public static float HeldSquirm = 0f;
    [Tune("Khi bị nắm", "Giữ yên mấy giây thì dịu lại", 0.5, 15, 0.5)] public static float HeldCalm = 0.5f;
}

/// <summary>Tên và khoảng kéo của một số trong bảng chỉnh. Số lấy từ mạng về cũng không được ra ngoài khoảng này.</summary>
[AttributeUsage(AttributeTargets.Field)]
sealed class TuneAttribute(string group, string name, double min, double max, double step) : Attribute
{
    public string Group => group;
    public string Name => name;
    public double Min => min;
    public double Max => max;
    public double Step => step;
}
