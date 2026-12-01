using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeActions;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

using PANiXiDA.Core.Application.Generators.Architecture;

namespace PANiXiDA.Core.Application.UnitTests.Architecture;

internal sealed class ApplicationWorkspace : IDisposable
{
    private static readonly ImmutableArray<MetadataReference> References =
    [
        .. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path))
    ];

    private readonly AdhocWorkspace _workspace = new();

    internal static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    internal Project AddProject(string name, bool enable = true, params string[] options)
    {
        var root = Path.Combine(Path.GetTempPath(), name);
        var project = _workspace.AddProject(name, LanguageNames.CSharp)
            .WithCompilationOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
            .WithParseOptions(new CSharpParseOptions(LanguageVersion.Latest))
            .WithDefaultNamespace(name);
        var config = string.Join("\n", new[]
        {
            "is_global = true",
            $"panixida_application.architecture = {enable}",
            $"build_property.ProjectDir = {root}"
        }.Concat(options));

        project = project.AddMetadataReferences(References).AddAnalyzerConfigDocument(".globalconfig", SourceText.From(config),
            filePath: Path.Combine(root, ".globalconfig")).Project;
        _workspace.TryApplyChanges(project.Solution).ShouldBeTrue();
        return _workspace.CurrentSolution.GetProject(project.Id)!;
    }

    internal Document AddDocument(Project project, string path, string code)
    {
        project = _workspace.CurrentSolution.GetProject(project.Id)!;
        var folders = path.Split('/');
        var document = project.AddDocument(Path.GetFileName(path), SourceText.From(code), folders.Take(folders.Length - 1),
            Path.Combine(Path.GetTempPath(), project.Name, path));
        _workspace.TryApplyChanges(document.Project.Solution).ShouldBeTrue();
        return _workspace.CurrentSolution.GetDocument(document.Id)!;
    }

    internal Solution Current => _workspace.CurrentSolution;

    internal void AddReference(Project from, Project to)
    {
        var project = Current.GetProject(from.Id)!.AddProjectReference(new ProjectReference(to.Id));
        _workspace.TryApplyChanges(project.Solution).ShouldBeTrue();
    }

    internal static async Task<ImmutableArray<Diagnostic>> DiagnosticsAsync(Project project)
    {
        var compilation = await project.GetCompilationAsync(CancellationToken);
        return await compilation!.WithAnalyzers([new ApplicationArchitectureAnalyzer()], project.AnalyzerOptions)
            .GetAnalyzerDiagnosticsAsync(CancellationToken);
    }

    internal static async Task<List<CodeAction>> ActionsAsync(Document document, Diagnostic diagnostic, CodeFixProvider provider)
    {
        var actions = new List<CodeAction>();
        await provider.RegisterCodeFixesAsync(new CodeFixContext(document, diagnostic, (action, _) => actions.Add(action), CancellationToken));
        return actions;
    }

    internal static async Task<Solution> ApplyAsync(CodeAction action)
    {
        var operations = await action.GetOperationsAsync(CancellationToken);
        return operations.OfType<ApplyChangesOperation>().ShouldHaveSingleItem().ChangedSolution;
    }

    internal static async Task<string> TextAsync(Solution solution, Document document)
    {
        return (await solution.GetDocument(document.Id)!.GetTextAsync(CancellationToken)).ToString();
    }

    public void Dispose()
    {
        _workspace.Dispose();
    }

    internal sealed class SolutionDiagnostics : FixAllContext.DiagnosticProvider
    {
        public override async Task<IEnumerable<Diagnostic>> GetDocumentDiagnosticsAsync(Document document, CancellationToken cancellationToken)
        {
            var tree = await document.GetSyntaxTreeAsync(cancellationToken);
            return (await DiagnosticsAsync(document.Project)).Where(diagnostic => diagnostic.Location.SourceTree == tree);
        }

        public override Task<IEnumerable<Diagnostic>> GetProjectDiagnosticsAsync(Project project, CancellationToken cancellationToken)
        {
            return Task.FromResult(Enumerable.Empty<Diagnostic>());
        }

        public override async Task<IEnumerable<Diagnostic>> GetAllDiagnosticsAsync(Project project, CancellationToken cancellationToken)
        {
            return await DiagnosticsAsync(project);
        }
    }
}
