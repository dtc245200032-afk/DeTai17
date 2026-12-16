namespace TripBooking.Shared;

public enum TripStatus
{
    Requested,
    Matched,
    InProgress,
    Completed,
    Cancelled
}

public record Passenger(int Id, string Name);

public record Driver(int Id, string Name, string Plate, bool IsAvailable);

public record Trip(
    int Id,
    int PassengerId,
    string Pickup,
    string Dropoff,
    TripStatus Status,
    int? DriverId,
    DateTime CreatedAt,
    DateTime UpdatedAt);

// ---------- DTO nhận dữ liệu vào API ----------
public record CreateTripRequest(int PassengerId, string Pickup, string Dropoff);

public record UpdateTripStatusRequest(string Status);

/// <summary>Dùng nội bộ: Worker báo cho API biết đã chọn tài xế nào.</summary>
public record MatchTripRequest(int DriverId);

// ---------- Thông điệp RabbitMQ ----------
/// <summary>API -> hàng đợi trip.matching -> Matching Worker.</summary>
public record MatchRequestMessage(int TripId);

/// <summary>API -> exchange trip.events (fanout) -> Notification Service -> SignalR.</summary>
public record TripStatusChangedEvent(
    int TripId,
    int PassengerId,
    string Status,
    int? DriverId,
    string? DriverName,
    DateTime At);
