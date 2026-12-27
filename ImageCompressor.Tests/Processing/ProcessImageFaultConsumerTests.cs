using ImageCompressor.EntityFramework.Repositories;
using ImageCompressor.Messaging.Contracts;
using ImageCompressor.Processing.Consumers;
using MassTransit;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace ImageCompressor.Tests.Processing;

public class ProcessImageFaultConsumerTests
{
    private readonly Mock<IProcessedImageRepository> _repository = new();

    private ProcessImageFaultConsumer CreateConsumer() =>
        new(_repository.Object, NullLogger<ProcessImageFaultConsumer>.Instance);

    private static ConsumerTestContext<Fault<T>> FaultContext<T>(T message) where T : class
    {
        var fault = new Mock<Fault<T>>();
        fault.SetupGet(f => f.Message).Returns(message);
        fault.SetupGet(f => f.Exceptions).Returns([]);
        var context = new ConsumerTestContext<Fault<T>>(fault.Object);
        context.CapturePublish<ImageStatusChanged>();
        return context;
    }

    private void SetupFailable(bool markFailed)
    {
        _repository.Setup(r => r.MarkFailed(5, ProcessImageFaultConsumer.ErrorMessage, It.IsAny<CancellationToken>()))
            .ReturnsAsync(markFailed);
    }

    [Fact]
    public async Task Consume_MarksImageFailedAndNotifies()
    {
        SetupFailable(markFailed: true);
        var context = FaultContext(new ProcessImage(5));

        await CreateConsumer().Consume(context.Object);

        Assert.Equal(new ImageStatusChanged(5), Assert.Single(context.Published));
    }

    [Fact]
    public async Task Consume_HandlesFaultsOfEveryStep()
    {
        SetupFailable(markFailed: true);
        var consumer = CreateConsumer();

        await consumer.Consume(FaultContext(new RunImageProcessing(5)).Object);
        await consumer.Consume(FaultContext(new ImageProcessed(5, "key", "image/png", 1)).Object);
        await consumer.Consume(FaultContext(new ImageProcessingFailed(5, "bad")).Object);

        _repository.Verify(r => r.MarkFailed(5, ProcessImageFaultConsumer.ErrorMessage, It.IsAny<CancellationToken>()),
            Times.Exactly(3));
    }

    [Fact]
    public async Task Consume_AlreadyFinishedOrDeleted_DoesNotNotify()
    {
        SetupFailable(markFailed: false);
        var context = FaultContext(new ProcessImage(5));

        await CreateConsumer().Consume(context.Object);

        Assert.Empty(context.Published);
    }
}
