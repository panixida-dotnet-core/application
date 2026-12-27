using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

using PANiXiDA.Core.Application.Analyzers.Architecture;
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
        public abstract record LoadCommand<T> : ICommand<Result> where T : class;
        public abstract class LoadHandler<TValue> : ICommandHandler<LoadCommand<TValue>, Result> where TValue : class
        {
            public abstract Task<Result> HandleAsync(LoadCommand<TValue> request, CancellationToken cancellationToken);
        }
        public abstract class LoadCommandValidator<TItem> : AbstractValidator<LoadCommand<TItem>> where TItem : class;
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
    [InlineData("public abstract class AlternateHandler<T> : LoadHandler<T> where T : class;", 2)]
    [InlineData("public abstract class AlternateValidator<T> : LoadCommandValidator<T> where T : class;", 2)]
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
            public abstract partial record LoadCommand<T> where T : class;
            """);
        var source = OpenGeneratedSlice.Replace("public abstract record LoadCommand",
            "[System.CodeDom.Compiler.GeneratedCode(\"Test\", \"1.0\")]\npublic abstract partial record LoadCommand", StringComparison.Ordinal);

        var diagnostics = await AnalyzeWithGeneratorAsync(declaration.Project, source);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(wrongFile ? ["PAPPLICATION011"] : Array.Empty<string>());
        if (wrongFile)
        {
            diagnostics[0].Location.SourceTree!.FilePath.ShouldBe(declaration.FilePath);
        }
    }

    [Theory(DisplayName = "Only authored partial declarations can receive a use case rename")]
    [InlineData("Part.g.cs", "", null, true)]
    [InlineData("Part.designer.cs", "", null, true)]
    [InlineData("TemporaryGeneratedFile_Part.cs", "", null, true)]
    [InlineData("Part.cs", "/* <autogenerated/> */", null, true)]
    [InlineData("Part.cs", "// <auto-generated/>", null, true)]
    [InlineData("Part.cs", "// Authored declaration", null, false)]
    [InlineData("Part.cs", "", "true", true)]
    [InlineData("Part.g.cs", "", "false", false)]
    [InlineData("Part.g.cs", "", "invalid", true)]
    public async Task Analyze_OffersRenameOnlyForAuthoredParts_When_RequestIsPartial(string fileName, string header, string? setting,
        bool generated)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        workspace.AddDocument(project, "Items/Write/Load/LoadCommand.cs", """
            using PANiXiDA.Core.Application.Messaging.Mediator.Contracts;
            using PANiXiDA.Core.ResultPattern;
            namespace Example.Application.Items.Write.Load;
            public abstract partial record Load : ICommand<Result>;
            """);
        var part = workspace.AddDocument(project, $"Items/Write/Load/{fileName}", $$"""
            {{header}}
            namespace Example.Application.Items.Write.Load;
            public abstract partial record Load;
            """);
        var configured = part.Project;
        if (setting is not null)
        {
            var source = $"is_global = true\n\n[{part.FilePath!.Replace('\\', '/')}]\ngenerated_code = {setting}";
            configured = configured.AddAnalyzerConfigDocument("Probe.globalconfig", SourceText.From(source),
                filePath: Path.Combine(Path.GetTempPath(), project.Name, "Probe.globalconfig")).Project;
        }

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(configured);

        var role = diagnostics.Single(diagnostic => diagnostic.Id == "PAPPLICATION003");
        role.Properties.ContainsKey("GeneratedCode").ShouldBe(generated);
        if (!generated)
        {
            role.Properties["ExpectedName"].ShouldBe("LoadCommand");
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

    [Theory(DisplayName = "A generated request path never supplies a namespace fix for an authored handler")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Analyze_UsesTheRequestNamespace_When_TheGeneratedPathPointsToTheHandlerFolder(bool markedByAttribute)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var handler = workspace.AddDocument(project, "Items/Write/Load/Generator/Feature/LoadHandler.cs", """
            using System.Threading;
            using System.Threading.Tasks;
            using Example.Application.Items.Write.Load;
            using PANiXiDA.Core.Application.Messaging.Mediator.Handlers;
            using PANiXiDA.Core.ResultPattern;
            namespace Example.Application.Items.Write.Load.Wrong;
            public abstract class LoadHandler<T> : ICommandHandler<LoadCommand<T>, Result>
            {
                public abstract Task<Result> HandleAsync(LoadCommand<T> request, CancellationToken cancellationToken);
            }
            """);
        const string generated = """
            using FluentValidation;
            using PANiXiDA.Core.Application.Messaging.Mediator.Contracts;
            using PANiXiDA.Core.ResultPattern;
            namespace Example.Application.Items.Write.Load;
            public abstract record LoadCommand<T> : ICommand<Result>;
            public abstract class LoadCommandValidator<T> : AbstractValidator<LoadCommand<T>>;
            """;

        Diagnostic[] diagnostics;
        if (markedByAttribute)
        {
            const string generatedAttribute = "[System.CodeDom.Compiler.GeneratedCode(\"Test\", \"1.0\")]";
            var attributedSource = generated.Replace("\npublic abstract", $"\n{generatedAttribute}\npublic abstract", StringComparison.Ordinal);
            var document = workspace.AddDocument(project, "Items/Write/Load/Generator/Feature/VirtualSource.cs", attributedSource);
            diagnostics = [.. await ApplicationWorkspace.DiagnosticsAsync(document.Project)];
        }
        else
        {
            var generatedPath = Path.Combine(Path.GetDirectoryName(handler.FilePath!)!, "VirtualSource.g.cs");
            diagnostics = await AnalyzeWithGeneratorAsync(handler.Project, generated, virtualFilePath: generatedPath);
        }

        var diagnostic = diagnostics.ShouldHaveSingleItem();
        diagnostic.Id.ShouldBe("PAPPLICATION011");
        diagnostic.Properties["ExpectedNamespace"].ShouldBeNull();
    }

    [Fact(DisplayName = "Generated trees in the intermediate directory need no canonical project files")]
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
        string hint = "SliceFixtures.g.cs", string? virtualFilePath = null)
    {
        var cancellationToken = ApplicationWorkspace.CancellationToken;
        var compilation = await project.GetCompilationAsync(cancellationToken);
        var driver = CSharpGeneratorDriver.Create([new SliceFixtureGenerator(source, hint).AsSourceGenerator()],
            parseOptions: (CSharpParseOptions)project.ParseOptions!,
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, false, outputDirectory));
        var run = driver.RunGeneratorsAndUpdateCompilation(compilation!, out var generated, out var generatorDiagnostics, cancellationToken);
        if (virtualFilePath is not null)
        {
            var tree = run.GetRunResult().GeneratedTrees.Single();
            generated = generated.ReplaceSyntaxTree(tree, tree.WithFilePath(virtualFilePath));
        }

        generatorDiagnostics.ShouldBeEmpty();
        generated.GetDiagnostics(cancellationToken).ShouldNotContain(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        var diagnostics = await generated.WithAnalyzers([new ApplicationArchitectureAnalyzer()], project.AnalyzerOptions)
            .GetAnalyzerDiagnosticsAsync(cancellationToken);
        return [.. diagnostics];
    }

    private sealed class SliceFixtureGenerator(string source, string hint) : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            context.RegisterPostInitializationOutput(output => output.AddSource(hint, source));
        }
    }
}
