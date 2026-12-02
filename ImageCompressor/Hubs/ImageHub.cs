using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace ImageCompressor.Hubs;

/// <summary>
/// Server-to-client notifications about image processing. Messages are addressed with
/// <c>Clients.User(userId)</c>; the user id comes from the NameIdentifier claim set by UserSessionMiddleware.
/// </summary>
[Authorize]
public class ImageHub : Hub
{
    public const string Path = "/hubs/images";

    /// <summary>Client method receiving the updated image (<c>CompressedImageResponseData</c>).</summary>
    public const string ImageUpdatedMethod = "imageUpdated";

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
