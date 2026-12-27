namespace SnakePet;

/// <summary>Các đoạn mã chạy trên card màn hình để vẽ sân đấu. Phần tô da rắn theo đúng công thức của SnakePainter.</summary>
static class ArenaShaders
{
    static readonly string[] Entries = ["WholeVS", "GroundPS", "BodyVS", "BodyPS", "HeadPS", "ShadePS", "NothingPS", "ShapeVS", "ShapePS", "ShapeShadePS", "PictureVS", "PicturePS", "LayerPS"];

    /// <summary>Mã đã dịch, theo tên. Dịch một lần ở luồng khác ngay khi có người hỏi tới, để cửa sổ không khựng lúc mở.</summary>
    public static Task<Dictionary<string, byte[]>> Compiled => Made.Value;
    static readonly Lazy<Task<Dictionary<string, byte[]>>> Made = new(() => Task.Run(() =>
        Entries.AsParallel().Select(e => (Name: e, Code: Gpu.Compile(Code, e, e.EndsWith("PS")))).ToDictionary(e => e.Name, e => e.Code)));

    const string Code = """
        cbuffer Frame : register(b0) { float2 Size, Eye; float Zoom, Field; float2 _0; };
        cbuffer Item : register(b1)
        {
            float4 Back, Flank, Saddle, Rim;          // bộ màu của con rắn
            uint Base, Last; int Kind; float Age;     // chỗ bắt đầu trong Data, khúc cuối cùng, vân da, tuổi
            float Spacing, HeadRadius, Grain, Line;   // khoảng cách hai đốt, bán kính đầu, cỡ vảy, bề dày viền
            float4 Box;                               // chỗ đặt hình: trái, trên, rộng, cao
            float2 Shift; float Alpha; uint First;
        };
        Buffer<float4> Data : register(t0);
        Texture2D Picture : register(t1);
        SamplerState Smooth : register(s0);

        float4 Place(float2 p) { return float4(p.x / Size.x * 2 - 1, 1 - p.y / Size.y * 2, 0, 1); }

        // Hình chữ nhật ôm lấy đoạn từ a tới b: chừa ra r ở hai bên, ends ở hai đầu.
        float2 Around(float2 a, float2 b, float r, float ends, uint v)
        {
            float2 d = b - a;
            float far = length(d);
            d = far > 1e-3 ? d / far : float2(1, 0);
            return a + d * (v & 1 ? far + ends : -ends) + float2(-d.y, d.x) * (v & 2 ? r : -r);
        }

        // ---------------------------------------------------------------- nền sân

        float4 WholeVS(uint v : SV_VertexID) : SV_Position { return float4(v & 1 ? 1 : -1, v & 2 ? -1 : 1, 0, 1); }

        float HexAway(float2 q) { q = abs(q); return max(q.x * 0.8660254 + q.y * 0.5, q.y); } // khoảng cách kiểu lục giác, tới cạnh là 0.866

        float4 GroundPS(float4 at : SV_Position) : SV_Target
        {
            const float Cell = 60, Wall = 16, Tall = 1.7320508;
            float2 p = (at.xy - Size / 2) / Zoom + Eye, u = p / Cell, unit = float2(3, Tall);
            float2 even = u - round(u / unit) * unit, odd = u - unit / 2;
            odd -= round(odd / unit) * unit;
            bool mine = dot(even, even) < dot(odd, odd);
            float away = HexAway(mine ? even : odd), px = Cell * Zoom;
            float3 color = float3(228, 220, 190);
            if (mine) color = lerp(color, float3(234, 227, 200), saturate(0.5 + (0.8 * 0.8660254 - away) * px));
            color = lerp(color, float3(214, 204, 168), saturate(0.5 + max(1.2, 3 * Zoom) / 2 - (0.8660254 - away) * px));
            float far = (length(p) - Field) * Zoom;
            color = lerp(color, float3(128, 108, 70), saturate(far + 0.5));
            color = lerp(color, float3(74, 82, 54), saturate(far - Wall * Zoom + 0.5));
            return float4(color / 255, 0);
        }

        // ---------------------------------------------------------------- thân rắn

        // Thân là một dải băng liền từ đuôi lên đầu, hai khúc kề nhau dùng chung một cạnh nên điểm ảnh nào cũng được tô đúng một lần;
        // chỗ thân vắt lên thân thì khúc gần đầu nằm trên. Một điểm trong Data gồm: chỗ của nó, vị trí dọc thân tính theo đốt, bán kính.
        // Khúc này nằm giữa p[2] và p[3]; mấy điểm hai bên đi kèm để từng điểm ảnh khỏi phải tra lại trong Data.
        struct Piece { float4 at : SV_Position; nointerpolation float4 p[6] : POINTS; nointerpolation uint i : PIECE; };

        // Một góc của dải băng: đi ngang ra từ điểm thứ j, theo đường chia đôi góc giữa hai khúc gặp nhau ở đó.
        float2 Corner(uint j, float side)
        {
            float4 a = Data[Base + max(j, 1) - 1], b = Data[Base + j], c = Data[Base + min(j + 1, Last + 1)];
            float2 u = b.xy - a.xy, w = c.xy - b.xy;
            u = length(u) > 0.01 ? normalize(u) : 0;
            w = length(w) > 0.01 ? normalize(w) : 0;
            float2 way = u + w;
            float far = length(way), r = max(a.w, max(b.w, c.w)) + 1;
            way = far > 0.1 ? way / far : float2(1, 0);
            return b.xy + float2(-way.y, way.x) * side * r / max(far / 2, 0.5) + way * (j == 0 ? -r : j > Last ? r : 0); // hai đầu thì chừa chỗ cho bo tròn
        }

        Piece BodyVS(uint v : SV_VertexID, uint n : SV_InstanceID)
        {
            uint i = First - n;
            Piece o;
            o.at = Place(Corner(i + (v & 1), v & 2 ? 1 : -1) + Shift);
            o.i = i;
            for (int k = 0; k < 6; k++) o.p[k] = Data[Base + clamp((int)i + k - 2, 0, (int)Last + 1)];
            return o;
        }

        // Bóng: trước hết ghi độ đậm vào kênh độ đục (chỗ nào nhiều khúc phủ lên thì lấy khúc đậm nhất), rồi nhân nền tối đi theo đó.
        float4 ShadePS(Piece p) : SV_Target
        {
            float cover = 0;
            [unroll] for (int k = 1; k < 4; k++)
            {
                float4 a = p.p[k], d = p.p[k + 1] - a;
                float2 q = p.at.xy - Shift - a.xy;
                float t = saturate(dot(q, d.xy) / max(dot(d.xy, d.xy), 1e-4));
                cover = max(cover, saturate(0.5 - length(q - t * d.xy) + a.w + t * d.w));
            }
            return float4(0, 0, 0, cover * Alpha);
        }
        float4 NothingPS() : SV_Target { return 0; }

        float Eased(float x) { x = saturate(x); return x * x * (3 - 2 * x); }
        float Within(float away, float reach, float sharp) { return saturate((reach - away) * sharp + 0.5); }

        void Marks(float along, float around, out float saddle, out float rim, out float spot)
        {
            saddle = rim = spot = 0;
            if (Kind == 1) // hoa văn thoi
            {
                float across = abs(frac(along / 3.4) - 0.5), diamond = across * 1.5 + around * 1.3;
                float2 s = float2((0.5 - across) / 0.17, (around - 0.55) / 0.09);
                saddle = Within(diamond, 0.7, 7);
                rim = Within(diamond, 0.9, 7) - saddle;
                spot = saturate((1 - dot(s, s)) * 1.5);
            }
            else if (Kind == 2) // lưới
            {
                float u = along / 3.6, v = around * 1.25, a = abs(frac(u + v) - 0.5), b = abs(frac(u - v) - 0.5), thread = 0.5 - max(a, b);
                saddle = Within(thread, 0.085, 14);
                rim = Within(thread, 0.17, 14) - saddle;
                spot = Within(a + b, 0.13, 12);
            }
            else if (Kind == 3) // khoang
            {
                float d = abs(frac(along / 3.4) - 0.5);
                saddle = Within(d, 0.19, 16);
                rim = Within(d, 0.27, 16) - saddle;
            }
            else if (Kind == 4) // sọc
            {
                float d = min(around, abs(around - 0.4));
                saddle = Within(d, 0.06, 24);
                rim = Within(d, 0.115, 24) - saddle;
            }
            else if (Kind == 5) // đốm
            {
                float x1 = (frac(along / 2.6) - 0.5) * 2.6, x2 = (frac(along / 2.6 + 0.5) - 0.5) * 2.6, low = around - 0.42;
                float d = min(sqrt(x1 * x1 + around * around * 30), sqrt(x2 * x2 + low * low * 30));
                saddle = Within(d, 0.62, 6);
                rim = Within(d, 0.88, 6) - saddle;
            }
        }

        float3 Hide(float radius, float place, float around)
        {
            const float3 Belly = float3(232, 222, 172) / 255;
            float x = -place * Spacing / HeadRadius, head = Eased((x + 2.6) / 1.6), body = 1 - head, saddle, rim, spot;
            bool diamond = Kind == 1;
            Marks(place, around, saddle, rim, spot);
            float3 color = lerp(Back.rgb, Flank.rgb, saturate((around - 0.3) * 4));
            color = lerp(color, Rim.rgb, rim * (diamond ? 0.8 * Age : 0.4 + 0.4 * Age) * body);
            color = lerp(color, Saddle.rgb, max(saddle * (0.55 + 0.45 * Age), spot * (diamond ? 0.85 * Age : 0.6 + 0.3 * Age)) * body);

            float crown = saturate((0.22 - around) * 9 + 0.3) * (1 - Eased((x - 1.4) / 1.2));
            float stripe = saturate((0.07 - abs(around - 0.43)) * 30) * Eased((x + 2.8) / 0.9) * saturate((1.2 - x) * 4);
            color = lerp(color, Saddle.rgb, max(crown * 0.75 * head, stripe * 0.95) * (0.3 + 0.7 * Age));

            float along = place * Spacing / (3.6 * Grain), girth = around * 3.14159265 * radius / (3.6 * Grain);
            float net = max(abs(frac(along + girth) - 0.5), abs(frac(along - girth) - 0.5)) * 2, plate = abs(frac(along * 0.8) - 0.5) * 2;
            float belly = saturate((around - (0.7 - head * 0.12)) * 12 + 0.5);
            return lerp(color * (1 - (1 - head * 0.5) * (0.08 + 0.14 * Age) * net * net), Belly * (1 - body * plate * plate * plate * 0.22), belly);
        }

        // Các khúc liền nhau phủ lên một điểm ảnh cùng góp phần thì da mới liền một mặt.
        struct Sum { float3 all; float total, edge; };

        void Add(float2 at, float4 a, float4 b, inout Sum s)
        {
            float4 d = b - a;
            float2 q = at - a.xy;
            float t = saturate(dot(q, d.xy) / max(dot(d.xy, d.xy), 1e-4)), away = length(q - t * d.xy), radius = a.w + t * d.w, part = away / radius;
            if (away - radius >= 0.5) return;
            float w = max(0.03, 1.03 - part);
            w *= w; w *= w;
            s.all += w * float3(a.z + t * d.z, (q.x * d.y - q.y * d.x) / max(length(d.xy), 0.01) / radius, radius);
            s.total += w;
            s.edge = min(s.edge, away - radius);
        }

        float4 Paint(Sum s)
        {
            if (s.total == 0) discard;
            s.all /= s.total;
            float across = clamp(s.all.y, -1, 1), light = 1.1 - across * across * 0.32;
            float3 color = min(Hide(s.all.z, s.all.x, abs(asin(across)) / 3.14159265) * light, 1);
            color = lerp(float3(34, 42, 20) / 255, color, saturate(0.5 - Line - s.edge));
            return float4(color, 1) * saturate(0.5 - s.edge);
        }

        static const Sum Empty = { 0, 0, 0, 0, 1e9 };

        float4 BodyPS(Piece p) : SV_Target
        {
            Sum s = Empty;
            [unroll] for (int k = 0; k < 5; k++) Add(p.at.xy, p.p[k], p.p[k + 1], s);
            return Paint(s);
        }

        float4 HeadPS(Piece p) : SV_Target
        {
            Sum s = Empty;
            int i = p.i, from = max(0, i - 7), to = min((int)Last, i + 7);
            float4 a = Data[Base + from];
            [loop] for (int j = from; j <= to; j++)
            {
                float4 b = Data[Base + j + 1];
                Add(p.at.xy, a, b, s);
                a = b;
            }
            return Paint(s);
        }

        // ---------------------------------------------------------------- mắt, lưỡi, chấm tròn, thanh sức

        // Mỗi hình ba ô trong Data: hai đầu; hai bề dày và loại hình; màu.
        struct Mark { float4 at : SV_Position; nointerpolation uint n : MARK; };

        Mark ShapeVS(uint v : SV_VertexID, uint n : SV_InstanceID)
        {
            uint k = Base + n * 3;
            float4 ends = Data[k], size = Data[k + 1];
            Mark o;
            float r = max(size.x, size.y) + 1;
            o.at = Place((size.z > 0 ? Around(ends.xy - ends.zw, ends.xy + ends.zw, r, 1, v) : Around(ends.xy, ends.zw, r, r, v)) + Shift);
            o.n = k;
            return o;
        }

        float Cover(Mark m)
        {
            float4 ends = Data[m.n], size = Data[m.n + 1];
            float2 q = m.at.xy - Shift - ends.xy;
            float away;
            if (size.z > 0) // bầu dục: tâm, nửa trục dài, nửa trục ngắn
            {
                float wide = length(ends.zw);
                float2 way = ends.zw / wide, r = float2(wide, size.x);
                q = float2(dot(q, way), dot(q, float2(-way.y, way.x)));
                float k = length(q / r), g = length(q / (r * r));
                away = g > 1e-5 ? k * (k - 1) / g : -min(r.x, r.y);
            }
            else // thanh bo tròn hai đầu
            {
                float2 d = ends.zw - ends.xy;
                float t = saturate(dot(q, d) / max(dot(d, d), 1e-4));
                away = length(q - t * d) - lerp(size.x, size.y, t);
            }
            return saturate(0.5 - away);
        }
        float4 ShapePS(Mark m) : SV_Target { return Data[m.n + 2] * Cover(m); }
        float4 ShapeShadePS(Mark m) : SV_Target { return float4(0, 0, 0, Cover(m) * Alpha); }

        // ---------------------------------------------------------------- hình có sẵn: tên, bảng điểm, chữ

        struct Print { float4 at : SV_Position; float2 uv : UV; };

        Print PictureVS(uint v : SV_VertexID)
        {
            Print o;
            o.uv = float2(v & 1, v >> 1);
            o.at = Place(Box.xy + o.uv * Box.zw);
            return o;
        }
        float4 PicturePS(Print p) : SV_Target { return Picture.Sample(Smooth, p.uv) * Alpha; }
        float4 LayerPS(Print p) : SV_Target { return Picture.Load(int3(p.at.xy, 0)) * Alpha; }
        """;
}
