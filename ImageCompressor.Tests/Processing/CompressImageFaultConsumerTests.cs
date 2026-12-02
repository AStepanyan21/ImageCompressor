using ImageCompressor.EntityFramework.Models;
using ImageCompressor.EntityFramework.Repositories;
using ImageCompressor.Messaging.Contracts;
using ImageCompressor.Processing.Consumers;
using MassTransit;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace ImageCompressor.Tests.Processing;

public class CompressImageFaultConsumerTests
{
    private readonly Mock<ICompressedImageRepository> _repository = new();
    private readonly Mock<ConsumeContext<Fault<CompressImage>>> _context = new();

    public CompressImageFaultConsumerTests()
    {
        var fault = new Mock<Fault<CompressImage>>();
        fault.SetupGet(f => f.Message).Returns(new CompressImage(5));
        fault.SetupGet(f => f.Exceptions).Returns([]);
        _context.SetupGet(c => c.Message).Returns(fault.Object);
        _context.SetupGet(c => c.CancellationToken).Returns(CancellationToken.None);
    }

    private CompressImageFaultConsumer CreateConsumer() =>
        new(_repository.Object, NullLogger<CompressImageFaultConsumer>.Instance);

    [Fact]
    public async Task Consume_MarksImageFailedAndNotifies()
    {
        _repository.Setup(r => r.FindCompressedImage(5, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CompressedImage { CompressedImageId = 5, UserId = 3 });
        _repository.Setup(r => r.MarkFailed(5, CompressImageFaultConsumer.ErrorMessage, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        await CreateConsumer().Consume(_context.Object);

        _context.Verify(c => c.Publish(
            It.Is<ImageStatusChanged>(m => m.ImageId == 5 && m.UserId == 3 && m.Status == "Failed"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Consume_AlreadyCompleted_DoesNotNotify()
    {
        _repository.Setup(r => r.FindCompressedImage(5, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CompressedImage { CompressedImageId = 5, UserId = 3, Status = ImageProcessingStatus.Completed });
        _repository.Setup(r => r.MarkFailed(5, It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);

        await CreateConsumer().Consume(_context.Object);

        _context.Verify(c => c.Publish(It.IsAny<ImageStatusChanged>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
