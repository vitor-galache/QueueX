using QueueX.Contracts;

namespace QueueX.Services;

/// <summary>Scoped holder that makes the current <see cref="MessageContext"/> injectable.</summary>
internal sealed class MessageContextAccessor
{
    public MessageContext? Context { get; set; }
}
