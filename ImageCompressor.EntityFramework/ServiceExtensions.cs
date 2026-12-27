using ImageCompressor.EntityFramework.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ImageCompressor.EntityFramework;

public static class ServiceExtensions
{
    public const string ConnectionStringName = "ImageCompressorDb";

    /// <summary>PostgreSQL context and repositories (connection string <see cref="ConnectionStringName"/>).</summary>
    public static IServiceCollection AddDatabase(this IServiceCollection services, IConfiguration configuration)
    {
        // May be missing when EF Core tools build the host (e.g. the migrations bundle), so it is not checked here.
        var connectionString = configuration.GetConnectionString(ConnectionStringName);
        services.AddDbContext<ApplicationContext>(options => options.UseNpgsql(connectionString));

        services.AddScoped<IProcessedImageRepository, ProcessedImageRepository>();
        services.AddScoped<IProcessedVideoRepository, ProcessedVideoRepository>();
        services.AddScoped<IUserRepository, UserRepository>();

        return services;
    }
}