using System.Text.Json.Serialization;
using TripBooking.Api;
using TripBooking.Shared;

var builder = WebApplication.CreateBuilder(args);

// Enum trả về dạng chuỗi ("Requested") thay vì số.
builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

builder.Services.AddSingleton<TripStore>();
builder.Services.AddSingleton<RabbitMqPublisher>();

var app = builder.Build();

// Lưu kết quả thay đổi thành công -> phát sự kiện cho Notification Service.
async Task<IResult> Respond(StoreResult result, TripStore store, RabbitMqPublisher publisher)
{
    switch (result.Outcome)
    {
        case Outcome.NotFound:
            return Results.NotFound();
        case Outcome.Conflict:
            return Results.Conflict(new { message = result.Error });
    }

    try
    {
        await publisher.PublishEventAsync(store.ToEvent(result.Trip!));
    }
    catch (Exception ex)
    {
        // Dữ liệu đã đổi thành công; chỉ thông báo realtime bị lỡ.
        app.Logger.LogWarning(ex, "Không phát được sự kiện cho chuyến {TripId}", result.Trip!.Id);
    }

    return Results.Ok(result.Trip);
}

// 1. Tạo yêu cầu chuyến xe + đưa yêu cầu ghép tài xế vào RabbitMQ
app.MapPost("/trips", async (CreateTripRequest request, TripStore store, RabbitMqPublisher publisher) =>
{
    if (string.IsNullOrWhiteSpace(request.Pickup) || string.IsNullOrWhiteSpace(request.Dropoff))
    {
        return Results.BadRequest(new { message = "Điểm đi và điểm đến không được để trống" });
    }

    if (!store.PassengerExists(request.PassengerId))
    {
        return Results.BadRequest(new { message = $"Không tồn tại hành khách có Id = {request.PassengerId}" });
    }

    var trip = store.CreateTrip(request.PassengerId, request.Pickup.Trim(), request.Dropoff.Trim());

    try
    {
        await publisher.PublishMatchRequestAsync(new MatchRequestMessage(trip.Id));
        await publisher.PublishEventAsync(store.ToEvent(trip));
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "Không gửi được yêu cầu chuyến {TripId} vào RabbitMQ", trip.Id);
        store.ChangeStatus(trip.Id, TripStatus.Cancelled);
        return Results.Problem(
            title: "Hàng đợi chưa sẵn sàng",
            detail: "Không gửi được yêu cầu vào RabbitMQ. Hãy kiểm tra RabbitMQ và thử lại.",
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    // 201 + trạng thái Requested; việc ghép tài xế diễn ra bất đồng bộ ở Worker.
    return Results.Created($"/trips/{trip.Id}", trip);
});

// 2. Chi tiết chuyến
app.MapGet("/trips/{id:int}", (int id, TripStore store) =>
{
    var trip = store.GetTrip(id);
    return trip is null ? Results.NotFound() : Results.Ok(trip);
});

// 3. Lịch sử chuyến của một hành khách
app.MapGet("/users/{userId:int}/trips", (int userId, TripStore store) =>
{
    if (!store.PassengerExists(userId))
    {
        return Results.NotFound(new { message = $"Không tồn tại hành khách có Id = {userId}" });
    }

    return Results.Ok(store.GetTripsOfPassenger(userId));
});

// 4. Đổi trạng thái chuyến (InProgress, Completed, Cancelled)
app.MapPatch("/trips/{id:int}/status", async (
    int id, UpdateTripStatusRequest request, TripStore store, RabbitMqPublisher publisher) =>
{
    if (!Enum.TryParse<TripStatus>(request.Status, ignoreCase: true, out var next) || !Enum.IsDefined(next))
    {
        return Results.BadRequest(new
        {
            message = "Trạng thái không hợp lệ. Dùng: InProgress, Completed hoặc Cancelled"
        });
    }

    if (next is TripStatus.Requested or TripStatus.Matched)
    {
        return Results.BadRequest(new
        {
            message = "Requested và Matched do hệ thống tự đặt, không đổi thủ công"
        });
    }

    return await Respond(store.ChangeStatus(id, next), store, publisher);
});

// 5. Danh sách tài xế khả dụng
app.MapGet("/drivers/available", (TripStore store) => Results.Ok(store.GetAvailableDrivers()));

// Nội bộ (chỉ Matching Worker gọi): gán tài xế cho chuyến.
// Khi có database dùng chung, Worker ghi thẳng vào DB và có thể bỏ endpoint này.
app.MapPost("/internal/trips/{id:int}/match", async (
    int id, MatchTripRequest request, TripStore store, RabbitMqPublisher publisher) =>
    await Respond(store.MatchTrip(id, request.DriverId), store, publisher));

app.Run();
