# Đăng Iconda (Nuôi rắn) lên Microsoft Store

## Bạn tự làm
1. Vào https://storedeveloper.microsoft.com, chọn **Get started for free**, đăng ký tài khoản cá nhân (miễn phí, cần giấy tờ và ảnh mặt).
2. Trong Partner Center tạo app mới, loại **Game** (gói MSIX), giữ tên "Nuôi rắn".
3. Mở **Product identity**, chép ba dòng vào `installer/store.json`: `Package/Identity/Name`, `Package/Identity/Publisher`, `Publisher display name`.
4. Chạy `installer\build.ps1` rồi `installer\store.ps1`, tải `publish\Snake-Store.msix` lên.
5. Điền các phần dưới đây, khai độ tuổi, rồi tự bấm gửi duyệt.

## Mô tả ngắn
Một con rắn sống trên màn hình Windows của bạn: bò, leo cửa sổ, ăn icon và lớn dần mỗi ngày.

## Mô tả
Iconda thả một con rắn nhỏ lên desktop. Nó bò trên thanh tác vụ, leo lên cửa sổ các ứng dụng, nhảy từ cửa sổ này sang cửa sổ kia. Bạn cứ làm việc, nó cứ sống phần nó.

- Kéo một icon ngoài desktop vào con rắn, nó nuốt luôn. Tiêu xong icon hiện lại, file không hề bị đụng tới.
- Dùng chuột nắm nó lên rồi ném đi.
- Rắn lớn dần theo thời gian, lột da, đổi được màu và vân.
- Vào đấu trường gặp rắn của người khác: ai đâm đầu vào thân đối thủ là thua.
- Xem rắn của mình xếp thứ mấy trên bảng xếp hạng.

Chơi một mình thì không cần tài khoản. Đấu trường và bảng xếp hạng cần đăng nhập bằng email và có mạng.

## Từ khoá
iconda, thú cưng desktop, nuôi rắn, rắn, desktop pet, snake, đấu trường

## Quyền riêng tư
Địa chỉ: https://ran.nvphuong.io.vn/quyen-rieng-tu

Tiếng Anh: https://ran.nvphuong.io.vn/privacy

# Bài đăng tiếng Anh (English - United States)

## Product name
Iconda

## Short description
A little snake that lives on your Windows desktop: it crawls, climbs your windows, eats your icons and grows a bit every day.

## Description
Iconda lets a small snake loose on your desktop. It crawls along the taskbar, climbs your app windows and jumps from one to the next. You get on with your work, and it gets on with its life.

- Drag a desktop icon onto the snake and it swallows it whole. The icon comes back once it is digested, and your file is never touched.
- Pick the snake up with the mouse and throw it.
- It grows over time, sheds its skin, and can wear different colors and patterns.
- Enter the arena and meet other players' snakes: run your head into someone else's body and you lose.
- See where your snake stands on the ranking.

You don't need an account to play on your own. The arena and the ranking need an internet connection and an email sign-in.

## Product features (mỗi dòng một ô)
A snake that walks and climbs on your real windows
Eats desktop icons without touching your files
Grows, sheds its skin, changes color and pattern
Online arena for up to 30 players
Ranking of the longest snakes
In English and Vietnamese

## Search terms (mỗi từ một ô)
iconda, desktop pet, snake, virtual pet, screen pet, snake arena, desktop toy

# Dùng chung

## Vì sao cần runFullTrust (Partner Center sẽ hỏi)
Iconda is a desktop pet written in .NET WinForms. It needs full trust to draw a transparent window over the desktop, read the position of other windows so the snake can climb on them, and accept icons dragged from the desktop. When the snake "eats" an icon, the app only covers it on screen for a while. It never deletes, moves, renames or opens the user's files, and shows every icon again when digestion ends or the app closes.

## Ghi chú cho người duyệt
Iconda is the Store name; the app is in English and Vietnamese, and its Vietnamese title is "Nuôi rắn" ("raising a snake"). The round button with two letters at the top right of the main window switches the language. The app starts with a small window and a tray icon. The snake appears on the desktop. Drag any desktop icon onto the snake to feed it. The arena and leaderboard need an account with an email code; everything else works without signing in.
