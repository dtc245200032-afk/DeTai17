using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using TripBooking.Shared;

namespace TripBooking.Worker;

/// <summary>
/// Matching Worker: nhận yêu cầu từ hàng đợi trip.matching, chọn tài xế khả dụng
/// (quy tắc đơn giản: tài xế có Id nhỏ nhất), rồi báo cho API gán tài xế vào chuyến.
/// Nhiều Worker chạy song song sẽ cạnh tranh lấy message (competing consumers).
/// </summary>
public class MatchingWorker : BackgroundService
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(3);

    private readonly ILogger<MatchingWorker> _logger;
    private readonly IConfiguration _config;
    private readonly HttpClient _http;

    public MatchingWorker(ILogger<MatchingWorker> logger, IConfiguration config, HttpClient http)
    {
        _logger = logger;
        _config = config;
        _http = http;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var host = _config["RabbitMq:Host"] ?? "localhost";

        await using var connection = await RabbitMqConnector.ConnectWithRetryAsync(
            host, msg => _logger.LogWarning("{Message}", msg), stoppingToken);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);

        await channel.QueueDeclareAsync(
            queue: MessagingNames.MatchingQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            cancellationToken: stoppingToken);

        // Mỗi Worker chỉ giữ 1 message chưa ack: Worker rảnh mới được giao việc tiếp.
        await channel.BasicQosAsync(prefetchSize: 0, prefetchCount: 1, global: false, cancellationToken: stoppingToken);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += async (_, ea) => await HandleAsync(channel, ea, stoppingToken);

        await channel.BasicConsumeAsync(
            queue: MessagingNames.MatchingQueue,
            autoAck: false,
            consumer: consumer,
            cancellationToken: stoppingToken);

        _logger.LogInformation("Matching Worker đang chờ yêu cầu ở hàng đợi {Queue}", MessagingNames.MatchingQueue);

        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            // Tắt ứng dụng.
        }
    }

    private async Task HandleAsync(IChannel channel, BasicDeliverEventArgs ea, CancellationToken ct)
    {
        MatchRequestMessage? message = null;
        try
        {
            message = JsonSerializer.Deserialize<MatchRequestMessage>(ea.Body.Span);
        }
        catch (JsonException ex)
        {
            _logger.LogError(ex, "Message sai định dạng, bỏ qua");
        }

        if (message is null)
        {
            // Message hỏng: không requeue để khỏi lặp vô hạn.
            await channel.BasicNackAsync(ea.DeliveryTag, multiple: false, requeue: false, cancellationToken: ct);
            return;
        }

        try
        {
            var done = await TryMatchAsync(message.TripId, ct);
            if (done)
            {
                await channel.BasicAckAsync(ea.DeliveryTag, multiple: false, cancellationToken: ct);
            }
            else
            {
                // Chưa ghép được (hết tài xế, tranh chấp...): chờ một chút rồi trả lại hàng đợi.
                await Task.Delay(RetryDelay, ct);
                await channel.BasicNackAsync(ea.DeliveryTag, multiple: false, requeue: true, cancellationToken: ct);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Lỗi khi xử lý chuyến {TripId}, sẽ thử lại", message.TripId);
            await Task.Delay(RetryDelay, ct);
            await channel.BasicNackAsync(ea.DeliveryTag, multiple: false, requeue: true, cancellationToken: ct);
        }
    }

    /// <returns>true nếu message đã xử lý xong (ack); false nếu cần thử lại (nack + requeue).</returns>
    private async Task<bool> TryMatchAsync(int tripId, CancellationToken ct)
    {
        // 1. Chuyến còn cần ghép không? (có thể đã bị huỷ trong lúc chờ)
        var tripResponse = await _http.GetAsync($"trips/{tripId}", ct);
        if (tripResponse.StatusCode == HttpStatusCode.NotFound)
        {
            _logger.LogWarning("Chuyến {TripId} không tồn tại, bỏ qua", tripId);
            return true;
        }
        tripResponse.EnsureSuccessStatusCode();

        var trip = await tripResponse.Content.ReadFromJsonAsync<Trip>(JsonDefaults.Web, ct);
        if (trip is null || trip.Status != TripStatus.Requested)
        {
            _logger.LogInformation("Chuyến {TripId} không còn ở trạng thái Requested, bỏ qua", tripId);
            return true;
        }

        // 2. Lấy danh sách tài xế khả dụng và chọn theo quy tắc đơn giản.
        var drivers = await _http.GetFromJsonAsync<List<Driver>>("drivers/available", JsonDefaults.Web, ct)
                      ?? new List<Driver>();
        if (drivers.Count == 0)
        {
            _logger.LogInformation("Chưa có tài xế khả dụng cho chuyến {TripId}, sẽ thử lại", tripId);
            return false;
        }

        var chosen = drivers.OrderBy(d => d.Id).First();

        // 3. Báo API gán tài xế (API kiểm tra lại để tránh hai Worker chọn trùng một tài xế).
        var matchResponse = await _http.PostAsJsonAsync(
            $"internal/trips/{tripId}/match", new MatchTripRequest(chosen.Id), JsonDefaults.Web, ct);

        if (matchResponse.IsSuccessStatusCode)
        {
            _logger.LogInformation("Đã ghép chuyến {TripId} với tài xế {DriverId} ({Name})",
                tripId, chosen.Id, chosen.Name);
            return true;
        }

        if (matchResponse.StatusCode == HttpStatusCode.NotFound)
            return true;

        // 409 Conflict: tài xế vừa bị Worker khác lấy, hoặc chuyến vừa đổi trạng thái -> thử lại.
        _logger.LogInformation("Ghép chuyến {TripId} bị từ chối ({Status}), sẽ thử lại",
            tripId, (int)matchResponse.StatusCode);
        return false;
    }
}
