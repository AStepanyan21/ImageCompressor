using ImageCompressor.EntityFramework.Repositories;
using ImageCompressor.Hubs;
using ImageCompressor.Mapping;
using ImageCompressor.Messaging.Contracts;
using MassTransit;
using Microsoft.AspNetCore.SignalR;

namespace ImageCompressor.Consumers;

/// <summary>Forwards status and progress of videos to their owners; see <see cref="ImageStatusChangedConsumer"/>.</summary>
public class VideoStatusChangedConsumer(
    IProcessedVideoRepository repository,
    IHubContext<ProcessingHub> hubContext) : IConsumer<VideoStatusChanged>
{
    public async Task Consume(ConsumeContext<VideoStatusChanged> context)
    {
        var video = await repository.FindProcessedVideo(context.Message.VideoId, context.CancellationToken);
        if (video is null)
            return; // Deleted meanwhile.

        await hubContext.Clients
            .User(video.UserId.ToString())
            .SendAsync(ProcessingHub.VideoUpdatedMethod, video.ToResponse(), context.CancellationToken);
    }
}
