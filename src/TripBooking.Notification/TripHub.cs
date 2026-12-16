using Microsoft.AspNetCore.SignalR;

namespace TripBooking.Notification;

public class TripHub : Hub
{
    public static string PassengerGroup(int passengerId) => $"passenger-{passengerId}";

    /// <summary>Client gọi sau khi kết nối để chỉ nhận thông báo chuyến của chính hành khách đó.</summary>
    public Task JoinPassenger(int passengerId) =>
        Groups.AddToGroupAsync(Context.ConnectionId, PassengerGroup(passengerId));
}
