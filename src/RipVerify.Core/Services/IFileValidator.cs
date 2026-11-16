namespace RipVerify.Core.Services;

public interface IFileValidator
{
    bool IsCueToolsAvailable(string? path);
    string? FindInPath(string fileName);
}
