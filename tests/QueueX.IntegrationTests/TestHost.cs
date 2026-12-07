using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using QueueX.Builder;
using QueueX.Extensions;
using QueueX.RabbitMQ.Extensions;

namespace QueueX.IntegrationTests;

internal static class TestHost
{
    public static IHost Build(RabbitMqFixture rabbit, Action<IQueueXBuilder> configure, TimeSpan? shutdownTimeout = null)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Services.AddQueueX(queuex =>
        {
            queuex.UseRabbitMq(rabbit.Configure);
            configure(queuex);
        });
        builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = shutdownTimeout ?? TimeSpan.FromSeconds(30));
        return builder.Build();
    }

    public static string UniqueQueue() => $"test-{Guid.NewGuid():N}";

    public static async Task EventuallyAsync(Func<Task<bool>> condition, TimeSpan? timeout = null)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(15));
        while (!await condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("Condition was not met in time.");
            }

            await Task.Delay(50, cancellationToken);
        }
    }
}
