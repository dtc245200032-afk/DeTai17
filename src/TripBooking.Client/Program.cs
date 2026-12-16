using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.SignalR.Client;
using TripBooking.Shared;

Console.OutputEncoding = Encoding.UTF8;

string apiUrl = Environment.GetEnvironmentVariable("API_URL") ?? "http://localhost:5000/";
string hubUrl = Environment.GetEnvironmentVariable("HUB_URL") ?? "http://localhost:5100/hubs/trips";

Console.WriteLine("===== TRIPBOOKING - PASSENGER CLIENT =====");
Console.Write("Nhập PassengerId (1-3, Enter = 1): ");
int passengerId = int.TryParse(Console.ReadLine(), out var pid) ? pid : 1;

// ---- SignalR: nhận thông báo realtime (đăng ký handler trước khi StartAsync) ----
var connection = new HubConnectionBuilder()
    .WithUrl(hubUrl)
    .WithAutomaticReconnect()
    .Build();

connection.On<TripStatusChangedEvent>("TripStatusChanged", e =>
{
    Console.WriteLine();
    Console.WriteLine($"[REALTIME] Chuyến #{e.TripId} -> {e.Status}"
        + (e.DriverName is null ? "" : $" | Tài xế: {e.DriverName}"));
});

// Kết nối lại tự động thì phải vào lại nhóm hành khách.
connection.Reconnected += async _ => await connection.InvokeAsync("JoinPassenger", passengerId);

try
{
    await connection.StartAsync();
    await connection.InvokeAsync("JoinPassenger", passengerId);
    Console.WriteLine("Đã kết nối SignalR, đang nhận thông báo realtime.");
}
catch (Exception ex)
{
    Console.WriteLine($"Không kết nối được SignalR ({ex.Message}). Vẫn dùng được API nhưng không có thông báo realtime.");
}

using var http = new HttpClient { BaseAddress = new Uri(apiUrl) };

while (true)
{
    Console.WriteLine();
    Console.WriteLine("1. Tạo chuyến xe");
    Console.WriteLine("2. Xem chi tiết chuyến");
    Console.WriteLine("3. Lịch sử chuyến của tôi");
    Console.WriteLine("4. Đổi trạng thái chuyến (InProgress / Completed / Cancelled)");
    Console.WriteLine("5. Tài xế khả dụng");
    Console.WriteLine("0. Thoát");
    Console.Write("Chọn: ");

    string? choice = Console.ReadLine()?.Trim();
    if (choice is null || choice == "0") break;

    try
    {
        switch (choice)
        {
            case "1": await CreateTripAsync(); break;
            case "2": await ShowTripAsync(); break;
            case "3": await ShowHistoryAsync(); break;
            case "4": await ChangeStatusAsync(); break;
            case "5": await ShowDriversAsync(); break;
            default: Console.WriteLine("Lựa chọn không hợp lệ."); break;
        }
    }
    catch (HttpRequestException ex)
    {
        Console.WriteLine($"Không gọi được API ({ex.Message}). Server đã chạy chưa?");
    }
}

await connection.StopAsync();
Console.WriteLine("Đã ngắt kết nối.");

// ======================= các hàm hỗ trợ =======================

async Task CreateTripAsync()
{
    Console.Write("Điểm đi: ");
    string pickup = Console.ReadLine() ?? "";
    Console.Write("Điểm đến: ");
    string dropoff = Console.ReadLine() ?? "";

    var response = await http.PostAsJsonAsync("trips",
        new CreateTripRequest(passengerId, pickup, dropoff), JsonDefaults.Web);

    if (response.IsSuccessStatusCode)
    {
        var trip = await response.Content.ReadFromJsonAsync<Trip>(JsonDefaults.Web);
        Console.WriteLine($"Đã tạo chuyến #{trip?.Id}, trạng thái {trip?.Status}. Đang chờ ghép tài xế...");
    }
    else
    {
        await PrintErrorAsync(response);
    }
}

async Task ShowTripAsync()
{
    int id = ReadInt("Nhập Id chuyến: ");
    var response = await http.GetAsync($"trips/{id}");
    if (!response.IsSuccessStatusCode) { await PrintErrorAsync(response); return; }

    var trip = await response.Content.ReadFromJsonAsync<Trip>(JsonDefaults.Web);
    PrintTrip(trip);
}

async Task ShowHistoryAsync()
{
    var response = await http.GetAsync($"users/{passengerId}/trips");
    if (!response.IsSuccessStatusCode) { await PrintErrorAsync(response); return; }

    var trips = await response.Content.ReadFromJsonAsync<List<Trip>>(JsonDefaults.Web) ?? new();
    if (trips.Count == 0) Console.WriteLine("Chưa có chuyến nào.");
    foreach (var trip in trips) PrintTrip(trip);
}

async Task ChangeStatusAsync()
{
    int id = ReadInt("Nhập Id chuyến: ");
    Console.Write("Trạng thái mới (InProgress / Completed / Cancelled): ");
    string status = Console.ReadLine() ?? "";

    var request = new HttpRequestMessage(HttpMethod.Patch, $"trips/{id}/status")
    {
        Content = JsonContent.Create(new UpdateTripStatusRequest(status), options: JsonDefaults.Web)
    };
    var response = await http.SendAsync(request);

    if (response.IsSuccessStatusCode)
        Console.WriteLine("Cập nhật thành công.");
    else
        await PrintErrorAsync(response);
}

async Task ShowDriversAsync()
{
    var drivers = await http.GetFromJsonAsync<List<Driver>>("drivers/available", JsonDefaults.Web) ?? new();
    if (drivers.Count == 0) Console.WriteLine("Hiện không có tài xế khả dụng.");
    foreach (var d in drivers) Console.WriteLine($"  #{d.Id} {d.Name} - {d.Plate}");
}

static void PrintTrip(Trip? trip)
{
    if (trip is null) return;
    Console.WriteLine($"  Chuyến #{trip.Id} | {trip.Status} | {trip.Pickup} -> {trip.Dropoff}"
        + $" | Tài xế: {(trip.DriverId?.ToString() ?? "chưa có")}"
        + $" | Tạo lúc: {trip.CreatedAt.ToLocalTime():dd/MM/yyyy HH:mm:ss}");
}

static async Task PrintErrorAsync(HttpResponseMessage response)
{
    string body = await response.Content.ReadAsStringAsync();
    Console.WriteLine($"Lỗi HTTP {(int)response.StatusCode}: {body}");
}

static int ReadInt(string prompt)
{
    Console.Write(prompt);
    return int.TryParse(Console.ReadLine(), out var n) ? n : 0;
}
