using QueueX.Examples;
using QueueX.Examples.Consumers;
using QueueX.Examples.Messages;
using QueueX.Extensions;
using QueueX.RabbitMQ.Extensions;

var builder = Host.CreateApplicationBuilder(args);

// Start a local broker with: docker compose up -d
builder.Services.AddQueueX(options =>
{
    options.Host = "localhost";
    options.User = "guest";
    options.Password = "guest";
});

builder.Services.AddQueueConsumer<OrderPlacedConsumer, OrderPlaced>("orders", consumer =>
{
    consumer.Concurrency = 4;
    consumer.PrefetchCount = 32;
    consumer.MaxRetryAttempts = 3;
});

builder.Services.AddHostedService<OrderGenerator>();

await builder.Build().RunAsync();
