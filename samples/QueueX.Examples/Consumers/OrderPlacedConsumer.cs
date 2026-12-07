using QueueX.Contracts;
using QueueX.Examples.Messages;

namespace QueueX.Examples.Consumers;

// Resolved from a new DI scope per message, so scoped services (e.g. a DbContext) can be injected.
public sealed class OrderPlacedConsumer(ILogger<OrderPlacedConsumer> logger) : IMessageConsumer<OrderPlaced>
{
    public async ValueTask HandleAsync(OrderPlaced message, CancellationToken cancellationToken)
    {
        // Simulate I/O. Always pass the token so shutdown is not blocked.
        await Task.Delay(TimeSpan.FromMilliseconds(250), cancellationToken);

        logger.LogInformation("Order {OrderId} for {Customer} processed ({Total:C})", message.OrderId, message.Customer, message.Total);
    }
}
