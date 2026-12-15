using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace PANiXiDA.Core.Application.Analyzers.Architecture.Layout;

internal sealed class ApplicationSourceFiles(AnalyzerConfigOptionsProvider options)
{
    internal const string CompileInputsOption = "build_property._PANiXiDAApplicationCompileInputs";
    internal const string CompileExtensionOption = "build_metadata.Compile.Extension";

    private readonly bool _hasCompileInputs = options.GlobalOptions.TryGetValue(CompileInputsOption, out _);

    internal bool IsPhysical(SyntaxTree tree)
    {
        return _hasCompileInputs
            ? options.GetOptions(tree).TryGetValue(CompileExtensionOption, out _)
            : Path.IsPathRooted(tree.FilePath);
    }

    internal bool HasUseCaseFilePath(SyntaxTree tree, ApplicationLayout layout)
    {
        return IsPhysical(tree) && (_hasCompileInputs
            || !ApplicationLayout.IsBuildOutput(ApplicationLayout.PathFolders(tree, layout.SourceFolders(tree))));
    }
}
