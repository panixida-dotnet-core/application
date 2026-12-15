using PANiXiDA.Core.Application.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Architecture;

public sealed partial class ApplicationArchitectureAnalyzerTests
{
    [Theory(DisplayName = "Open abstract participants use source names and share the request namespace and folder")]
    [InlineData("LoadHandler", "Items/Write/Load/LoadHandler.cs", "Load", "LoadCommandValidator", "Items/Write/Load/LoadCommandValidator.cs", 0, 0)]
    [InlineData("LoadProcessor", "Items/Write/Load/LoadProcessor.cs", "Load", "LoadRules", "Items/Write/Load/LoadRules.cs", 2, 2)]
    [InlineData("AlternateHandler", "Items/Write/Load/AlternateHandler.cs", "Load", "LoadCommandValidator", "Items/Write/Load/LoadCommandValidator.cs", 0, 1)]
    [InlineData("LoadHandler", "Items/Write/Other/LoadHandler.cs", "Other", "LoadCommandValidator", "Items/Write/Load/Rules.cs", 0, 2)]
    [InlineData("LoadHandler", "Items/Write/Other/LoadHandler.cs", "Load", "LoadCommandValidator", "Items/Write/Load/LoadCommandValidator.cs", 0, 1)]
    public async Task Analyze_ChecksOpenAbstractParticipants_When_TheyMatchTheRequest(string handler, string handlerPath, string handlerFolder,
        string validator, string validatorPath, int suffixes, int placements)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        workspace.AddDocument(project, "Items/Write/Load/LoadCommand.cs", """
            using PANiXiDA.Core.Application.Messaging.Mediator.Contracts;
            using PANiXiDA.Core.ResultPattern;
            namespace Example.Application.Items.Write.Load;
            public abstract record LoadCommand<T> : ICommand<Result>;
            """);
        workspace.AddDocument(project, handlerPath, $$"""
            using System.Threading;
            using System.Threading.Tasks;
            using Example.Application.Items.Write.Load;
            using PANiXiDA.Core.Application.Messaging.Mediator.Handlers;
            using PANiXiDA.Core.ResultPattern;
            namespace Example.Application.Items.Write.{{handlerFolder}};
            public abstract class {{handler}}<TValue> : ICommandHandler<LoadCommand<TValue>, Result>
            {
                public abstract Task<Result> HandleAsync(LoadCommand<TValue> command, CancellationToken token);
            }
            """);
        var document = workspace.AddDocument(project, validatorPath, $$"""
            using FluentValidation;
            namespace Example.Application.Items.Write.Load;
            public abstract class {{validator}}<TItem> : AbstractValidator<LoadCommand<TItem>>;
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        diagnostics.Length.ShouldBe(suffixes + placements);
        diagnostics.Count(diagnostic => diagnostic.Id == "PAPPLICATION003").ShouldBe(suffixes);
        diagnostics.Count(diagnostic => diagnostic.Id == "PAPPLICATION011" && !diagnostic.GetMessage().Contains("exactly one", StringComparison.Ordinal)).ShouldBe(placements);
    }

    [Fact(DisplayName = "Abstract slice counts use only matching local handler and validator contracts")]
    public async Task Analyze_ExcludesOtherAssembliesAndDirectValidatorInterfaces_When_CountingAbstractSliceParts()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        workspace.AddDocument(project, "Items/Write/Load/LoadCommand.cs", """
            using PANiXiDA.Core.Application.Messaging.Mediator.Contracts;
            using PANiXiDA.Core.ResultPattern;
            namespace Example.Application.Items.Write.Load;
            public abstract record LoadCommand : ICommand<Result>;
            """);
        workspace.AddDocument(project, "Items/Write/Load/LoadCommandValidator.cs", """
            using FluentValidation;
            namespace Example.Application.Items.Write.Load;
            public interface LoadCommandValidator : IValidator<LoadCommand>;
            """);
        var foreign = workspace.AddProject("Foreign.Application");
        workspace.AddReference(foreign, project);
        workspace.AddDocument(foreign, "ForeignParts.cs", """
            using Example.Application.Items.Write.Load;
            using FluentValidation;
            using PANiXiDA.Core.Application.Messaging.Mediator.Handlers;
            using PANiXiDA.Core.ResultPattern;
            namespace Foreign.Application;
            public interface ForeignHandler : ICommandHandler<LoadCommand, Result>;
            public abstract class ForeignValidator : AbstractValidator<LoadCommand>;
            """);

        var localDiagnostics = await ApplicationWorkspace.DiagnosticsAsync(workspace.Current.GetProject(project.Id)!);
        var foreignDiagnostics = await ApplicationWorkspace.DiagnosticsAsync(workspace.Current.GetProject(foreign.Id)!);

        localDiagnostics.Length.ShouldBe(2);
        localDiagnostics.ShouldAllBe(diagnostic => diagnostic.Id == "PAPPLICATION011" && diagnostic.GetMessage().Contains("found 0", StringComparison.Ordinal));
        foreignDiagnostics.ShouldBeEmpty();
    }

    [Theory(DisplayName = "An abstract validator joins a concrete request slice and must share its physical folder")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Analyze_IncludesAnAbstractValidator_When_ItIsTheOnlyNonConcretePart(bool hasProjectDirectory)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        workspace.AddDocument(project, "Items/Write/Load/LoadCommand.cs", """
            using PANiXiDA.Core.Application.Messaging.Mediator.Contracts;
            using PANiXiDA.Core.ResultPattern;
            namespace Example.Application.Items.Write.Load;
            public sealed record LoadCommand : ICommand<Result>;
            """);
        var document = workspace.AddDocument(project, "Items/Write/Load/LoadCommandValidator.cs", """
            using FluentValidation;
            namespace Example.Application.Items.Write.Load;
            public abstract class LoadCommandValidator : AbstractValidator<LoadCommand>;
            """);
        var solution = document.Project.Solution.WithDocumentFilePath(document.Id,
            Path.Combine(Path.GetTempPath(), "Linked", "LoadCommandValidator.cs"));
        if (!hasProjectDirectory)
        {
            solution = solution.RemoveAnalyzerConfigDocument(document.Project.AnalyzerConfigDocuments.Single().Id);
        }

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(solution.GetProject(project.Id)!);

        diagnostics.Length.ShouldBe(hasProjectDirectory ? 2 : 1);
        diagnostics.ShouldAllBe(diagnostic => diagnostic.Id == "PAPPLICATION011");
        diagnostics.Count(diagnostic => diagnostic.GetMessage().Contains("exactly one handler; found 0", StringComparison.Ordinal)).ShouldBe(1);
    }
}
