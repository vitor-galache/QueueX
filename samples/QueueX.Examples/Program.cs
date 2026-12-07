using QueueX.Builder;
using QueueX.Examples;
using QueueX.Examples.Consumers;
using QueueX.Examples.Messages;
using QueueX.Extensions;
using QueueX.RabbitMQ.Configuration;
using QueueX.RabbitMQ.Extensions;

var builder = Host.CreateApplicationBuilder(args);

// Start a local broker with: docker compose up -d
// Connection settings come from the "QueueX:RabbitMQ" section of appsettings.json.
builder.Services.AddQueueX(queuex => queuex
    .UseRabbitMq(builder.Configuration.GetSection(RabbitMqOptions.DefaultSectionName))
    .AddConsumer<OrderPlacedConsumer, OrderPlaced>("orders", consumer =>
    {
        consumer.Concurrency = 4;
        consumer.PrefetchCount = 32;
        consumer.MaxRetryAttempts = 3;
    }));

builder.Services.AddHostedService<OrderGenerator>();

await builder.Build().RunAsync();
