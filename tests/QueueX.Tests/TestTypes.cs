using QueueX.Contracts;

namespace QueueX.Tests;

public sealed record TestMessage(string Content);

public sealed class TestConsumer : IMessageConsumer<TestMessage>
{
    public ValueTask HandleAsync(TestMessage message, CancellationToken cancellationToken) => ValueTask.CompletedTask;
}
