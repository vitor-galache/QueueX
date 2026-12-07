using QueueX.Contracts;
using QueueX.Examples.Messages;

namespace QueueX.Examples.Consumers;

// Resolved from a new DI scope per message, so scoped services (e.g. a DbContext) can be injected.
// MessageContext carries the message id, correlation id, headers and the current attempt.
public sealed class OrderPlacedConsumer(ILogger<OrderPlacedConsumer> logger, MessageContext context) : IMessageConsumer<OrderPlaced>
{
    public async ValueTask HandleAsync(OrderPlaced message, CancellationToken cancellationToken)
    {
        // Simulate I/O. Always pass the token so shutdown is not blocked.
        await Task.Delay(TimeSpan.FromMilliseconds(250), cancellationToken);

        logger.LogInformation(
            "Order {OrderId} for {Customer} processed ({Total}) [message {MessageId}, correlation {CorrelationId}, attempt {Attempt}]",
            message.OrderId, message.Customer, message.Total, context.MessageId, context.CorrelationId, context.Attempt);
    }
}
