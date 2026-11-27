using RipVerify.Core.Abstractions;
using RipVerify.Infrastructure.Audio;

namespace RipVerify.Infrastructure;

using Microsoft.Extensions.DependencyInjection;
using RipVerify.Infrastructure.Batch;
using RipVerify.Infrastructure.Cue;
using RipVerify.Infrastructure.FileSystem;
using RipVerify.Infrastructure.MusicBrainz;
using RipVerify.Infrastructure.Process;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddRipVerifyInfrastructure(this IServiceCollection services)
    {
        services.AddSingleton<IFolderScanner, FolderScanner>();
        services.AddSingleton<ICueFixerService, CueFixerService>();
        services.AddSingleton<ICueSanitizer, CueSanitizer>();
        services.AddSingleton<ICueGenerator, CueGenerator>();
        services.AddSingleton<ICueMetadataReader, TagLibMetadataReader>();
        services.AddSingleton<IProcessRunner, ProcessRunner>();
        services.AddSingleton<ICueVerifyOverlayService, CueVerifyOverlayService>();
        services.AddSingleton<ICueToolsRunner, CueToolsRunner>();
        services.AddSingleton<CueToolsOutputParser>();
        services.AddSingleton<IMusicBrainzClient, MusicBrainzClient>();
        services.AddSingleton<MusicBrainzRateLimiter>();
        services.AddSingleton<MusicBrainzCache>();
        services.AddSingleton<IBatchProcessor, BatchProcessor>();
        services.AddSingleton<IBatchCoordinator, BatchCoordinator>();
        services.AddSingleton<ISpectrumAnalysisService, SpectrumAnalysisService>();
        return services;
    }
}
