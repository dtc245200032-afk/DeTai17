using RabbitMQ.Client;

namespace TripBooking.Shared;

public static class RabbitMqConnector
{
    /// <summary>
    /// Kết nối RabbitMQ, nếu broker chưa sẵn sàng thì thử lại mỗi 5 giây
    /// (dùng cho Worker và Notification Service để khởi động thứ tự nào cũng được).
    /// </summary>
    public static async Task<IConnection> ConnectWithRetryAsync(
        string host, Action<string> log, CancellationToken ct)
    {
        var factory = new ConnectionFactory { HostName = host };

        while (true)
        {
            try
            {
                return await factory.CreateConnectionAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log($"Chưa kết nối được RabbitMQ tại '{host}': {ex.Message}. Thử lại sau 5 giây...");
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
            }
        }
    }
}
