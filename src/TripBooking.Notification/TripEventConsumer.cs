using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using TripBooking.Shared;

namespace TripBooking.Notification;

/// <summary>
/// Nhận sự kiện TripStatusChangedEvent từ exchange trip.events (fanout)
/// và đẩy "TripStatusChanged" qua SignalR tới nhóm của hành khách tương ứng.
/// </summary>
public class TripEventConsumer : BackgroundService
{
    private readonly IHubContext<TripHub> _hub;
    private readonly ILogger<TripEventConsumer> _logger;
    private readonly IConfiguration _config;

    public TripEventConsumer(IHubContext<TripHub> hub, ILogger<TripEventConsumer> logger, IConfiguration config)
    {
        _hub = hub;
        _logger = logger;
        _config = config;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var host = _config["RabbitMq:Host"] ?? "localhost";

        await using var connection = await RabbitMqConnector.ConnectWithRetryAsync(
            host, msg => _logger.LogWarning("{Message}", msg), stoppingToken);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);

        await channel.ExchangeDeclareAsync(
            exchange: MessagingNames.EventsExchange,
            type: ExchangeType.Fanout,
            durable: true,
            cancellationToken: stoppingToken);

        await channel.QueueDeclareAsync(
            queue: MessagingNames.NotificationQueue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            cancellationToken: stoppingToken);

        await channel.QueueBindAsync(
            MessagingNames.NotificationQueue,
            MessagingNames.EventsExchange,
            string.Empty,
            cancellationToken: stoppingToken);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += async (_, ea) =>
        {
            try
            {
                var evt = JsonSerializer.Deserialize<TripStatusChangedEvent>(ea.Body.Span);
                if (evt is not null)
                {
                    await _hub.Clients
                        .Group(TripHub.PassengerGroup(evt.PassengerId))
                        .SendAsync("TripStatusChanged", evt, stoppingToken);

                    _logger.LogInformation("Đã thông báo chuyến {TripId}: {Status} tới hành khách {PassengerId}",
                        evt.TripId, evt.Status, evt.PassengerId);
                }

                await channel.BasicAckAsync(ea.DeliveryTag, multiple: false, cancellationToken: stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Không xử lý được sự kiện, loại bỏ message");
                await channel.BasicNackAsync(ea.DeliveryTag, multiple: false, requeue: false, cancellationToken: stoppingToken);
            }
        };

        await channel.BasicConsumeAsync(
            queue: MessagingNames.NotificationQueue,
            autoAck: false,
            consumer: consumer,
            cancellationToken: stoppingToken);

        _logger.LogInformation("Notification Service đang lắng nghe exchange {Exchange}", MessagingNames.EventsExchange);

        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            // Tắt ứng dụng.
        }
    }
}
