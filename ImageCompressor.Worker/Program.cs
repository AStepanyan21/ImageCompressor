using ImageCompressor.EntityFramework;
using ImageCompressor.EntityFramework.Outbox;
using ImageCompressor.Messaging;
using ImageCompressor.Processing;
using ImageCompressor.Storage;

// Standalone compression host: lets heavy image processing run (and scale, and crash) apart from the API.
// The API can host the same consumers itself when Worker:Enabled is true.
var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddDatabase(builder.Configuration);
builder.Services.AddAwsStorage(builder.Configuration);
builder.Services.AddMediaProcessing(builder.Configuration);
builder.Services.AddMessaging(builder.Configuration, x =>
{
    x.AddTransactionalOutbox();
    x.AddMediaProcessingConsumers();
});

builder.Build().Run();
