using PANiXiDA.Core.Application.Shared;

namespace PANiXiDA.Core.Application.SourceGenerators.Querying.Sources;

internal static class ReadModelSourcePath
{
    private const string Read = "Read";
    private const string Common = "Common";
    private const string ReadModels = "ReadModels";
    private const char Separator = '/';

    private static readonly HashSet<string> ExcludedDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin", "obj", "Generated", "Migrations"
    };

    internal static string? Slice(string path, string? project)
    {
        if (string.IsNullOrWhiteSpace(project))
        {
            return string.Empty;
        }

        var root = ApplicationFilePaths.Normalize(project!).TrimEnd(Separator) + Separator;
        var comparison = root[0] == Separator ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        if (!path.StartsWith(root, comparison))
        {
            return string.Empty;
        }

        var parts = path.Substring(root.Length).Split(Separator);
        if (parts.Take(parts.Length - 1).Any(ExcludedDirectories.Contains))
        {
            return null;
        }

        if (parts.Length < 4 || parts.Any(part => part is "" or "." or ".."))
        {
            return string.Empty;
        }

        return parts[1] switch
        {
            Read => parts[0] + Separator + parts[parts.Length - 2],
            Common when parts[2] == ReadModels => parts[0] + Separator + Common,
            _ => string.Empty
        };
    }
}
