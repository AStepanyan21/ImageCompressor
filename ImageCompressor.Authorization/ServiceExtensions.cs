using ImageCompressor.Authorization.Options;
using ImageCompressor.Authorization.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

namespace ImageCompressor.Authorization;

public static class ServiceExtensions
{
    /// <summary>
    /// Registers cookie-based JWT authentication (settings from the <see cref="AuthOptions.SectionName"/> section).
    /// Sessions need a cache (<c>AddRedisCache</c>), users need the database (<c>AddDatabase</c>).
    /// </summary>
    public static IServiceCollection AddAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection(AuthOptions.SectionName);
        services.Configure<AuthOptions>(section);
        var authOptions = section.Get<AuthOptions>();
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.RequireHttpsMetadata = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateLifetime = true,
                    IssuerSigningKey = authOptions!.SigningKey.GetSymmetricSecurityKey(),
                    ValidateIssuerSigningKey = true,
                    ValidateIssuer = false,
                    ValidateAudience = false
                };
                options.Events = new JwtBearerEvents
                {
                    OnMessageReceived = context =>
                    {
                        if (context.Request.Cookies.TryGetValue(authOptions!.CookieKeyName, out var token))
                        {
                            context.Token = token;
                        }

                        return Task.CompletedTask;
                    },
                    OnChallenge = context =>
                    {
                        context.HandleResponse();
                        context.Response.StatusCode = StatusCodes.Status401Unauthorized;

                        var errorResponse = new
                        {
                            error = "Unauthorized",
                            message = "Invalid or missing token."
                        };

                        return context.Response.WriteAsJsonAsync(errorResponse);
                    },
                    OnForbidden = context =>
                    {
                        context.Response.StatusCode = StatusCodes.Status403Forbidden;

                        var errorResponse = new
                        {
                            error = "Access Denied",
                            message = "You are not allowed to access this resource."
                        };

                        return context.Response.WriteAsJsonAsync(errorResponse);
                    }
                };
            });
        services.AddScoped<IUserSessionService, UserSessionService>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IJwtTokenService, JwtTokenService>();
        services.AddSingleton<IPasswordHashService, PasswordHashService>();

        return services;
    }
}