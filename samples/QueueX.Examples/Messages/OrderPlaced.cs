namespace QueueX.Examples.Messages;

public sealed record OrderPlaced(Guid OrderId, string Customer, decimal Total);
