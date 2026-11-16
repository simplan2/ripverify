namespace RipVerify.Core.Services;

public sealed class FileValidator : IFileValidator
{
    public bool IsCueToolsAvailable(string? path)
    {
        if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
        {
            return true;
        }

        var found = FindInPath("CUETools.ARCUE.exe") ?? FindInPath("CUETools.Console.exe");
        return !string.IsNullOrEmpty(found);
    }

    public string? FindInPath(string fileName)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathEnv))
        {
            return null;
        }

        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(dir, fileName);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            catch
            {
                // Ignore invalid paths
            }
        }

        return null;
    }
}
