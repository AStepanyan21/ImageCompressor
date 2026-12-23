using ImageCompressor.Authorization.Options;
using ImageCompressor.Authorization;
using ImageCompressor.Consumers;
using ImageCompressor.Core;
using ImageCompressor.EntityFramework;
using ImageCompressor.EntityFramework.Outbox;
using ImageCompressor.Exceptions;
using ImageCompressor.Hubs;
using ImageCompressor.Messaging;
using ImageCompressor.Options;
using ImageCompressor.Processing;
using ImageCompressor.Storage;
using ImageCompressor.Storage.Options;
using MassTransit;
using Microsoft.AspNetCore.Mvc;
using Microsoft.OpenApi.Models;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowFrontend", policy =>
    {
        policy.WithOrigins("http://localhost:5173")
              .AllowAnyMethod()
              .AllowAnyHeader();
    });
});

builder.Services.AddMvc();
// Return validation errors in the same { message } shape as ExceptionMiddleware, so the client has one error format.
builder.Services.Configure<ApiBehaviorOptions>(options =>
{
    options.InvalidModelStateResponseFactory = context =>
    {
        var message = context.ModelState.Values
            .SelectMany(entry => entry.Errors)
            .Select(error => error.ErrorMessage)
            .FirstOrDefault(error => !string.IsNullOrWhiteSpace(error)) ?? "Invalid request";

        return new BadRequestObjectResult(new { message });
    };
});
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Enter JWT token"
    });

    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            []
        }
    });
});
string? connection = builder.Configuration.GetConnectionString("ImageCompressorDb");
builder.Services.Configure<AuthOptions>(builder.Configuration.GetSection("AuthOptions"));
builder.Services.Configure<RedisSettings>(builder.Configuration.GetSection("Redis"));
builder.Services.Configure<AwsOptions>(builder.Configuration.GetSection("AwsOptions"));

builder.Services.AddCompressionService();
builder.Services.AddVideoCompressionService();
builder.Services.AddDatabase(connection!);
builder.Services.AddAuthentication(builder.Configuration);
builder.Services.AddAwsStorage();
builder.Services.AddSignalR();

// Compression runs in a background consumer. With Worker:Enabled=true (default) this API hosts it;
// set it to false when ImageCompressor.Worker runs as a separate process.
var processingEnabled = builder.Configuration.IsImageProcessingEnabled();
if (processingEnabled)
{
    builder.Services.AddImageProcessing(builder.Configuration);
}

builder.Services.AddMessaging(
    builder.Configuration,
    x =>
    {
        // ProcessImage commands from uploads go through the transactional outbox.
        x.AddImageOutbox();
        x.AddConsumer<ImageStatusChangedConsumer>().ExcludeFromConfigureEndpoints();
        x.AddConsumer<VideoStatusChangedConsumer>().ExcludeFromConfigureEndpoints();
        if (processingEnabled)
        {
            x.AddImageProcessingConsumers();
        }
    },
    (context, cfg) =>
    {
        // Auto-deleted queue per API instance: every instance receives every status event and notifies
        // the SignalR connections it holds.
        cfg.ReceiveEndpoint(new TemporaryEndpointDefinition("image-status"), endpoint =>
        {
            endpoint.ConfigureConsumer<ImageStatusChangedConsumer>(context);
        });
        cfg.ReceiveEndpoint(new TemporaryEndpointDefinition("video-status"), endpoint =>
        {
            endpoint.ConfigureConsumer<VideoStatusChangedConsumer>(context);
        });
    });
builder.Services.AddStackExchangeRedisCache(options =>
{
    var redisSettings = builder.Configuration.GetSection("Redis").Get<RedisSettings>();
    options.Configuration = redisSettings!.Configuration;
    if (!string.IsNullOrWhiteSpace(redisSettings.Password))
    {
        options.Configuration += $",password={redisSettings.Password}";
    }
});

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();
app.UseCors("AllowFrontend");
app.UseAuthentication();
app.UseMiddleware<ExceptionMiddleware>();
app.UseMiddleware<UserSessionMiddleware>();
app.UseAuthorization();
app.UseStaticFiles();

// SPA routing: for any request that doesn't match a file or API endpoint, return index.html
app.MapWhen(context => !context.Request.Path.StartsWithSegments("/api")
                       && !context.Request.Path.StartsWithSegments("/swagger")
                       && !context.Request.Path.StartsWithSegments("/hubs"), appBuilder =>
{
    appBuilder.Run(async context =>
    {
        context.Response.StatusCode = 200;
        // SendFileAsync does not set it; without it browsers have to sniff the type.
        context.Response.ContentType = "text/html; charset=utf-8";
        await context.Response.SendFileAsync("wwwroot/index.html");
    });
});

app.MapControllers();
app.MapHub<ImageHub>(ImageHub.Path);
app.Run();

// Lets integration tests start the real app with WebApplicationFactory<Program>.
public partial class Program;
