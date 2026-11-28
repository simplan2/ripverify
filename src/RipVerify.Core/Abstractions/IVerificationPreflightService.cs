using RipVerify.Core.Models;

namespace RipVerify.Core.Abstractions;

public interface IVerificationPreflightService
{
    Task<VerificationPreflight> CheckAsync(
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default);
}
