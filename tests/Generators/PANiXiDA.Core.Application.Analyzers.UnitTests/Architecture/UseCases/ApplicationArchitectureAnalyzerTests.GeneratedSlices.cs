using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

using PANiXiDA.Core.Application.Analyzers.Architecture;
using PANiXiDA.Core.Application.Analyzers.Architecture.Layout;
using PANiXiDA.Core.Application.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Architecture;

public sealed partial class ApplicationArchitectureAnalyzerTests
{
    private const string OpenGeneratedSlice = """
        using System.Threading;
        using System.Threading.Tasks;
        using FluentValidation;
        using PANiXiDA.Core.Application.Messaging.Mediator.Contracts;
        using PANiXiDA.Core.Application.Messaging.Mediator.Handlers;
        using PANiXiDA.Core.ResultPattern;
        namespace Example.Application.Items.Write.Load;
        public abstract record LoadCommand<T> : ICommand<Result>;
        public abstract class LoadHandler<TValue> : ICommandHandler<LoadCommand<TValue>, Result>
        {
            public abstract Task<Result> HandleAsync(LoadCommand<TValue> request, CancellationToken cancellationToken);
        }
        public abstract class LoadCommandValidator<TItem> : AbstractValidator<LoadCommand<TItem>>;
        """;

    [Fact(DisplayName = "Generated abstract requests require a correctly named handler and a validator")]
    public async Task Analyze_ReportsInvalidComposition_When_TheRequestAndHandlerAreGenerated()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");

        var diagnostics = await AnalyzeWithGeneratorAsync(project, """
            using System.Threading;
            using System.Threading.Tasks;
            using PANiXiDA.Core.Application.Messaging.Mediator.Contracts;
            using PANiXiDA.Core.Application.Messaging.Mediator.Handlers;
            using PANiXiDA.Core.ResultPattern;
            namespace Example.Application.Items.Write.Load;
            public abstract record LoadCommand : ICommand<Result>;
            public abstract class LoadProcessor : ICommandHandler<LoadCommand, Result>
            {
                public abstract Task<Result> HandleAsync(LoadCommand request, CancellationToken cancellationToken);
            }
            """);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(["PAPPLICATION003", "PAPPLICATION011", "PAPPLICATION011"]);
        diagnostics.ShouldContain(diagnostic => diagnostic.GetMessage().Contains("exactly one validator; found 0", StringComparison.Ordinal));
        diagnostics.ShouldContain(diagnostic => diagnostic.GetMessage().Contains("requires handler 'LoadHandler'", StringComparison.Ordinal));
        diagnostics.ShouldAllBe(diagnostic => diagnostic.Properties.ContainsKey("GeneratedCode"));
    }

    [Theory(DisplayName = "Open generated slices require one semantically matching participant per role")]
    [InlineData("", 0)]
    [InlineData("public abstract class AlternateHandler<T> : LoadHandler<T>;", 2)]
    [InlineData("public abstract class AlternateValidator<T> : LoadCommandValidator<T>;", 2)]
    public async Task Analyze_MatchesOpenGeneratedParticipants_When_TheContractsUseDistinctTypeParameters(string declaration, int expected)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");

        var diagnostics = await AnalyzeWithGeneratorAsync(project, OpenGeneratedSlice + "\n" + declaration);

        diagnostics.Length.ShouldBe(expected);
        diagnostics.ShouldAllBe(diagnostic => diagnostic.Id == "PAPPLICATION011");
        if (expected > 0)
        {
            diagnostics.Count(diagnostic => diagnostic.GetMessage().Contains("found 2", StringComparison.Ordinal)).ShouldBe(1);
        }
    }

    [Fact(DisplayName = "An incorrectly named generated request still defines the expected participant names")]
    public async Task Analyze_UsesTheRoleSuffix_When_TheGeneratedRequestNameOmitsIt()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var source = OpenGeneratedSlice.Replace("LoadCommand<", "Load<", StringComparison.Ordinal);

        var diagnostics = await AnalyzeWithGeneratorAsync(project, source);

        var diagnostic = diagnostics.ShouldHaveSingleItem();
        diagnostic.Id.ShouldBe("PAPPLICATION003");
        diagnostic.GetMessage().ShouldContain("must end with 'Command'");
    }

    [Theory(DisplayName = "A virtual partial declaration cannot supply placement for an authored source declaration")]
    [InlineData("LoadCommand.cs", false)]
    [InlineData("Commands.cs", true)]
    public async Task Analyze_UsesTheAuthorFile_When_OnlyPartOfTheRequestIsGenerated(string fileName, bool wrongFile)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var declaration = workspace.AddDocument(project, $"Items/Write/Load/{fileName}", """
            namespace Example.Application.Items.Write.Load;
            public abstract partial record LoadCommand<T>;
            """);
        var source = OpenGeneratedSlice.Replace("abstract record LoadCommand", "abstract partial record LoadCommand", StringComparison.Ordinal);

        var diagnostics = await AnalyzeWithGeneratorAsync(declaration.Project, source);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(wrongFile ? ["PAPPLICATION011"] : Array.Empty<string>());
        if (wrongFile)
        {
            diagnostics[0].Location.SourceTree!.FilePath.ShouldBe(declaration.FilePath);
        }
    }

    [Fact(DisplayName = "A handler serving two generated requests has one role suffix diagnostic and placement per request")]
    public async Task Analyze_ReportsTheRoleSuffixOnce_When_AHandlerServesMultipleGeneratedRequests()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");

        var diagnostics = await AnalyzeWithGeneratorAsync(project, """
            using FluentValidation;
            using PANiXiDA.Core.Application.Messaging.Mediator.Contracts;
            using PANiXiDA.Core.Application.Messaging.Mediator.Handlers;
            using PANiXiDA.Core.ResultPattern;
            namespace Example.Application.Items.Write.Load;
            public abstract record LoadCommand : ICommand<Result>;
            public abstract record SaveCommand : ICommand<Result>;
            public interface IProcessor : ICommandHandler<LoadCommand, Result>, ICommandHandler<SaveCommand, Result>;
            public abstract class LoadCommandValidator : AbstractValidator<LoadCommand>;
            public abstract class SaveCommandValidator : AbstractValidator<SaveCommand>;
            """);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(["PAPPLICATION003", "PAPPLICATION011", "PAPPLICATION011"]);
        diagnostics.ShouldContain(diagnostic => diagnostic.GetMessage().Contains("requires handler 'LoadHandler'", StringComparison.Ordinal));
        diagnostics.ShouldContain(diagnostic => diagnostic.GetMessage().Contains("requires handler 'SaveHandler'", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "Compiler inputs have physical placement even when a generator uses a rooted custom path")]
    public async Task Analyze_UsesCompileMetadata_When_GeneratedTreesHaveRootedPaths()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var wrongFile = workspace.AddDocument(project, "Items/Contracts/Port.cs", """
            namespace Example.Application.Items.Abstractions;
            public interface Port;
            """);
        var handler = workspace.AddDocument(wrongFile.Project, "Items/Write/Load/LoadHandler.cs", """
            namespace Example.Application.Items.Write.Load;
            public abstract partial class LoadHandler<TValue>;
            """);
        var root = Path.Combine(Path.GetTempPath(), project.Name);
        var metadata = $$"""
            is_global = true
            {{ApplicationSourceFiles.CompileInputsOption}} = true

            [{{wrongFile.FilePath!.Replace('\\', '/')}}]
            {{ApplicationSourceFiles.CompileExtensionOption}} = .cs

            [{{handler.FilePath!.Replace('\\', '/')}}]
            {{ApplicationSourceFiles.CompileExtensionOption}} = .cs
            """;
        var configured = handler.Project.AddAnalyzerConfigDocument("CompileInputs.globalconfig", SourceText.From(metadata),
            filePath: Path.Combine(root, "CompileInputs.globalconfig")).Project;
        var source = OpenGeneratedSlice + "\nnamespace Example.Application.Items.Abstractions { public interface IPort; }";
        source = source.Replace("namespace Example.Application.Items.Write.Load;", "namespace Example.Application.Items.Write.Load {", StringComparison.Ordinal)
            .Replace("abstract class LoadHandler", "abstract partial class LoadHandler", StringComparison.Ordinal)
            .Replace("\nnamespace Example.Application.Items.Abstractions", "\n}\nnamespace Example.Application.Items.Abstractions", StringComparison.Ordinal);

        var diagnostics = await AnalyzeWithGeneratorAsync(configured, source, Path.Combine(root, "CustomOutput"));

        var diagnostic = diagnostics.ShouldHaveSingleItem();
        diagnostic.Id.ShouldBe("PAPPLICATION012");
        diagnostic.Location.SourceTree!.FilePath.ShouldBe(wrongFile.FilePath);
    }

    [Fact(DisplayName = "Generated trees in the intermediate directory need no canonical project files without MSBuild metadata")]
    public async Task Analyze_SkipsPhysicalSlicePlacement_When_GeneratorUsesTheIntermediateDirectory()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");

        var diagnostics = await AnalyzeWithGeneratorAsync(project, OpenGeneratedSlice, Path.Combine(Path.GetTempPath(), project.Name, "obj"));

        diagnostics.ShouldBeEmpty();
    }

    [Theory(DisplayName = "Synthetic generated abstractions are checked for allowed kinds without a physical file requirement")]
    [InlineData("public interface IItem;", false)]
    [InlineData("public sealed class Item;", true)]
    public async Task Analyze_ChecksAbstractionShape_When_TheSourceHasNoPhysicalFilename(string declaration, bool invalid)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");

        var diagnostics = await AnalyzeWithGeneratorAsync(project,
            "namespace Example.Application.Items.Abstractions;\n" + declaration, hint: "Anonymous.cs");

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(invalid ? ["PAPPLICATION012"] : Array.Empty<string>());
        diagnostics.ShouldAllBe(diagnostic => diagnostic.GetMessage().Contains("abstract class or delegate", StringComparison.Ordinal)
            && diagnostic.Properties.ContainsKey("GeneratedCode"));
    }

    private static async Task<Diagnostic[]> AnalyzeWithGeneratorAsync(Project project, string source, string? outputDirectory = null,
        string hint = "SliceFixtures.g.cs")
    {
        var cancellationToken = ApplicationWorkspace.CancellationToken;
        var compilation = await project.GetCompilationAsync(cancellationToken);
        var driver = CSharpGeneratorDriver.Create([new SliceFixtureGenerator(source, hint).AsSourceGenerator()],
            parseOptions: (CSharpParseOptions)project.ParseOptions!,
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, false, outputDirectory));
        driver.RunGeneratorsAndUpdateCompilation(compilation!, out var generated, out var generatorDiagnostics, cancellationToken);
        generatorDiagnostics.ShouldBeEmpty();
        generated.GetDiagnostics(cancellationToken).ShouldNotContain(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        return (await generated.WithAnalyzers([new ApplicationArchitectureAnalyzer()], project.AnalyzerOptions)
            .GetAnalyzerDiagnosticsAsync(cancellationToken)).ToArray();
    }

    private sealed class SliceFixtureGenerator(string source, string hint) : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            context.RegisterPostInitializationOutput(output => output.AddSource(hint, source));
        }
    }
}
