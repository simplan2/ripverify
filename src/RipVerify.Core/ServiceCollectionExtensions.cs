namespace RipVerify.Core;

using Microsoft.Extensions.DependencyInjection;
using RipVerify.Core.Services;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddRipVerifyCore(this IServiceCollection services)
    {
        services.AddSingleton<ISettingsService, SettingsService>();
        services.AddSingleton<IFileValidator, FileValidator>();
        return services;
    }
}
