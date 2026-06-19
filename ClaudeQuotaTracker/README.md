# Claude Quota Tracker

Ứng dụng **system tray** (.NET 8 / WinForms, chỉ chạy trên Windows) hiển thị hạn mức
sử dụng Claude Code theo thời gian thực: một icon vòng tròn ở khay hệ thống, một widget
nổi và popup chi tiết. Không có cửa sổ chính.

## 🚀 Cách chạy

```bash
cd ClaudeQuotaTracker          # thư mục project, dưới repo root một cấp
dotnet run                     # build + chạy
dotnet build                   # chỉ build
```

File exe sau khi build:
```
ClaudeQuotaTracker\bin\Debug\net8.0-windows\ClaudeQuotaTracker.exe
```

App chạy đơn-bản (single instance): mở bản thứ hai chỉ hiện message box rồi thoát. Khi
chạy lại cần kill tiến trình cũ trước:
```powershell
Stop-Process -Name ClaudeQuotaTracker -Force
```

## 🔐 Xác thực — dùng chung tài khoản với Claude Code

App **không** cần API key hay session cookie của claude.ai. Nó đọc OAuth access token mà
Claude Code lưu sẵn tại:
```
%USERPROFILE%\.claude\.credentials.json   →  claudeAiOauth.accessToken
```
rồi gọi `GET https://api.anthropic.com/api/oauth/usage` với header
`Authorization: Bearer <token>` và `anthropic-beta: oauth-2025-04-20`.

Token được đọc lại ở **mỗi lần fetch** vì Claude Code xoay vòng token định kỳ.

### Nếu chưa có token
1. Cài Claude Code và mở terminal, chạy lệnh `claude`
2. Gõ `/login`, làm theo hướng dẫn trên trình duyệt
3. Mở **Cài đặt** trong app → bấm **Test kết nối**

### Khi app báo "Token hết hạn" (HTTP 401)
Chỉ cần mở Claude Code chạy một lệnh bất kỳ để token tự refresh — app sẽ tự nhận lại ở
lần fetch kế tiếp.

## 📌 Tìm tray icon

App chạy **ẩn**, chỉ hiện icon ở khay hệ thống (góc phải taskbar):
- Tìm icon **vòng tròn** màu xám/xanh/cam/đỏ
- Nếu không thấy: bấm **mũi tên ↑** (Show hidden icons) và tìm trong danh sách

### Màu icon theo mức sử dụng
- 🟢 **Xanh**: < 70%
- 🟠 **Cam**: 70–84%
- 🔴 **Đỏ**: ≥ 85%
- ⚫ **Xám**: chưa có dữ liệu / lỗi

### Tương tác
- **Chuột trái**: mở popup trạng thái (2 vòng gauge: phiên 5 giờ + tuần)
- **Chuột phải**: menu
  - **Trạng thái** — xem chi tiết ngay
  - **Lịch sử** — bảng 7 ngày
  - **Cài đặt** — cấu hình
  - **Ẩn/Hiện widget** — bật/tắt widget nổi
  - **Xem log** — mở file log hôm nay
  - **Thoát**

## 📊 Hai cửa sổ hạn mức

Toàn bộ UI xoay quanh hai khung thời gian do API trả về:
- **`five_hour`** (phiên 5 giờ) — vòng ngoài của widget, và vòng trên tray icon
- **`seven_day`** (tuần) — vòng trong của widget

Mỗi khung là một phần trăm `utilization` (0–100) kèm thời điểm reset.

## ⚙️ Cài đặt

Chuột phải tray icon → **Cài đặt**:
- **Tần suất cập nhật**: 30–600 giây (mặc định 30s)
- **Ngưỡng cảnh báo**: 50–95% (mặc định 80%) — vượt ngưỡng sẽ hiện thông báo một lần
- **Thông báo khi vượt ngưỡng**: bật/tắt balloon cảnh báo
- **Tự chạy cùng Windows**: thêm/xóa khóa `HKCU\...\Run`

## 🗂️ Dữ liệu cục bộ

Tất cả nằm trong `%APPDATA%\ClaudeQuotaTracker\`:
| File | Nội dung |
|------|----------|
| `settings.json` | Cấu hình + vị trí widget |
| `quota_data.db` | SQLite, một dòng mỗi khi số liệu thay đổi (giữ 30 ngày) |
| `logs\app-yyyyMMdd.log` | Log (giữ 7 ngày) |

Muốn reset toàn bộ trạng thái: xóa các file trong thư mục trên.

## 🛡️ Khả năng chịu lỗi (rate-limit)

`QuotaService` xử lý giới hạn API khá kỹ:
- `SemaphoreSlim` tuần tự hóa các lần fetch đồng thời (timer / click popup / Test kết nối)
- Throttle tối thiểu 10s giữa hai lần fetch
- Backoff leo thang khi gặp 429 (60s → 10 phút, nhân đôi dần). **Cố tình bỏ qua**
  `Retry-After: 0` vì server hay trả giá trị này một cách vô nghĩa
- Cache `_lastGoodData`: khi lỗi tạm thời vẫn hiện số liệu thật thay vì màn hình lỗi
- 401 thì bỏ qua cache (vì người dùng cần hành động để refresh token)

## 🧱 Kiến trúc

DI thủ công trong `Program.cs` ghép bốn service vào `MainTrayForm` (bộ điều phối).

```
ClaudeQuotaTracker/
├── Models/        QuotaData, AppSettings, ApiResponse (OauthUsageResponse)
├── Services/      QuotaService, DatabaseService, SettingsService,
│                  WindowsStartupService, LogService
├── Forms/         MainTrayForm, FloatingWidgetForm, PopupForm,
│                  SettingsForm, HistoryForm
├── UI/            Theme, RingGauge
└── Program.cs     entry point + single-instance mutex
```

## 📦 NuGet

- **Microsoft.Data.Sqlite** 10.0.9 — lưu lịch sử
- **Newtonsoft.Json** 13.0.4 — settings + parse API

## 🐛 Xử lý sự cố

| Vấn đề | Cách xử lý |
|--------|-----------|
| Không thấy tray icon | Mở "Show hidden icons" trên taskbar, hoặc kill & chạy lại |
| Báo token hết hạn (401) | Mở Claude Code chạy một lệnh bất kỳ để refresh token |
| Rate limited (429) | App tự lùi và thử lại; vẫn hiển thị số liệu gần nhất |
| Lỗi DB | Xóa `quota_data.db` trong `%APPDATA%\ClaudeQuotaTracker\`, mở lại app |

---

**Nền tảng**: net8.0-windows (Windows 10/11)
