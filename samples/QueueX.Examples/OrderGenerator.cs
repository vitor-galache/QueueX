using QueueX.Contracts;
using QueueX.Examples.Messages;

namespace QueueX.Examples;

// Publishes a sample order every second.
public sealed class OrderGenerator(IMessagePublisher publisher) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            var order = new OrderPlaced(Guid.NewGuid(), "Ada Lovelace", Random.Shared.Next(10, 500));

            // Metadata is optional; a message id is generated when none is given.
            await publisher.PublishAsync(order, "orders", new PublishProperties
            {
                CorrelationId = order.OrderId.ToString(),
                Headers = new Dictionary<string, string> { ["source"] = "order-generator" },
            }, stoppingToken);
        }
    }
}
