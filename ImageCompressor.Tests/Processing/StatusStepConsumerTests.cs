using ImageCompressor.EntityFramework.DAO;
using ImageCompressor.EntityFramework.Models;
using ImageCompressor.EntityFramework.Repositories;
using ImageCompressor.Messaging.Contracts;
using ImageCompressor.Processing.Consumers;
using ImageCompressor.Storage.Interfaces;
using MassTransit;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace ImageCompressor.Tests.Processing;

/// <summary>
/// The short steps that change the status. Their publishes and sends go through the consumer outbox
/// (configured on the endpoint), so here it is enough to check what they change and what they emit.
/// </summary>
public class StatusStepConsumerTests
{
    private const uint ImageId = 42;
    private const uint UserId = 7;

    private readonly Mock<IProcessedImageRepository> _repository = new();
    private readonly Mock<IStorageService> _storage = new();

    private void SetupImage(ImageProcessingStatus status = ImageProcessingStatus.Processing) =>
        _repository.Setup(r => r.FindProcessedImage(ImageId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProcessedImage { ProcessedImageId = ImageId, UserId = UserId, Status = status });

    private static ConsumerTestContext<T> Context<T>(T message) where T : class
    {
        var context = new ConsumerTestContext<T>(message);
        context.CapturePublish<ImageStatusChanged>();
        context.CaptureSend<RunImageProcessing>();
        return context;
    }

    // --- Start ---

    private StartImageProcessingConsumer CreateStart() =>
        new(_repository.Object, NullLogger<StartImageProcessingConsumer>.Instance);

    [Fact]
    public async Task Start_MarksProcessing_PublishesIt_AndQueuesTheHeavyStep()
    {
        SetupImage(ImageProcessingStatus.Pending);
        _repository.Setup(r => r.TryStartProcessing(ImageId, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var context = Context(new ProcessImage(ImageId));

        await CreateStart().Consume(context.Object);

        Assert.Equal(new ImageStatusChanged(ImageId, UserId, "Processing"), Assert.Single(context.Published));
        var (address, message) = Assert.Single(context.Sent);
        Assert.Equal(QueueNames.RunImageProcessingAddress, address);
        Assert.Equal(new RunImageProcessing(ImageId), message);
    }

    [Fact]
    public async Task Start_AlreadyFinished_DoesNothing()
    {
        SetupImage(ImageProcessingStatus.Completed);
        _repository.Setup(r => r.TryStartProcessing(ImageId, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var context = Context(new ProcessImage(ImageId));

        await CreateStart().Consume(context.Object);

        Assert.Empty(context.Published);
        Assert.Empty(context.Sent);
    }

    [Fact]
    public async Task Start_DeletedImage_DoesNothing()
    {
        _repository.Setup(r => r.FindProcessedImage(ImageId, It.IsAny<CancellationToken>())).ReturnsAsync((ProcessedImage?)null);
        var context = Context(new ProcessImage(ImageId));

        await CreateStart().Consume(context.Object);

        _repository.Verify(r => r.TryStartProcessing(It.IsAny<uint>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Empty(context.Sent);
    }

    // --- Finish ---

    private FinishImageProcessingConsumer CreateFinish() =>
        new(_repository.Object, _storage.Object, NullLogger<FinishImageProcessingConsumer>.Instance);

    private static readonly ImageProcessed Processed = new(ImageId, "compressed/7/result.png", "image/png", 123);

    [Fact]
    public async Task Finish_Processed_MarksCompletedAndPublishesIt()
    {
        SetupImage();
        _repository.Setup(r => r.MarkCompleted(ImageId, It.IsAny<CompletedImageData>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        var context = Context(Processed);

        await CreateFinish().Consume(context.Object);

        _repository.Verify(r => r.MarkCompleted(ImageId, It.Is<CompletedImageData>(d =>
            d.ResultStorageKey == Processed.ResultStorageKey
            && d.ResultContentType == Processed.ResultContentType
            && d.ResultSize == Processed.ResultSize), It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(new ImageStatusChanged(ImageId, UserId, "Completed"), Assert.Single(context.Published));
        _storage.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Finish_ImageChangedMeanwhile_DeletesTheResultWithoutEvent()
    {
        SetupImage(ImageProcessingStatus.Completed);
        _repository.Setup(r => r.MarkCompleted(ImageId, It.IsAny<CompletedImageData>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        var context = Context(Processed);

        await CreateFinish().Consume(context.Object);

        _storage.Verify(s => s.DeleteAsync(Processed.ResultStorageKey, It.IsAny<CancellationToken>()), Times.Once);
        Assert.Empty(context.Published);
    }

    [Fact]
    public async Task Finish_ImageDeleted_DeletesTheResult()
    {
        _repository.Setup(r => r.FindProcessedImage(ImageId, It.IsAny<CancellationToken>())).ReturnsAsync((ProcessedImage?)null);
        var context = Context(Processed);

        await CreateFinish().Consume(context.Object);

        _repository.Verify(r => r.MarkCompleted(It.IsAny<uint>(), It.IsAny<CompletedImageData>(), It.IsAny<CancellationToken>()), Times.Never);
        _storage.Verify(s => s.DeleteAsync(Processed.ResultStorageKey, It.IsAny<CancellationToken>()), Times.Once);
        Assert.Empty(context.Published);
    }

    [Fact]
    public async Task Finish_Failed_MarksFailedAndPublishesIt()
    {
        SetupImage();
        _repository.Setup(r => r.MarkFailed(ImageId, "bad", It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var context = Context(new ImageProcessingFailed(ImageId, "bad"));

        await CreateFinish().Consume(context.Object);

        Assert.Equal(new ImageStatusChanged(ImageId, UserId, "Failed"), Assert.Single(context.Published));
    }

    [Fact]
    public async Task Finish_FailedButAlreadyFinished_DoesNotPublish()
    {
        SetupImage(ImageProcessingStatus.Completed);
        _repository.Setup(r => r.MarkFailed(ImageId, It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var context = Context(new ImageProcessingFailed(ImageId, "bad"));

        await CreateFinish().Consume(context.Object);

        Assert.Empty(context.Published);
    }
}
