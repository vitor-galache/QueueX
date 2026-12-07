using QueueX.RabbitMQ.Diagnostics;

namespace QueueX.Tests.RabbitMq;

public class BackoffTests
{
    [Theory]
    [InlineData(0, 100)]
    [InlineData(1, 200)]
    [InlineData(3, 800)]
    [InlineData(10, 5_000)]
    [InlineData(int.MaxValue, 5_000)]
    public void Doubles_per_attempt_and_is_capped(int attempt, int expectedMs)
    {
        var delay = Backoff.Exponential(TimeSpan.FromMilliseconds(100), attempt, TimeSpan.FromSeconds(5));

        Assert.Equal(TimeSpan.FromMilliseconds(expectedMs), delay);
    }

    [Fact]
    public void Zero_base_delay_means_no_delay() =>
        Assert.Equal(TimeSpan.Zero, Backoff.Exponential(TimeSpan.Zero, 5, TimeSpan.FromSeconds(5)));
}
