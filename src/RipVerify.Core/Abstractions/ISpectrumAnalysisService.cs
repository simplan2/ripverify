using RipVerify.Core.Models;

namespace RipVerify.Core.Abstractions;

public interface ISpectrumAnalysisService
{
    Task<SpectrumAnalysisResult> AnalyzeAsync(
        string filePath,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default);

    Task<SpectrumAnalysisResult> AnalyzeAsync(
        string filePath,
        SpectrumAnalysisOptions options,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default);
}
