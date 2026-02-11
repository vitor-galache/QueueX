# QueueX
<img src="https://api.nuget.org/v3-flatcontainer/queuex/1.0.1/icon" alt="Logo do pacote" width="800" height="800" />

Pacote com intuito de simplificar a integração de serviços de mensageria (RabbitMQ, Kafka) com ecossistema .NET.

## Introdução

### Pré-requisitos
- .NET 9 ou superior

### Instalação

Para utilizar o RabbitMQ como provedor:
1. Abra o Package Manager Console no Visual Studio e execute o comando `Install-Package QueueX.RabbitMQ`
2. Via CLI execute: `dotnet add package QueueX.RabbitMQ`

Nota: O pacote `QueueX` core será instalado automaticamente como dependência.

## Exemplo de Uso

### Configuração
Adicione a configuração Program.cs do seu serviço para registrar o QueueX e os seus consumidores personalizados:

```csharp
// Program.cs

var builder = Host.CreateApplicationBuilder(args);

// Configuração do QueueX com RabbitMQ
// Nota: Certifique-se de ter o pacote QueueX.RabbitMQ instalado
builder.Services.AddQueueX(options =>
{
    options.Host = "localhost";
    options.User = "guest";
    options.Password = "guest";
    options.Port = 5672;
});

// Registro do consumidor
builder.Services.AddQueueConsumer<MyConsumer, MyMessage>("queue-test");
```
Integração disponível apenas para RabbitMQ atualmente.

### Messages
As mensagens serão as classes que irão ser desserializadas ao consumir a mensagem no seu Background Service, cada mensagem deve ter apenas um consumidor registrado para ela.


```csharp
public class MyMessage
{
    public string Content = "Olá";
}
```


### Consumers
Os consumidores devem implementar a interface IMessageConsumer, que possuí um método HandleAsync que irá indicar como a mensagem será processada ao ser consumida.
```csharp

public class MyConsumer : IMessageConsumer<MyMessage>
{
    public async ValueTask HandleAsync(MyMessage message)
    {
        Console.WriteLine($"Received message: {message.Content}");
        Task.Delay(5000).Wait();
        await Task.CompletedTask;
    }
}
```


### Publishers
Para publicar mensagens, basta injetar a interface IMessagePublisher no seu serviço. 

Exemplo de um BackgroundService que publica mensagens periodicamente:

```csharp

public class Worker : BackgroundService
{
    private readonly IMessagePublisher _publisher;
    public Worker(IMessagePublisher publisher) => _publisher = publisher;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Publica uma mensagem do tipo MyMessage na fila "queue-test"
        await _publisher.PublishAsync(new MyMessage { Content = "Olá!" }, "queue-test");
    }
}

```
```
