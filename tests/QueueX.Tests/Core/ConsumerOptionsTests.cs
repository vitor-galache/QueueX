using QueueX.Configuration;

namespace QueueX.Tests.Core;

public class ConsumerOptionsTests
{
    [Fact]
    public void Defaults_are_valid() => new ConsumerOptions().Validate();

    [Fact]
    public void Negative_retries_are_rejected() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new ConsumerOptions { MaxRetryAttempts = -1 }.Validate());

    [Fact]
    public void Negative_retry_delay_is_rejected() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new ConsumerOptions { RetryDelay = TimeSpan.FromSeconds(-1) }.Validate());

    [Fact]
    public void Blank_dead_letter_suffix_is_rejected_only_when_dead_lettering() 
    {
        Assert.ThrowsAny<ArgumentException>(() => new ConsumerOptions { DeadLetterQueueSuffix = "" }.Validate());
        new ConsumerOptions { DeadLetterEnabled = false, DeadLetterQueueSuffix = "" }.Validate();
    }
}
