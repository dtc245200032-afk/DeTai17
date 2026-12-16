namespace TripBooking.Shared;

public static class MessagingNames
{
    /// <summary>Hàng đợi công việc: API gửi yêu cầu ghép tài xế, Worker nhận.</summary>
    public const string MatchingQueue = "trip.matching";

    /// <summary>Exchange kiểu fanout: phát sự kiện đổi trạng thái chuyến.</summary>
    public const string EventsExchange = "trip.events";

    /// <summary>Hàng đợi của Notification Service, gắn với trip.events.</summary>
    public const string NotificationQueue = "trip.notifications";
}
