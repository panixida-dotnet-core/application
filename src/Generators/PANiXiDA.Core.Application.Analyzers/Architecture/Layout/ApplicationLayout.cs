using Microsoft.CodeAnalysis;

using PANiXiDA.Core.Application.Shared;

namespace PANiXiDA.Core.Application.Analyzers.Architecture.Layout;

internal sealed class ApplicationLayout(string assemblyName, string? projectDirectory)
{
    internal const string CommonFolder = "Common";
    internal const string PathSeparator = "/";
    internal const string FeaturePathPrefix = "<Feature>/";
    internal const string QueryUseCasePath = $"{FeaturePathPrefix}{ReadFolder}/{UseCasePlaceholder}";
    internal const string CommandUseCasePath = $"{FeaturePathPrefix}({WriteFolder}|{RecurringFolder}|{DeferredFolder})/{UseCasePlaceholder}";
    internal const string ReadModelPath = $"{FeaturePathPrefix}<Operation>/{UseCasePlaceholder} or {FeaturePathPrefix}{CommonFolder}/{ReadModelsFolder}";
    internal const string AbstractionsFolder = "Abstractions";

    private const string UseCasePlaceholder = "<UseCase>";
    private const string ReadFolder = "Read";
    private const string WriteFolder = "Write";
    private const string RecurringFolder = "Recurring";
    private const string DeferredFolder = "Deferred";
    private const string ReadModelsFolder = "ReadModels";
    private const string BuildOutputFolder = "bin";
    private const string IntermediateOutputFolder = "obj";

    private readonly string? _projectPrefix = string.IsNullOrWhiteSpace(projectDirectory)
        ? null
        : ApplicationFilePaths.Normalize(projectDirectory!).TrimEnd('/') + PathSeparator;

    internal bool HasProjectDirectory => _projectPrefix is not null;

    internal string[]? NamespaceFolders(INamedTypeSymbol type)
    {
        var ns = type.ContainingNamespace.ToDisplayString();
        if (ns == assemblyName)
        {
            return [];
        }

        var prefix = assemblyName + ApplicationMetadataNames.NamespaceSeparator;
        return ns.StartsWith(prefix, StringComparison.Ordinal) ? ns.Substring(prefix.Length).Split('.') : null;
    }

    internal string[]? SourceFolders(SyntaxTree tree)
    {
        var path = ApplicationFilePaths.Normalize(tree.FilePath);
        if (_projectPrefix is null || !path.StartsWith(_projectPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return SplitFolders(path.Substring(_projectPrefix.Length));
    }

    internal static string[] PathFolders(SyntaxTree tree, string[]? sourceFolders)
    {
        return sourceFolders ?? SplitFolders(ApplicationFilePaths.Normalize(tree.FilePath));
    }

    private static string[] SplitFolders(string path)
    {
        var parts = path.Split('/');
        return [.. parts.Take(parts.Length - 1)];
    }

    internal static bool IsBuildOutput(string[] pathFolders)
    {
        return pathFolders.Contains(BuildOutputFolder, StringComparer.OrdinalIgnoreCase)
            || pathFolders.Contains(IntermediateOutputFolder, StringComparer.OrdinalIgnoreCase);
    }

    internal bool HasMatchingFile(INamedTypeSymbol type)
    {
        return HasMatchingFile(type, type.DeclaringSyntaxReferences.Select(reference => reference.SyntaxTree), requireProjectFile: false);
    }

    internal bool HasMatchingFile(INamedTypeSymbol type, IEnumerable<SyntaxTree> trees, bool requireProjectFile)
    {
        var folders = NamespaceFolders(type);
        return folders is not null && trees.Any(tree =>
        {
            var source = SourceFolders(tree);
            return source is null
                ? !requireProjectFile || !HasProjectDirectory
                : source.SequenceEqual(folders, StringComparer.Ordinal) && ApplicationFilePaths.FileName(tree) == type.Name;
        });
    }

    internal bool HasExpectedDeclaration(INamedTypeSymbol type, string projectRelativePath)
    {
        return _projectPrefix is null || type.DeclaringSyntaxReferences.Any(reference =>
            ApplicationFilePaths.Normalize(reference.SyntaxTree.FilePath) == _projectPrefix + projectRelativePath);
    }

    internal string? NamespaceFromFile(SyntaxTree tree, Func<string[], bool> matches)
    {
        return SourceFolders(tree) is { } folders && matches(folders)
            && folders.All(Microsoft.CodeAnalysis.CSharp.SyntaxFacts.IsValidIdentifier)
            ? assemblyName + ApplicationMetadataNames.NamespaceSeparator + string.Join(ApplicationMetadataNames.NamespaceSeparator, folders)
            : null;
    }

    internal static bool IsUseCase(string[]? folders, string role)
    {
        return folders is { Length: >= 3 }
            && (role == ApplicationSymbols.QuerySuffix ? folders[1] == ReadFolder : folders[1] is WriteFolder or RecurringFolder or DeferredFolder);
    }

    internal static bool IsReadModel(string[]? folders)
    {
        return (folders is { Length: >= 3 } && folders[1] == CommonFolder && folders[2] == ReadModelsFolder)
            || IsUseCase(folders, ApplicationSymbols.QuerySuffix) || IsUseCase(folders, ApplicationSymbols.CommandSuffix);
    }

    internal static bool IsSupportType(string[]? folders, string[] expected)
    {
        return folders is not null && folders.Skip(1).Take(expected.Length).SequenceEqual(expected, StringComparer.Ordinal);
    }

    internal static bool HasAbstractions(string[]? folders)
    {
        return folders?.Contains(AbstractionsFolder, StringComparer.Ordinal) == true;
    }

    internal static string? RepositoryFeature(string[]? folders)
    {
        if (folders is null)
        {
            return null;
        }

        var index = Array.LastIndexOf(folders, AbstractionsFolder);
        return index > 0 ? folders[index - 1] : null;
    }
}
