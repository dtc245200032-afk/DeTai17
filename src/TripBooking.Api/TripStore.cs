using TripBooking.Shared;

namespace TripBooking.Api;

public enum Outcome { Ok, NotFound, Conflict }

public record StoreResult(Outcome Outcome, Trip? Trip = null, string? Error = null);

/// <summary>
/// Kho dữ liệu trong bộ nhớ (chưa dùng database). Mọi thao tác đều khoá bằng _gate
/// vì nhiều request chạy song song. Khi học EF Core, thay lớp này bằng DbContext.
/// </summary>
public sealed class TripStore
{
    private readonly object _gate = new();
    private readonly Dictionary<int, Trip> _trips = new();
    private readonly Dictionary<int, Driver> _drivers;
    private readonly Dictionary<int, Passenger> _passengers;
    private int _nextTripId = 1;

    // Quy tắc chuyển trạng thái hợp lệ.
    private static readonly Dictionary<TripStatus, TripStatus[]> Allowed = new()
    {
        [TripStatus.Requested] = new[] { TripStatus.Matched, TripStatus.Cancelled },
        [TripStatus.Matched] = new[] { TripStatus.InProgress, TripStatus.Cancelled },
        [TripStatus.InProgress] = new[] { TripStatus.Completed },
    };

    public TripStore()
    {
        // Dữ liệu mẫu
        _passengers = new[]
        {
            new Passenger(1, "Nguyễn Văn An"),
            new Passenger(2, "Trần Thị Bình"),
            new Passenger(3, "Lê Minh Châu"),
        }.ToDictionary(p => p.Id);

        _drivers = new[]
        {
            new Driver(1, "Phạm Quốc Dũng", "59A-123.45", true),
            new Driver(2, "Hoàng Thị Em", "51B-678.90", true),
            new Driver(3, "Võ Văn Phúc", "30F-111.22", true),
        }.ToDictionary(d => d.Id);
    }

    public bool PassengerExists(int id)
    {
        lock (_gate) return _passengers.ContainsKey(id);
    }

    public Trip CreateTrip(int passengerId, string pickup, string dropoff)
    {
        lock (_gate)
        {
            var now = DateTime.UtcNow;
            var trip = new Trip(_nextTripId++, passengerId, pickup, dropoff,
                TripStatus.Requested, null, now, now);
            _trips[trip.Id] = trip;
            return trip;
        }
    }

    public Trip? GetTrip(int id)
    {
        lock (_gate) return _trips.GetValueOrDefault(id);
    }

    public IReadOnlyList<Trip> GetTripsOfPassenger(int passengerId)
    {
        lock (_gate)
            return _trips.Values
                .Where(t => t.PassengerId == passengerId)
                .OrderByDescending(t => t.CreatedAt)
                .ToList();
    }

    public IReadOnlyList<Driver> GetAvailableDrivers()
    {
        lock (_gate)
            return _drivers.Values.Where(d => d.IsAvailable).OrderBy(d => d.Id).ToList();
    }

    /// <summary>Gán tài xế cho chuyến: Requested -> Matched và tài xế chuyển sang bận.</summary>
    public StoreResult MatchTrip(int tripId, int driverId)
    {
        lock (_gate)
        {
            if (!_trips.TryGetValue(tripId, out var trip))
                return new StoreResult(Outcome.NotFound);

            if (trip.Status != TripStatus.Requested)
                return new StoreResult(Outcome.Conflict, Error: $"Chuyến đang ở trạng thái {trip.Status}, không thể ghép tài xế");

            if (!_drivers.TryGetValue(driverId, out var driver) || !driver.IsAvailable)
                return new StoreResult(Outcome.Conflict, Error: "Tài xế không tồn tại hoặc đã bận");

            _drivers[driverId] = driver with { IsAvailable = false };
            var matched = trip with
            {
                Status = TripStatus.Matched,
                DriverId = driverId,
                UpdatedAt = DateTime.UtcNow
            };
            _trips[tripId] = matched;
            return new StoreResult(Outcome.Ok, matched);
        }
    }

    /// <summary>Đổi trạng thái theo quy tắc; Completed/Cancelled thì trả tài xế về khả dụng.</summary>
    public StoreResult ChangeStatus(int tripId, TripStatus next)
    {
        lock (_gate)
        {
            if (!_trips.TryGetValue(tripId, out var trip))
                return new StoreResult(Outcome.NotFound);

            if (!Allowed.TryGetValue(trip.Status, out var nexts) || !nexts.Contains(next))
                return new StoreResult(Outcome.Conflict,
                    Error: $"Không thể chuyển từ {trip.Status} sang {next}");

            if (next is TripStatus.Completed or TripStatus.Cancelled
                && trip.DriverId is int driverId
                && _drivers.TryGetValue(driverId, out var driver))
            {
                _drivers[driverId] = driver with { IsAvailable = true };
            }

            var updated = trip with { Status = next, UpdatedAt = DateTime.UtcNow };
            _trips[tripId] = updated;
            return new StoreResult(Outcome.Ok, updated);
        }
    }

    public TripStatusChangedEvent ToEvent(Trip trip)
    {
        lock (_gate)
        {
            string? driverName = null;
            if (trip.DriverId is int id && _drivers.TryGetValue(id, out var d))
                driverName = d.Name;

            return new TripStatusChangedEvent(
                trip.Id, trip.PassengerId, trip.Status.ToString(),
                trip.DriverId, driverName, trip.UpdatedAt);
        }
    }
}
