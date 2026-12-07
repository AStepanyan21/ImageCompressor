using ImageCompressor.EntityFramework.Models;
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

    private void SetupFailable(ImageProcessingStatus status, bool markFailed)
    {
        _repository.Setup(r => r.FindProcessedImage(5, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProcessedImage { ProcessedImageId = 5, UserId = 3, Status = status });
        _repository.Setup(r => r.MarkFailed(5, ProcessImageFaultConsumer.ErrorMessage, It.IsAny<CancellationToken>()))
            .ReturnsAsync(markFailed);
    }

    [Fact]
    public async Task Consume_MarksImageFailedAndNotifies()
    {
        SetupFailable(ImageProcessingStatus.Processing, markFailed: true);
        var context = FaultContext(new ProcessImage(5));

        await CreateConsumer().Consume(context.Object);

        Assert.Equal(new ImageStatusChanged(5, 3, "Failed"), Assert.Single(context.Published));
    }

    [Fact]
    public async Task Consume_HandlesFaultsOfEveryStep()
    {
        SetupFailable(ImageProcessingStatus.Processing, markFailed: true);
        var consumer = CreateConsumer();

        await consumer.Consume(FaultContext(new RunImageProcessing(5)).Object);
        await consumer.Consume(FaultContext(new ImageProcessed(5, "key", "image/png", 1)).Object);
        await consumer.Consume(FaultContext(new ImageProcessingFailed(5, "bad")).Object);

        _repository.Verify(r => r.MarkFailed(5, ProcessImageFaultConsumer.ErrorMessage, It.IsAny<CancellationToken>()),
            Times.Exactly(3));
    }

    [Fact]
    public async Task Consume_AlreadyCompleted_DoesNotNotify()
    {
        SetupFailable(ImageProcessingStatus.Completed, markFailed: false);
        var context = FaultContext(new ProcessImage(5));

        await CreateConsumer().Consume(context.Object);

        Assert.Empty(context.Published);
    }

    [Fact]
    public async Task Consume_DeletedImage_DoesNothing()
    {
        _repository.Setup(r => r.FindProcessedImage(5, It.IsAny<CancellationToken>())).ReturnsAsync((ProcessedImage?)null);
        var context = FaultContext(new ProcessImage(5));

        await CreateConsumer().Consume(context.Object);

        _repository.Verify(r => r.MarkFailed(It.IsAny<uint>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Empty(context.Published);
    }
}
