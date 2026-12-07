using MassTransit;
using Moq;

namespace ImageCompressor.Tests.Processing;

/// <summary>A mocked <see cref="ConsumeContext{T}"/> that records what a consumer publishes and sends.</summary>
internal sealed class ConsumerTestContext<TMessage> where TMessage : class
{
    public Mock<ConsumeContext<TMessage>> Context { get; } = new();

    public List<object> Published { get; } = [];

    public List<(Uri Address, object Message)> Sent { get; } = [];

    /// <summary>Makes sending to any address fail, like an unreachable broker.</summary>
    public Exception? SendError { get; set; }

    public ConsumerTestContext(TMessage message)
    {
        Context.SetupGet(c => c.Message).Returns(message);
        Context.SetupGet(c => c.CancellationToken).Returns(CancellationToken.None);
        Context
            .Setup(c => c.GetSendEndpoint(It.IsAny<Uri>()))
            .ReturnsAsync((Uri address) => CreateEndpoint(address));
    }

    public ConsumeContext<TMessage> Object => Context.Object;

    /// <summary>Records a typed <c>Publish&lt;T&gt;</c> call.</summary>
    public void CapturePublish<T>() where T : class =>
        Context
            .Setup(c => c.Publish(It.IsAny<T>(), It.IsAny<CancellationToken>()))
            .Callback<T, CancellationToken>((published, _) => Published.Add(published))
            .Returns(Task.CompletedTask);

    private readonly List<Action<Mock<ISendEndpoint>, Uri>> _sendSetups = [];

    /// <summary>Records typed <c>Send&lt;T&gt;</c> calls on every endpoint.</summary>
    public void CaptureSend<T>() where T : class =>
        _sendSetups.Add((endpoint, address) => endpoint
            .Setup(e => e.Send(It.IsAny<T>(), It.IsAny<CancellationToken>()))
            .Returns<T, CancellationToken>((sent, _) =>
            {
                if (SendError is not null)
                    return Task.FromException(SendError);
                Sent.Add((address, sent));
                return Task.CompletedTask;
            }));

    private ISendEndpoint CreateEndpoint(Uri address)
    {
        var endpoint = new Mock<ISendEndpoint>();
        foreach (var setup in _sendSetups)
            setup(endpoint, address);
        return endpoint.Object;
    }
}
