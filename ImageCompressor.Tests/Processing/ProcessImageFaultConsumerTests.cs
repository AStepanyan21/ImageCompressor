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
    private readonly Mock<ConsumeContext<Fault<ProcessImage>>> _context = new();

    public ProcessImageFaultConsumerTests()
    {
        var fault = new Mock<Fault<ProcessImage>>();
        fault.SetupGet(f => f.Message).Returns(new ProcessImage(5));
        fault.SetupGet(f => f.Exceptions).Returns([]);
        _context.SetupGet(c => c.Message).Returns(fault.Object);
        _context.SetupGet(c => c.CancellationToken).Returns(CancellationToken.None);
    }

    private ProcessImageFaultConsumer CreateConsumer() =>
        new(_repository.Object, NullLogger<ProcessImageFaultConsumer>.Instance);

    [Fact]
    public async Task Consume_MarksImageFailedAndNotifies()
    {
        _repository.Setup(r => r.FindProcessedImage(5, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProcessedImage { ProcessedImageId = 5, UserId = 3 });
        _repository.Setup(r => r.MarkFailed(5, ProcessImageFaultConsumer.ErrorMessage, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        await CreateConsumer().Consume(_context.Object);

        _context.Verify(c => c.Publish(
            It.Is<ImageStatusChanged>(m => m.ImageId == 5 && m.UserId == 3 && m.Status == "Failed"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Consume_AlreadyCompleted_DoesNotNotify()
    {
        _repository.Setup(r => r.FindProcessedImage(5, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProcessedImage { ProcessedImageId = 5, UserId = 3, Status = ImageProcessingStatus.Completed });
        _repository.Setup(r => r.MarkFailed(5, It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);

        await CreateConsumer().Consume(_context.Object);

        _context.Verify(c => c.Publish(It.IsAny<ImageStatusChanged>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
