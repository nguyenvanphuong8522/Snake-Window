# Máy chủ xếp hạng, tài khoản và đấu trường

| File | Để làm gì |
|---|---|
| `worker.js` | Máy chủ, chạy trên Cloudflare Workers |
| `arena.js` | Luật chơi của đấu trường; mọi con số để chỉnh nằm ở đầu file |
| `schema.sql` | Bảng dữ liệu trong D1 |
| `wrangler.toml` | Cấu hình khi đưa lên mạng |
| `local.mjs` | Chạy thử trên máy, không cần tài khoản |
| `trang/` | Trang giới thiệu Iconda (tiếng Việt ở `/`, tiếng Anh ở `/en/`), Cloudflare trả thẳng, không qua `worker.js` |
| `test.mjs`, `arena.test.mjs` | Bài thử tự động |

## Chạy thử trên máy (cần Node 24)

Bấm đúp shortcut **Chơi thử rắn** ngoài desktop rồi bấm một nút: nó tự build bản Tune, bật sân thử và mở app; app tự đăng nhập tài khoản thử nên vào sân được ngay; thoát app 1 hoặc đóng cửa sổ đó là tắt hết. Mất shortcut thì tạo lại:

    powershell -ExecutionPolicy Bypass -File server/choi-thu.ps1 -Shortcut

Tự gõ lệnh thì:

    node server/local.mjs
    dotnet run -c Tune

Bản Tune luôn gọi tới `http://localhost:8787`, không bao giờ gửi số thử lên bảng thật. Chạy bài thử: `node --test server/test.mjs server/arena.test.mjs`.

Muốn đưa hai con của mình vào chung một sân: bấm chuột phải vào rắn (hay icon ở khay), chọn **Mở app thứ hai**. App 2 có file lưu riêng (`app2/save.json` cạnh `Snake.exe`) và tài khoản thử riêng, cũng tự đăng nhập. Cửa sổ sân nào đang được chọn thì con đó nghe chuột.

Muốn có vài con rắn thử trong đấu trường thì thêm số con: `node server/local.mjs 8787 6`. Trên mạng không bao giờ có rắn thử.

## Trên mạng

Đang chạy ở https://ran.nvphuong.io.vn (`GET /top` để xem bảng). Sửa `worker.js` xong thì chạy trong thư mục `server`:

    npx wrangler deploy

Nếu `schema.sql` có bảng hay chỉ mục mới thì chạy lệnh này trước (chỉ thêm cái còn thiếu, không đụng dữ liệu đang có):

    npx wrangler d1 execute nuoi-ran --remote --file=./schema.sql

Bảng lập trước bản 1.25.0 thiếu ba cột của đấu trường. Chạy đúng một lần, trước khi đưa `worker.js` mới lên:

    npx wrangler d1 execute nuoi-ran --remote --file=./them-cot-1.25.sql

Bảng lập trước bản 1.27.0 thiếu cột tài khoản và cách xếp theo chiều dài, cũng chạy đúng một lần, trước khi đưa `worker.js` mới lên:

    npx wrangler d1 execute nuoi-ran --remote --file=./them-cot-1.27.sql

Bảng lập trước bản 1.29.0 thiếu cột số giờ lớn lên (từ bản đó rắn dài mãi không dừng), cũng chạy đúng một lần, ngay trước khi đưa `worker.js` mới lên:

    npx wrangler d1 execute nuoi-ran --remote --file=./them-cot-1.29.sql

Dựng lại từ đầu ở tài khoản khác: `npx wrangler login`, `npx wrangler d1 create nuoi-ran` rồi dán `database_id` vào
`wrangler.toml`, `npx wrangler d1 execute nuoi-ran --remote --file=./schema.sql`, sửa `routes` thành tên miền của mình,
`npx wrangler deploy`, cuối cùng điền địa chỉ vào `RankServer` trong `src/Config.cs` và build lại bộ cài.

## Xoá một cái tên không hợp

    npx wrangler d1 execute nuoi-ran --remote --command "DELETE FROM players WHERE name = 'Tên cần xoá'"

Người đó vẫn vào lại được bằng tên khác.

## Luật tính điểm

Số giờ được công nhận không quá 24 giờ cộng thời gian thật từ lúc tham gia. Nếu đổi `GrowHours` hay `MealHours` trong
`src/Config.cs` thì sửa `GROW_HOURS`, `BEST_MEAL` ở đầu `worker.js` cho khớp.

## Tài khoản

- Mật khẩu được băm chậm ngay trên máy người chơi, máy chủ băm thêm lần nữa rồi mới cất. Không ai đọc lại được, kể cả chủ máy chủ.
- Mỗi tài khoản chỉ có một máy đang đăng nhập; máy vào sau thay máy trước, để một con rắn không lớn ở hai nơi.
- Gõ sai 10 lần liền thì tài khoản bị khoá đăng nhập 10 phút; máy đang đăng nhập vẫn lưu bình thường.
- Tên tài khoản là email. Đăng ký và quên mật khẩu đều cần mã 6 số gửi qua thư; mã sống 15 phút, gõ sai 5 lần là hỏng.
- Tài khoản lập ở bản 1.17.0 dùng tên đăng nhập, không có email nên không lấy lại mật khẩu được; trong trò chơi có nút chuyển sang email.
- Máy nào còn đăng nhập thì đổi được mật khẩu mà không cần mã.
- Mỗi email nhận nhiều nhất 5 thư một ngày, mỗi địa chỉ mạng xin được 10, cả máy chủ gửi nhiều nhất 95 (gói miễn phí của Resend là 100).
- Cột `save` có cả khoá xếp hạng của người chơi, để sang máy khác vẫn giữ chỗ trên bảng.

Xoá một tài khoản khi người chơi yêu cầu:

    npx wrangler d1 execute nuoi-ran --remote --command "DELETE FROM accounts WHERE user = 'email'; DELETE FROM codes WHERE user = 'email'"

## Đấu trường

- Cả sân nằm trong bộ nhớ của một Durable Object tên `Arena`. Có người thì chạy, người cuối cùng ra khoảng nửa phút sau thì nghỉ.
- Máy chủ quyết định mọi thứ: rắn ở đâu, ai chết, bao giờ hồi sinh. Biệt danh và cỡ rắn lấy từ bảng `players`, không nhận từ máy người chơi.
- Gói miễn phí mỗi ngày cho 100 000 lượt (20 tin người chơi gửi lên tính một lượt, tin gửi về không tính) và 13 000 GB-giây (một sân mở suốt ngày hết 10 800). Dùng gần hết thì sân tự đóng tới 7 giờ sáng, xem `ARENA_CALLS`, `ARENA_SECONDS` trong `worker.js`.
- Chết thì mất 4% số giờ nuôi và để lại hạt, ăn hạt thì được cộng giờ; càng ăn nhiều trong ngày càng ít thấm. Các số để cân bằng nằm trong `RULES` ở đầu `arena.js`. Phần cho hay lấy ghi ở cột `arena` của bảng `players`, tách khỏi giờ tự nuôi; bảng xếp theo chiều dài nên tính cả phần này.
- Bản trước 1.25.0 không vào sân được nữa, nó báo người chơi tải bản mới. Đổi cách máy chủ và app nói chuyện thì tăng số `v` trong tin `hello` ở cả hai bên.
- Đưa bản mới lên thì mọi người đang chơi bị ngắt rồi tự nối lại, điểm trong sân tính lại từ đầu.

## Gửi thư

1. Tạo tài khoản ở resend.com, thêm tên miền `mail.nvphuong.io.vn` và các bản ghi DNS mà trang đó đưa ra.
2. Tạo API key chỉ có quyền gửi, rồi chạy trong thư mục `server`: `npx wrangler secret put RESEND_KEY` và dán khoá vào.

Chưa có khoá thì mọi thứ khác vẫn chạy, chỉ phần gửi mã báo là chưa mở. Chạy thử trên máy thì mã hiện ngay ở cửa sổ `local.mjs`.
