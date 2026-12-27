using ImageCompressor.Authorization;
using ImageCompressor.Caching;
using ImageCompressor.Core;
using ImageCompressor.EntityFramework;
using ImageCompressor.Extensions;
using ImageCompressor.Hubs;
using ImageCompressor.Middleware;
using ImageCompressor.Storage;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddApi();
builder.Services.AddSwagger();
builder.Services.AddSignalR();
builder.Services.AddDatabase(builder.Configuration);
builder.Services.AddRedisCache(builder.Configuration);
builder.Services.AddAwsStorage(builder.Configuration);
builder.Services.AddAuthentication(builder.Configuration);
// Uploads are checked here even when the processing itself runs in the worker.
builder.Services.AddCompressionService();
builder.Services.AddVideoCompressionService(builder.Configuration);
builder.Services.AddApiMessaging(builder.Configuration);

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();
app.UseAuthentication();
app.UseMiddleware<ExceptionMiddleware>();
app.UseMiddleware<UserSessionMiddleware>();
app.UseAuthorization();
app.UseStaticFiles();
app.UseSpaFallback();

app.MapControllers();
app.MapHub<ProcessingHub>(ProcessingHub.Path);
app.Run();

// Lets integration tests start the real app with WebApplicationFactory<Program>.
public partial class Program;
