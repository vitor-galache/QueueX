# QueueX

<img src="assets/icon.png" alt="QueueX" width="140" align="right" />

**Mensageria leve e de alta performance para .NET.** Publique e consuma mensagens tipadas com uma API mínima e padrões seguros para produção: ack manual, retentativas, dead-letter, desligamento gracioso, publisher confirms e OpenTelemetry.

🇺🇸 [Read in English](README.md)

| Pacote | Descrição |
|---|---|
| `QueueX.RabbitMQ` | Provider RabbitMQ: é este que você instala |
| `QueueX.InMemory` | Provider em processo, sem broker: para testes, desenvolvimento local e apps de um processo só |
| `QueueX` | Integração com hosting e injeção de dependência (instalado automaticamente) |
| `QueueX.Abstractions` | Só as interfaces, sem dependências, para bibliotecas que apenas publicam ou consomem |

Requer **.NET 10**.

## Início rápido

```bash
dotnet add package QueueX.RabbitMQ
docker compose up -d   # RabbitMQ local, painel em http://localhost:15672
```

```csharp
var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddQueueX(queuex => queuex
    .UseRabbitMq(builder.Configuration.GetSection("QueueX:RabbitMQ"))
    .AddConsumer<PedidoCriadoConsumer, PedidoCriado>("pedidos"));

await builder.Build().RunAsync();
```

```json
// appsettings.json
{
  "QueueX": {
    "RabbitMQ": { "ConnectionString": "amqp://guest:guest@localhost:5672/" }
  }
}
```

Também dá para configurar em código com `UseRabbitMq(o => o.Host = "...")` ou passar uma URI AMQP com `UseRabbitMq("amqp://...")`. As opções são validadas na inicialização, então uma configuração errada falha logo, com uma mensagem legível.

### Mensagens

Qualquer tipo que o `System.Text.Json` serialize:

```csharp
public sealed record PedidoCriado(Guid PedidoId, string Cliente, decimal Total);
```

### Consumers

```csharp
public sealed class PedidoCriadoConsumer(AppDbContext db, MessageContext context) : IMessageConsumer<PedidoCriado>
{
    public async ValueTask HandleAsync(PedidoCriado message, CancellationToken cancellationToken)
    {
        if (await db.MensagensProcessadas.AnyAsync(m => m.Id == context.MessageId, cancellationToken))
        {
            return; // já tratada: entrega at-least-once significa que duplicatas são possíveis
        }

        db.Pedidos.Add(new Pedido(message.PedidoId, message.Total));
        db.MensagensProcessadas.Add(new MensagemProcessada(context.MessageId!));
        await db.SaveChangesAsync(cancellationToken);
    }
}
```

- O consumer é resolvido num **novo escopo de DI a cada tentativa**, então serviços scoped como `DbContext` funcionam e começam limpos a cada retentativa.
- Retornar normalmente **confirma (ack)** a mensagem. Lançar exceção aciona a política de retentativa (veja abaixo).
- O `CancellationToken` é sinalizado quando a aplicação está desligando. Repasse-o.
- Injete `MessageContext` para ter `MessageId`, `CorrelationId`, `Headers`, `SentAt`, `Redelivered` e a tentativa atual (`Attempt`).
- Registre consumers no `AddQueueX` ou, a partir de outros módulos, com `services.AddQueueConsumer<TConsumer, TMessage>("fila")`. O mesmo consumer pode atender várias filas, e vários consumers podem tratar o mesmo tipo de mensagem.

### Publicando

Injete `IMessagePublisher` (singleton thread-safe):

```csharp
public sealed class Checkout(IMessagePublisher publisher)
{
    public ValueTask FinalizarAsync(PedidoCriado pedido, CancellationToken ct) =>
        publisher.PublishAsync(pedido, "pedidos", ct);
}
```

Quando o `PublishAsync` termina, o broker já confirmou que armazenou a mensagem. A fila de destino é declarada no primeiro uso, então uma mensagem publicada antes de algum consumer subir não se perde. Toda mensagem recebe um `MessageId` (GUID versão 7), a menos que você informe um.

Para anexar metadados, use `PublishProperties`:

```csharp
await publisher.PublishAsync(pedido, "pedidos", new PublishProperties
{
    MessageId = $"pedido-{pedido.PedidoId}",        // id estável: permite ao consumer descartar duplicatas
    CorrelationId = httpContext.TraceIdentifier,
    Headers = new Dictionary<string, string> { ["tenant"] = "acme" },
}, ct);
```

Para enviar muitas mensagens, use `PublishBatchAsync`. Ele envia em pipeline e aguarda as confirmações em blocos, o que é cerca de 20× mais rápido que fazer `await PublishAsync` num loop:

```csharp
await publisher.PublishBatchAsync(pedidos, "pedidos", ct);
```

## Confiabilidade

O QueueX entrega **pelo menos uma vez** (at-least-once). Faça handlers idempotentes.

| Situação | O que acontece |
|---|---|
| Handler termina com sucesso | Mensagem recebe ack |
| Handler lança exceção | Nova tentativa no próprio processo, com backoff exponencial (`RetryDelay`, ×2 por tentativa), até `MaxRetryAttempts` |
| Retentativas esgotadas | Vai para `{fila}.dlq` com headers de diagnóstico e então recebe ack |
| Payload não desserializa | Vai direto para a DLQ, sem retentativas |
| Aplicação desligando | Para de receber e termina o que está em andamento. Se o timeout de desligamento do host estourar, os handlers são cancelados e as mensagens voltam para a fila |
| Crash ou queda de conexão | Mensagens sem ack são reentregues pelo broker |

Mensagens na DLQ mantêm corpo e propriedades originais, mais estes headers:

| Header | Conteúdo |
|---|---|
| `x-queuex-original-queue` | Fila de origem |
| `x-queuex-exception-type` | Tipo da exceção |
| `x-queuex-exception-message` | Mensagem da exceção (truncada em 1 KB) |
| `x-queuex-failed-at` | Unix time em milissegundos |

### Opções do consumer

```csharp
queuex.AddConsumer<PedidoCriadoConsumer, PedidoCriado>("pedidos", consumer =>
{
    consumer.Concurrency = 8;        // mensagens processadas em paralelo
    consumer.PrefetchCount = 32;     // mensagens sem ack em buffer por worker
    consumer.MaxRetryAttempts = 5;
    consumer.RetryDelay = TimeSpan.FromSeconds(1);
});
```

| Opção | Padrão | Descrição |
|---|---|---|
| `Concurrency` | `1` | Workers em paralelo (um channel cada). A ordem só é garantida com `1` |
| `PrefetchCount` | `16` | Buffer no broker por worker |
| `MaxRetryAttempts` | `3` | Retentativas no processo antes da DLQ |
| `RetryDelay` | `200 ms` | Atraso da primeira retentativa; dobra a cada tentativa (máx. 1 min) |
| `DeadLetterEnabled` | `true` | Com `false`, falhas são rejeitadas sem requeue e vale a dead-letter exchange configurada no broker |
| `DeadLetterQueueSuffix` | `.dlq` | Sufixo do nome da DLQ |

### Opções de conexão

`RabbitMqOptions`, que pode ser lida da seção `QueueX:RabbitMQ` da configuração:

| Opção | Padrão | Descrição |
|---|---|---|
| `ConnectionString` | — | URI AMQP (`amqp://usuario:senha@host:5672/vhost`, `amqps://` para TLS). Sobrepõe as cinco opções abaixo |
| `Host` / `Port` | `localhost` / `5672` | Endereço do broker |
| `User` / `Password` | `guest` / `guest` | Credenciais |
| `VirtualHost` | `/` | Virtual host |
| `ClientName` | nome do assembly de entrada | Nome da conexão no painel |
| `ConnectionRetryCount` | `5` | Retentativas de conexão na inicialização (backoff exponencial). Depois disso, vale a recuperação automática |
| `PublisherChannelPoolSize` | nº de CPUs (mín. 4) | Channels mantidos abertos para publicar |
| `PublisherConfirms` | `true` | Aguarda confirmação do broker. Desligue para throughput máximo quando alguma perda eventual for aceitável |

## Serialização

O padrão é System.Text.Json. Para personalizar:

```csharp
builder.Services.AddQueueX(queuex => queuex
    .UseRabbitMq(...)
    .UseSystemTextJson(json => json.PropertyNamingPolicy = JsonNamingPolicy.CamelCase));
```

Também dá para usar qualquer formato (MessagePack, Protobuf, ...): implemente `IMessageSerializer` e chame `UseSerializer(...)`. Um payload que o serializer não consegue ler vai para a DLQ sem retentativas.

### Native AOT e trimming

As bibliotecas são marcadas como compatíveis com AOT, inclusive o binding de configuração. Num app AOT, forneça um contexto gerado por source generator:

```csharp
[JsonSerializable(typeof(PedidoCriado))]
internal partial class AppJsonContext : JsonSerializerContext;

queuex.UseSystemTextJson(json => json.TypeInfoResolver = AppJsonContext.Default);
```

## Observabilidade

O QueueX emite traces e métricas OpenTelemetry seguindo as convenções semânticas de mensageria:

```csharp
builder.Services.AddOpenTelemetry()
    .WithTracing(t => t.AddSource(QueueXDiagnostics.ActivitySourceName))
    .WithMetrics(m => m.AddMeter(QueueXDiagnostics.MeterName));
```

- **Traces:** um span `send {fila}` por publicação e um `process {fila}` por tentativa do handler. O contexto do trace viaja nos headers da mensagem, então a requisição, as mensagens que ela publica e o processamento delas aparecem num único trace. Adicione as sources `RabbitMQ.Client.*` para ter também os spans do transporte.
- **Métricas:**
  - `messaging.client.sent.messages`
  - `messaging.client.operation.duration`
  - `messaging.client.consumed.messages`
  - `messaging.process.duration`
  - `queuex.consumer.retries`
  - `queuex.consumer.rejected_messages` (mensagens que foram para a DLQ ou foram descartadas)

  Todas trazem o destino como tag e, em caso de falha, o `error.type`.
- **Logs:** estruturados, via `ILogger`.
- **Health check:**
  ```csharp
  builder.Services.AddHealthChecks().AddCheck<RabbitMqHealthCheck>("rabbitmq");
  ```

## Provider in-memory

O `QueueX.InMemory` roda o mesmo pipeline sem broker. Retentativas, dead-letter, concorrência, desligamento gracioso, `MessageContext` e tracing se comportam exatamente como no RabbitMQ, porque todos os providers compartilham o mesmo motor de entrega. As mensagens continuam sendo serializadas, então problemas de serialização aparecem.

```csharp
builder.Services.AddQueueX(queuex => queuex
    .UseInMemory()
    .AddConsumer<PedidoCriadoConsumer, PedidoCriado>("pedidos"));
```

Ele serve bem para testes de integração:

```csharp
await publisher.PublishAsync(new PedidoCriado(id, "Ada", 42m), "pedidos");

var broker = host.Services.GetRequiredService<InMemoryBroker>();
await broker.WaitUntilIdleAsync();                    // todas as mensagens tratadas (inclusive retentativas)

Assert.Equal(0, broker.GetMessageCount("pedidos.dlq"));
var falhas = broker.Drain("pedidos.dlq");             // inspeciona mensagens da DLQ e seus headers
```

As mensagens ficam na memória do processo: não são persistidas nem compartilhadas entre processos. Em produção, use um provider com broker, a menos que perder mensagens em andamento num restart seja aceitável.

## Performance

Custo por mensagem publicada num RabbitMQ 4.2 local (Apple M4, .NET 10, payload de ~300 bytes, fila durável, mensagens persistentes, message id e timestamp em toda mensagem). Rode `benchmarks/QueueX.Benchmarks` no seu hardware: os números absolutos variam bastante.

| Cenário | QueueX 3.x | QueueX 4 | |
|---|---|---|---|
| 1 chamador, com confirmação | 310 µs (sem confirmação) | **272 µs** | mais seguro, 12% mais rápido, −85% de alocação |
| 16 chamadores, com confirmação | 153 µs (sem confirmação) | **68 µs** | 2,2× |
| `PublishBatchAsync`, com confirmação | — | **14,5 µs** | ~69 mil msg/s |
| Confirms desligados | — | **5,0 µs** | ~200 mil msg/s |

De onde vem o ganho:
- Os channels ficam num pool, em vez de serem abertos e fechados a cada mensagem.
- O payload é serializado direto em buffers do pool e entregue ao cliente sem cópia.
- Os lotes são enviados em pipeline.
- O consumer desserializa direto do buffer de entrega.

## Desenvolvimento

```bash
docker compose up -d                                   # broker para o exemplo e os benchmarks
dotnet test --solution QueueX.slnx                     # testes unitários + integração (Testcontainers, precisa de Docker)
dotnet run --project samples/QueueX.Examples
dotnet run -c Release --project benchmarks/QueueX.Benchmarks -- --filter '*'
```

Vindo da 3.x? Veja o [changelog](CHANGELOG.md#migrating-from-3x).

## Licença

[MIT](LICENSE)
