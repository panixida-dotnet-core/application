using Microsoft.CodeAnalysis;

namespace PANiXiDA.Core.Application.Shared;

internal static class ApplicationFilePaths
{
    internal static string FileName(SyntaxTree tree)
    {
        return Path.GetFileNameWithoutExtension(Normalize(tree.FilePath));
    }

    internal static string Normalize(string path)
    {
        return path.Replace('\\', '/');
    }
}
