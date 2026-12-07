using ImageCompressor.EntityFramework;
using ImageCompressor.EntityFramework.Outbox;
using ImageCompressor.Messaging;
using ImageCompressor.Processing;
using ImageCompressor.Storage;
using ImageCompressor.Storage.Options;

// Standalone compression host: lets heavy image processing run (and scale, and crash) apart from the API.
// The API can host the same consumers itself when Worker:Enabled is true.
var builder = Host.CreateApplicationBuilder(args);

builder.Services.Configure<AwsOptions>(builder.Configuration.GetSection("AwsOptions"));
builder.Services.AddDatabase(builder.Configuration.GetConnectionString("ImageCompressorDb")!);
builder.Services.AddAwsStorage();
builder.Services.AddImageProcessing(builder.Configuration);
builder.Services.AddMessaging(builder.Configuration, x =>
{
    x.AddImageOutbox();
    x.AddImageProcessingConsumers();
});

builder.Build().Run();
