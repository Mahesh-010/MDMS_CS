using MDMS.Application.Messaging;
using MDMS.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.Configure<RabbitMqWorkerOptions>(builder.Configuration.GetSection("RabbitMq"));
builder.Services.AddDbContext<MdmsDbContext>(options => options.UseNpgsql(builder.Configuration.GetConnectionString("MDMS")));
builder.Services.AddHostedService<MeterCommandWorker>();
await builder.Build().RunAsync();

public sealed class RabbitMqWorkerOptions
{
    public string ConnectionString { get; set; } = "amqp://guest:guest@localhost:5672/";
    public string QueueName { get; set; } = "mdms.meter-commands";
}

public sealed class MeterCommandWorker(
    ILogger<MeterCommandWorker> logger,
    IServiceScopeFactory scopeFactory,
    IOptions<RabbitMqWorkerOptions> options) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var factory = new ConnectionFactory { Uri = new Uri(options.Value.ConnectionString) };
                await using var connection = await factory.CreateConnectionAsync(stoppingToken);
                await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);
                await channel.QueueDeclareAsync(options.Value.QueueName, durable: true, exclusive: false, autoDelete: false,
                    cancellationToken: stoppingToken);
                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.ReceivedAsync += async (_, delivery) =>
                {
                    try
                    {
                        await ProcessAsync(delivery.Body.ToArray(), stoppingToken);
                        await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, stoppingToken);
                    }
                    catch (Exception exception)
                    {
                        logger.LogError(exception, "Meter command processing failed.");
                        await channel.BasicNackAsync(delivery.DeliveryTag, multiple: false, requeue: false, stoppingToken);
                    }
                };
                await channel.BasicConsumeAsync(options.Value.QueueName, autoAck: false, consumer, stoppingToken);
                await Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "RabbitMQ unavailable; retrying in five seconds.");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    private async Task ProcessAsync(byte[] body, CancellationToken cancellationToken)
    {
        var message = System.Text.Json.JsonSerializer.Deserialize<MeterCommandMessage>(body)
            ?? throw new InvalidOperationException("Invalid meter command message.");
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MdmsDbContext>();
        var command = await db.MeterCommands.SingleOrDefaultAsync(item => item.Id == message.CommandId, cancellationToken);
        if (command is null || command.Status is "Succeeded" or "Failed") return;
        command.AttemptCount++;
        command.Status = "Processing";
        await db.SaveChangesAsync(cancellationToken);
        command.Status = "Succeeded";
        command.CompletedAtUtc = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        await UpdateBatchAsync(db, command.BulkCommandRequestId, cancellationToken);
    }

    private static async Task UpdateBatchAsync(MdmsDbContext db, Guid requestId, CancellationToken ct)
    {
        var batch = await db.BulkCommandRequests.Include(item => item.Commands).SingleAsync(item => item.Id == requestId, ct);
        batch.SucceededCommands = batch.Commands.Count(item => item.Status == "Succeeded");
        batch.FailedCommands = batch.Commands.Count(item => item.Status == "Failed");
        if (batch.SucceededCommands + batch.FailedCommands == batch.TotalCommands)
        {
            batch.Status = batch.FailedCommands == 0 ? "Succeeded" : "Failed";
            batch.CompletedAtUtc = DateTimeOffset.UtcNow;
        }
        await db.SaveChangesAsync(ct);
    }
}
