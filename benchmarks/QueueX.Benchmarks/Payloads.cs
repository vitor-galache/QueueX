namespace QueueX.Benchmarks;

public sealed record OrderPlaced(Guid OrderId, string Customer, decimal Total, DateTimeOffset PlacedAt, IReadOnlyList<OrderLine> Lines);

public sealed record OrderLine(string Sku, int Quantity, decimal UnitPrice);

internal static class Payloads
{
    public static readonly OrderPlaced Order = new(
        Guid.NewGuid(),
        "Ada Lovelace",
        123.45m,
        DateTimeOffset.UtcNow,
        [new("SKU-001", 2, 10.5m), new("SKU-002", 1, 99.9m), new("SKU-003", 5, 0.99m)]);
}
