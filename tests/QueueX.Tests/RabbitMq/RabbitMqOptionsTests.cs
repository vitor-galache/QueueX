using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using QueueX.Extensions;
using QueueX.RabbitMQ.Configuration;
using QueueX.RabbitMQ.Extensions;

namespace QueueX.Tests.RabbitMq;

public class RabbitMqOptionsTests
{
    [Fact]
    public void Defaults_are_valid() => Assert.Empty(new RabbitMqOptions().Validate());

    [Theory]
    [InlineData("http://broker")]
    [InlineData("not a uri")]
    public void Connection_string_must_be_an_amqp_uri(string value) =>
        Assert.NotEmpty(new RabbitMqOptions { ConnectionString = value }.Validate());

    [Fact]
    public void Reports_every_problem()
    {
        var errors = new RabbitMqOptions { Host = "", Port = 0, PublisherChannelPoolSize = 0, ConnectionRetryCount = -1 }.Validate().ToList();

        Assert.Equal(4, errors.Count);
    }

    [Fact]
    public async Task Binds_from_configuration()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["QueueX:RabbitMQ:ConnectionString"] = "amqps://app:secret@broker:5671/prod",
            ["QueueX:RabbitMQ:PublisherChannelPoolSize"] = "12",
            ["QueueX:RabbitMQ:PublisherConfirms"] = "false",
        }).Build();

        var services = new ServiceCollection();
        services.AddQueueX(x => x.UseRabbitMq(configuration.GetSection(RabbitMqOptions.DefaultSectionName)));
        await using var provider = services.BuildServiceProvider();

        var options = provider.GetRequiredService<IOptions<RabbitMqOptions>>().Value;
        Assert.Equal("amqps://app:secret@broker:5671/prod", options.ConnectionString);
        Assert.Equal(12, options.PublisherChannelPoolSize);
        Assert.False(options.PublisherConfirms);
    }

    [Fact]
    public async Task Invalid_options_fail_with_a_readable_message()
    {
        var services = new ServiceCollection();
        services.AddQueueX(x => x.UseRabbitMq(o => o.Port = 70_000));
        await using var provider = services.BuildServiceProvider();

        var error = Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<RabbitMqOptions>>().Value);
        Assert.Contains("Port must be between 1 and 65535.", error.Failures);
    }
}
