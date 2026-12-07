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
            await publisher.PublishAsync(order, "orders", stoppingToken);
        }
    }
}
