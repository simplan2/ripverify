namespace RipVerify.Core.Models;

public sealed class AppSettings
{
    public string CueToolsPath { get; set; } = string.Empty;
    public string DefaultLanguage { get; set; } = "en";
    public bool FirstRunCompleted { get; set; }
    public string LastMode { get; set; } = "verification";
}
