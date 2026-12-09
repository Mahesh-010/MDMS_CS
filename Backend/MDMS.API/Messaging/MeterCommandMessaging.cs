using System.Text;
using System.Text.Json;
using MDMS.Application.Messaging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;

namespace MDMS.API.Messaging;

public sealed class RabbitMqOptions
{
    public string ConnectionString { get; set; } = "amqp://guest:guest@localhost:5672/";
    public string QueueName { get; set; } = "mdms.meter-commands";
}

public interface IMeterCommandPublisher
{
    Task PublishAsync(MeterCommandMessage message, CancellationToken cancellationToken);
}

public sealed class RabbitMqMeterCommandPublisher(IOptions<RabbitMqOptions> options) : IMeterCommandPublisher
{
    public async Task PublishAsync(MeterCommandMessage message, CancellationToken cancellationToken)
    {
        var factory = new ConnectionFactory { Uri = new Uri(options.Value.ConnectionString) };
        await using var connection = await factory.CreateConnectionAsync(cancellationToken);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: cancellationToken);
        await channel.QueueDeclareAsync(options.Value.QueueName, durable: true, exclusive: false, autoDelete: false,
            cancellationToken: cancellationToken);
        var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message));
        await channel.BasicPublishAsync(string.Empty, options.Value.QueueName, body, cancellationToken);
    }
}
