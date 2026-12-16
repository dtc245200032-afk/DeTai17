using System.Text.Json;
using RabbitMQ.Client;
using TripBooking.Shared;

namespace TripBooking.Api;

/// <summary>
/// Producer RabbitMQ dùng chung cho cả API. Một connection + một channel,
/// mọi lần publish được tuần tự hoá bằng SemaphoreSlim vì channel không an toàn đa luồng.
/// </summary>
public sealed class RabbitMqPublisher : IAsyncDisposable
{
    private readonly string _host;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private IConnection? _connection;
    private IChannel? _channel;

    public RabbitMqPublisher(IConfiguration config)
    {
        _host = config["RabbitMq:Host"] ?? "localhost";
    }

    public Task PublishMatchRequestAsync(MatchRequestMessage message) =>
        PublishAsync(exchange: string.Empty, routingKey: MessagingNames.MatchingQueue, message);

    public Task PublishEventAsync(TripStatusChangedEvent message) =>
        PublishAsync(exchange: MessagingNames.EventsExchange, routingKey: string.Empty, message);

    private async Task PublishAsync<T>(string exchange, string routingKey, T message)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(message);

        await _lock.WaitAsync();
        try
        {
            var channel = await GetChannelAsync();
            var props = new BasicProperties
            {
                Persistent = true,
                ContentType = "application/json"
            };

            await channel.BasicPublishAsync(
                exchange: exchange,
                routingKey: routingKey,
                mandatory: false,
                basicProperties: props,
                body: body);
        }
        finally
        {
            _lock.Release();
        }
    }

    // Gọi trong khi đang giữ _lock.
    private async Task<IChannel> GetChannelAsync()
    {
        if (_channel is { IsOpen: true })
            return _channel;

        if (_connection is null || !_connection.IsOpen)
        {
            var factory = new ConnectionFactory { HostName = _host };
            _connection = await factory.CreateConnectionAsync();
        }

        _channel = await _connection.CreateChannelAsync();

        // Khai báo (idempotent) để API chạy trước hay sau Worker đều được.
        await _channel.QueueDeclareAsync(
            queue: MessagingNames.MatchingQueue,
            durable: true,
            exclusive: false,
            autoDelete: false);

        await _channel.ExchangeDeclareAsync(
            exchange: MessagingNames.EventsExchange,
            type: ExchangeType.Fanout,
            durable: true);

        return _channel;
    }

    public async ValueTask DisposeAsync()
    {
        if (_channel is not null) await _channel.DisposeAsync();
        if (_connection is not null) await _connection.DisposeAsync();
        _lock.Dispose();
    }
}
