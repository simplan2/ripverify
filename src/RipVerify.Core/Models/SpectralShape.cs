namespace RipVerify.Core.Models;

/// <summary>
/// Shape of the high-frequency spectrum, independent of metadata and database evidence.
/// </summary>
public enum SpectralShape
{
    FullSpectrum,
    NaturalRolloff,
    MasterLimited,
    Brickwall
}
