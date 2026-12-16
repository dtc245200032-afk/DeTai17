# TripBooking – Hệ thống đặt chuyến xe và phân phối tài xế (Đề tài 17)

Phiên bản làm đến phần đã học (chương 1–6): **REST API + RabbitMQ + Worker + SignalR**.
Dữ liệu đang lưu **trong bộ nhớ** (chưa có database).

## Kiến trúc

```text
Passenger Client ──HTTP──> Trip API ──(trip.matching)──> RabbitMQ ──> Matching Worker
       ^                      │  ^                                        │
       │ SignalR              │  └──── HTTP: GET drivers, POST match ─────┘
       │                      └─(trip.events, fanout)─> RabbitMQ
       └──── Notification Service <───────────────────────┘
```

| Project | Vai trò | Cổng |
|---|---|---|
| `TripBooking.Api` | REST API, giữ dữ liệu chuyến/tài xế, publish message và sự kiện | 5000 |
| `TripBooking.Worker` | Nhận yêu cầu từ `trip.matching`, chọn tài xế (Id nhỏ nhất đang rảnh), báo API gán tài xế | – |
| `TripBooking.Notification` | Nhận sự kiện từ `trip.events`, đẩy realtime qua SignalR Hub `/hubs/trips` | 5100 |
| `TripBooking.Client` | Console của hành khách: tạo chuyến, xem, lịch sử, đổi trạng thái, nhận thông báo | – |
| `TripBooking.Shared` | Model, DTO, thông điệp, tên queue/exchange dùng chung | – |

### Luồng chạy
1. Client `POST /trips` → API lưu chuyến `Requested`, gửi `MatchRequestMessage` vào queue `trip.matching`, phát sự kiện, trả `201`.
2. Worker nhận message → lấy tài xế khả dụng → `POST /internal/trips/{id}/match` → chuyến thành `Matched`, API phát sự kiện.
3. Notification Service nhận sự kiện → gửi `TripStatusChanged` tới nhóm SignalR của hành khách → Client in `[REALTIME] ...`.
4. `PATCH /trips/{id}/status` để chuyển `InProgress` → `Completed` hoặc `Cancelled` (tài xế được trả về khả dụng).

Hết tài xế thì Worker `nack` + requeue sau 3 giây và thử lại cho tới khi có tài xế rảnh.

### Quy tắc trạng thái
`Requested → Matched | Cancelled`, `Matched → InProgress | Cancelled`, `InProgress → Completed`. Chuyển sai trả `409`.
`Requested` và `Matched` do hệ thống đặt, `PATCH` không được đặt thủ công (trả `400`).

## API

| Method | Đường dẫn | Mã trả về |
|---|---|---|
| POST | `/trips` | 201, 400, 503 (RabbitMQ chưa sẵn sàng) |
| GET | `/trips/{id}` | 200, 404 |
| GET | `/users/{userId}/trips` | 200, 404 |
| PATCH | `/trips/{id}/status` | 200, 400, 404, 409 |
| GET | `/drivers/available` | 200 |
| POST | `/internal/trips/{id}/match` | chỉ Worker dùng |

Dữ liệu mẫu: hành khách Id 1–3, tài xế Id 1–3. Có sẵn các request mẫu trong `requests.http`.

## Chạy thử

Yêu cầu: .NET SDK 8 (nếu máy dùng bản khác, đổi `TargetFramework` trong các `.csproj` và các version package cho khớp) và Docker để chạy RabbitMQ.

```bash
# 1. RabbitMQ (giao diện quản lý: http://localhost:15672, guest/guest)
docker run -d --name rabbitmq -p 5672:5672 -p 15672:15672 rabbitmq:3-management

# 2. Mở 4 terminal tại thư mục chứa TripBooking.sln, chạy lần lượt:
dotnet run --project src/TripBooking.Notification
dotnet run --project src/TripBooking.Api
dotnet run --project src/TripBooking.Worker
dotnet run --project src/TripBooking.Client
```

Thử nghiệm gợi ý:
- Chạy hai Client với PassengerId khác nhau: mỗi người chỉ nhận thông báo chuyến của mình.
- Tắt Worker, tạo chuyến (vẫn `Requested`), bật lại Worker: chuyến được ghép (message vẫn nằm trong queue).
- Chạy hai Worker: chúng cạnh tranh nhận message.
- Tạo 4 chuyến liên tiếp (chỉ 3 tài xế): chuyến thứ 4 chờ cho tới khi một chuyến `Completed`/`Cancelled`.

Nếu đổi cổng, sửa `applicationUrl` trong `Properties/launchSettings.json`, `Api:BaseUrl` trong `TripBooking.Worker/appsettings.json`, hoặc đặt biến môi trường `API_URL`, `HUB_URL` cho Client.

## Phần chưa làm (chưa học)

- **Database** (EF Core): hiện `TripStore` giữ dữ liệu trong RAM, nên Worker phải gọi API để lấy tài xế và gán chuyến. Khi có DB dùng chung, thay `TripStore` bằng `DbContext`, cho Worker đọc/ghi thẳng DB và bỏ endpoint `/internal/...`. Đề tài yêu cầu Worker → Database nên đây là bước nâng cấp tiếp theo.
- Xác thực người dùng (hiện ai cũng có thể nhập `passengerId` bất kỳ), tài xế đổi trạng thái khả dụng, ghép tài xế theo khoảng cách.

## Đưa lên Git

```bash
git init
git add .
git commit -m "Khởi tạo hệ thống đặt chuyến xe (API, Worker, Notification, Client)"
git branch -M main
git remote add origin <url-repo-cua-ban>
git push -u origin main
```

`bin/` và `obj/` đã được `.gitignore` loại trừ.
