# QueueX

<img src="assets/icon.png" alt="QueueX" width="140" align="right" />

**Mensageria leve e de alta performance para .NET.** Publique e consuma mensagens tipadas com uma API mínima e padrões seguros para produção: ack manual, retentativas, dead-letter, desligamento gracioso e publisher confirms.

🇺🇸 [Read in English](README.md)

| Pacote | Descrição |
|---|---|
| `QueueX.RabbitMQ` | Provider RabbitMQ: é este que você instala |
| `QueueX` | Integração com hosting e injeção de dependência (instalado automaticamente) |
| `QueueX.Abstractions` | Só as interfaces, para bibliotecas que apenas publicam ou consomem |

Requer **.NET 10**.

## Início rápido

```bash
dotnet add package QueueX.RabbitMQ
docker compose up -d   # RabbitMQ local, painel em http://localhost:15672
```

```csharp
var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddQueueX(options =>
{
    options.Host = "localhost";
    options.User = "guest";
    options.Password = "guest";
});

builder.Services.AddQueueConsumer<PedidoCriadoConsumer, PedidoCriado>("pedidos");

await builder.Build().RunAsync();
```

### Mensagens

Qualquer tipo que o `System.Text.Json` serialize:

```csharp
public sealed record PedidoCriado(Guid PedidoId, string Cliente, decimal Total);
```

### Consumers

```csharp
public sealed class PedidoCriadoConsumer(AppDbContext db) : IMessageConsumer<PedidoCriado>
{
    public async ValueTask HandleAsync(PedidoCriado message, CancellationToken cancellationToken)
    {
        db.Pedidos.Add(new Pedido(message.PedidoId, message.Total));
        await db.SaveChangesAsync(cancellationToken);
    }
}
```

- O consumer é resolvido num **novo escopo de DI a cada mensagem**, então serviços scoped como `DbContext` funcionam.
- Retornar normalmente **confirma (ack)** a mensagem. Lançar exceção aciona a política de retentativa (veja abaixo).
- O `CancellationToken` é sinalizado quando a aplicação está desligando. Repasse-o.
- O mesmo consumer pode ser registrado em várias filas, e vários consumers podem tratar o mesmo tipo de mensagem.

### Publicando

Injete `IMessagePublisher` (singleton thread-safe):

```csharp
public sealed class Checkout(IMessagePublisher publisher)
{
    public ValueTask FinalizarAsync(PedidoCriado pedido, CancellationToken ct) =>
        publisher.PublishAsync(pedido, "pedidos", ct);
}
```

Quando o `PublishAsync` termina, o broker já confirmou que armazenou a mensagem. A fila de destino é declarada no primeiro uso, então uma mensagem publicada antes de algum consumer subir não se perde.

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
builder.Services.AddQueueConsumer<PedidoCriadoConsumer, PedidoCriado>("pedidos", consumer =>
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

| Opção | Padrão | Descrição |
|---|---|---|
| `Host` / `Port` | `localhost` / `5672` | Endereço do broker |
| `User` / `Password` | `guest` / `guest` | Credenciais |
| `VirtualHost` | `/` | Virtual host do RabbitMQ |
| `ClientName` | nome do assembly de entrada | Nome da conexão no painel |
| `ConnectionRetryCount` | `5` | Retentativas de conexão na inicialização (backoff exponencial). Depois disso, vale a recuperação automática |
| `PublisherChannelPoolSize` | nº de CPUs (mín. 4) | Channels mantidos abertos para publicar |
| `PublisherConfirms` | `true` | Aguarda confirmação do broker. Desligue para throughput máximo quando alguma perda eventual for aceitável |
| `JsonSerializerOptions` | padrão | Configuração da serialização |

## Native AOT e trimming

As bibliotecas são marcadas como compatíveis com AOT. Num app AOT, forneça um contexto gerado por source generator:

```csharp
[JsonSerializable(typeof(PedidoCriado))]
internal partial class AppJsonContext : JsonSerializerContext;

builder.Services.AddQueueX(options =>
{
    options.JsonSerializerOptions = new JsonSerializerOptions { TypeInfoResolver = AppJsonContext.Default };
});
```

## Performance

Custo por mensagem publicada num RabbitMQ 4.2 local (Apple M4, .NET 10, payload de ~300 bytes, fila durável, mensagens persistentes). Rode `benchmarks/QueueX.Benchmarks` no seu hardware: os números absolutos variam bastante.

| Cenário | QueueX 3.x | QueueX 4 | |
|---|---|---|---|
| 1 chamador, com confirmação | 317 µs (sem confirmação) | **288 µs** | mais seguro, 9% mais rápido, −88% de alocação |
| 16 chamadores, com confirmação | 178 µs (sem confirmação) | **68 µs** | 2,6× |
| `PublishBatchAsync`, com confirmação | — | **12,9 µs** | ~77 mil msg/s |
| Confirms desligados | — | **7,3 µs** | ~137 mil msg/s |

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
