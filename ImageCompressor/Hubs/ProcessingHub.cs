using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace ImageCompressor.Hubs;

/// <summary>
/// Server-to-client notifications about image and video processing. Messages are addressed with
/// <c>Clients.User(userId)</c>; the user id comes from the NameIdentifier claim set by UserSessionMiddleware.
/// </summary>
[Authorize]
public class ProcessingHub : Hub
{
    public const string Path = "/hubs/images";

    /// <summary>Client method receiving the updated image (<c>ProcessedImageResponseData</c>).</summary>
    public const string ImageUpdatedMethod = "imageUpdated";

    /// <summary>Client method receiving the updated video (<c>ProcessedVideoResponseData</c>), also on progress.</summary>
    public const string VideoUpdatedMethod = "videoUpdated";

    public override async Task OnConnectedAsync()
    {
        // A valid JWT whose Redis session has expired carries no user id: nothing could ever be delivered.
        if (string.IsNullOrEmpty(Context.UserIdentifier))
        {
            Context.Abort();
            return;
        }

        await base.OnConnectedAsync();
    }
}
