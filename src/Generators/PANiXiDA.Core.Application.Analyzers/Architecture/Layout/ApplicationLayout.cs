using Microsoft.CodeAnalysis;

namespace PANiXiDA.Core.Application.Analyzers.Architecture.Layout;

internal sealed class ApplicationLayout(string assemblyName, string? projectDirectory)
{
    private readonly string? _projectPrefix = string.IsNullOrWhiteSpace(projectDirectory)
        ? null
        : Normalize(projectDirectory!).TrimEnd('/') + "/";

    internal string[]? NamespaceFolders(INamedTypeSymbol type)
    {
        var ns = type.ContainingNamespace.ToDisplayString();
        if (ns == assemblyName)
        {
            return [];
        }

        var prefix = assemblyName + ".";
        return ns.StartsWith(prefix, StringComparison.Ordinal) ? ns.Substring(prefix.Length).Split('.') : null;
    }

    internal string[]? SourceFolders(SyntaxTree tree)
    {
        var path = Normalize(tree.FilePath);
        if (_projectPrefix is null || !path.StartsWith(_projectPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var parts = path.Substring(_projectPrefix.Length).Split('/');
        return [.. parts.Take(parts.Length - 1)];
    }

    internal bool HasMatchingFile(INamedTypeSymbol type)
    {
        var folders = NamespaceFolders(type);
        return folders is not null && type.DeclaringSyntaxReferences.Any(reference =>
        {
            var source = SourceFolders(reference.SyntaxTree);
            return source is null || (source.SequenceEqual(folders, StringComparer.Ordinal)
                && FileName(reference.SyntaxTree) == type.Name);
        });
    }

    internal string? NamespaceFromFile(SyntaxTree tree, Func<string[], bool> matches)
    {
        return SourceFolders(tree) is { } folders && matches(folders)
            && folders.All(Microsoft.CodeAnalysis.CSharp.SyntaxFacts.IsValidIdentifier)
            ? assemblyName + "." + string.Join(".", folders)
            : null;
    }

    internal static bool IsUseCase(string[]? folders, string role)
    {
        return folders is { Length: >= 3 }
            && (role == "Query" ? folders[1] == "Read" : folders[1] is "Write" or "Recurring" or "Deferred");
    }

    internal static bool IsReadModel(string[]? folders)
    {
        return (folders is { Length: >= 3 } && folders[1] == "Common" && folders[2] == "ReadModels") || IsUseCase(folders, "Query") || IsUseCase(folders, "Command");
    }

    internal static bool IsSupportType(string[]? folders, string[] expected)
    {
        return folders is not null && folders.Skip(1).Take(expected.Length).SequenceEqual(expected, StringComparer.Ordinal);
    }

    internal static bool HasAbstractions(string[]? folders)
    {
        return folders?.Contains("Abstractions", StringComparer.Ordinal) == true;
    }

    internal static string? RepositoryFeature(string[]? folders, bool requireAbstractions)
    {
        if (folders is null)
        {
            return null;
        }

        var index = Array.LastIndexOf(folders, "Abstractions");
        if (index > 0)
        {
            return folders[index - 1];
        }

        return !requireAbstractions && folders.Length > 0 ? folders[0] : null;
    }

    internal static string FileName(SyntaxTree tree)
    {
        return Path.GetFileNameWithoutExtension(Normalize(tree.FilePath));
    }

    private static string Normalize(string path)
    {
        return path.Replace('\\', '/');
    }
}
