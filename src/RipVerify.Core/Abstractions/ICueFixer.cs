namespace RipVerify.Core.Abstractions;

using RipVerify.Core.Models;

public interface IFolderScanner
{
    Task<ScanResult> ScanAsync(ScanInput input, CancellationToken cancellationToken);
}

public interface ICueFixerService
{
    Task<CueFixResult> FixAsync(ScanResult scan, CancellationToken cancellationToken);
}

public interface ICueSanitizer
{
    Task<CueSheet> SanitizeAsync(string cuePath, CancellationToken cancellationToken);
}

public interface ICueGenerator
{
    Task<CueSheet?> GenerateAsync(AlbumMetadata metadata, CancellationToken cancellationToken);
}

public interface ICueMetadataReader
{
    Task<AlbumMetadata> ReadAlbumMetadataAsync(
        IReadOnlyList<string> filePaths,
        CancellationToken cancellationToken);
}

public interface IMusicBrainzClient
{
    Task<AlbumMetadata?> FindReleaseByTocAsync(
        string toc,
        CancellationToken cancellationToken);
    Task<AlbumMetadata?> FindReleaseByDiscIdAsync(string discId, CancellationToken cancellationToken);
    Task<AlbumMetadata?> GetReleaseAsync(string releaseId, CancellationToken cancellationToken);
}
