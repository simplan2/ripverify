using System.Globalization;

namespace RipVerify.Infrastructure.Cue;

internal static class CueToolsArgumentsBuilder
{
    public static IReadOnlyList<string> BuildVerifyArguments(string cuePath, int? offsetSamples = null)
    {
        var arguments = new List<string> { "-v" };
        if (offsetSamples is int offset && offset != 0)
        {
            arguments.Add("-O");
            arguments.Add(offset.ToString(CultureInfo.InvariantCulture));
        }

        arguments.Add(cuePath);
        return arguments;
    }
}
