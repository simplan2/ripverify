using System;
using RipVerify.Core.Models;

namespace RipVerify.Core.Abstractions;

public sealed record CueVerifyOverlay(string CuePath, IDisposable Cleanup) : IDisposable
{
    public void Dispose() => Cleanup.Dispose();
}

public interface ICueVerifyOverlayService
{
    CueVerifyOverlay Create(CueSheet cue, VerificationOverrides verificationOverrides);
}
