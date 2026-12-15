using Microsoft.CodeAnalysis;
using PANiXiDA.Core.Application.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Architecture;

public sealed partial class ApplicationArchitectureAnalyzerTests
{
    [Theory(DisplayName = "Repository identifier rules highlight the invalid type in qualified contracts")]
    [InlineData("global::PANiXiDA.Core.Application.Persistence.IReadRepository", "Token")]
    [InlineData("Persistence::IReadRepository", "Token")]
    [InlineData("IBase", "IItemsReadRepository")]
    public async Task Analyze_WhenRepositoryIdentifierIsInvalid_HighlightsItsLocalDeclaration(string contract, string location)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var baseType = contract == "IBase" ? contract : contract + "<Token>";
        var document = workspace.AddDocument(project, "IItemsReadRepository.cs", $$"""
            using Persistence = PANiXiDA.Core.Application.Persistence;
            namespace Example.Application;
            public readonly record struct Token(int Value);
            public interface IBase : Persistence::IReadRepository<Token>;
            public interface IItemsReadRepository : {{baseType}};
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        var matching = diagnostics.Where(item => item.Id == "PAPPLICATION006").OrderBy(item => item.Location.SourceSpan.Start);
        var diagnostic = matching.Last();
        var text = await document.GetTextAsync(ApplicationWorkspace.CancellationToken);
        text.ToString(diagnostic.Location.SourceSpan).ShouldBe(location);
    }

    [Fact(DisplayName = "Invalid repository identifiers are located in the part that declares the contract")]
    public async Task Analyze_WhenRepositoryIsPartial_HighlightsTheContractInItsDeclaringFile()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        workspace.AddDocument(project, "Items/Abstractions/IItemsReadRepository.cs", """
            namespace Example.Application.Items.Abstractions;
            public partial interface IItemsReadRepository;
            """);
        workspace.AddDocument(project, "Items/Token.cs", """
            namespace Example.Application.Items;
            public readonly record struct Token;
            """);
        var declaration = workspace.AddDocument(project, "Items/Abstractions/IItemsReadRepository.Contract.cs", """
            using PANiXiDA.Core.Application.Persistence;
            namespace Example.Application.Items.Abstractions;
            public partial interface IItemsReadRepository : IReadRepository<Token>;
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(declaration.Project);

        diagnostics.Select(item => item.Id).Order().ShouldBe(["PAPPLICATION006", "PAPPLICATION012"]);
        var diagnostic = diagnostics.Single(item => item.Id == "PAPPLICATION006");
        diagnostic.Location.SourceTree!.FilePath.ShouldBe(declaration.FilePath);
        var text = await declaration.GetTextAsync(ApplicationWorkspace.CancellationToken);
        text.ToString(diagnostic.Location.SourceSpan).ShouldBe("Token");
    }

    [Theory(DisplayName = "Repository diagnostics locate inherited contracts in the Application source")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Analyze_ReportsMetadataMemberOnTheRepository_When_TheOriginalDeclarationIsOutsideTheProject(bool useMetadata)
    {
        using var workspace = new ApplicationWorkspace();
        var infrastructure = workspace.AddProject("Example.Legacy");
        workspace.AddDocument(infrastructure, "StoredMethods.cs", """
            namespace Example.Legacy;
            public interface IStoredMethods
            {
                string Read(object input);
                object Unsupported { get; }
                private string Hidden() => "";
                public static string Utilities() => "";
            }
            """);
        var project = workspace.AddProject("Example.Application");
        if (!useMetadata)
        {
            workspace.AddReference(project, infrastructure);
        }
        var repository = workspace.AddDocument(project, "Items/Abstractions/IReadItems.cs", """
            using Example.Legacy;
            using PANiXiDA.Core.Application.Persistence;
            namespace Example.Application.Items.Abstractions;
            public interface IReadItems : IReadRepository<System.Guid>, IStoredMethods;
            """);

        var target = repository.Project;
        if (useMetadata)
        {
            using var image = new MemoryStream();
            var compilation = await workspace.Current.GetProject(infrastructure.Id)!.GetCompilationAsync(ApplicationWorkspace.CancellationToken);
            compilation!.Emit(image, cancellationToken: ApplicationWorkspace.CancellationToken).Success.ShouldBeTrue();
            target = target.AddMetadataReference(MetadataReference.CreateFromImage(image.ToArray()));
        }

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(target);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(["PAPPLICATION007", "PAPPLICATION008", "PAPPLICATION008"]);
        diagnostics.ShouldAllBe(diagnostic => diagnostic.Location.SourceTree!.FilePath == repository.FilePath);
    }

    [Fact(DisplayName = "Read repository properties and indexers validate public instance inputs and results")]
    public async Task Analyze_ValidatesAccessors_When_RepositoryInheritsPropertiesAndIndexers()
    {
        using var workspace = new ApplicationWorkspace();
        var domain = workspace.AddProject("Contracts.Domain");
        workspace.AddDocument(domain, "DomainValue.cs", "namespace Contracts.Domain; public sealed class DomainValue;");
        var project = workspace.AddProject("Example.Application");
        workspace.AddReference(project, domain);
        workspace.AddDocument(project, "Items/Abstractions/IItemsReadRepository.cs", """
            using System;
            using Contracts.Domain;
            using PANiXiDA.Core.Application.Persistence;
            namespace Example.Application.Items.Abstractions;

            public interface IItemsReadRepository : IReadRepository<Guid>, IInheritedProperties
            {
                Guid CurrentId { get; }
                static DomainValue Ignored => new();
            }
            """);
        workspace.AddDocument(project, "Items/Abstractions/IInheritedProperties.cs", """
            using System;
            using Contracts.Domain;
            namespace Example.Application.Items.Abstractions;
            public interface IInheritedProperties
            {
                DomainValue Current { get; }
                Guid this[DomainValue lookup] { get; }
                DomainValue WriteOnly { set; }
                Guid this[int index] { get; }
            }
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(workspace.Current.GetProject(project.Id)!);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(["PAPPLICATION007", "PAPPLICATION007", "PAPPLICATION008", "PAPPLICATION008"]);
        diagnostics.ShouldContain(diagnostic => diagnostic.Id == "PAPPLICATION008"
            && diagnostic.GetMessage().Contains("Current", StringComparison.Ordinal));
        diagnostics.ShouldContain(diagnostic => diagnostic.Id == "PAPPLICATION008"
            && diagnostic.GetMessage().Contains("WriteOnly", StringComparison.Ordinal)
            && diagnostic.GetMessage().Contains("found 'void'", StringComparison.Ordinal));
        diagnostics.ShouldContain(diagnostic => diagnostic.Id == "PAPPLICATION007"
            && diagnostic.GetMessage().Contains("Parameter 'lookup'", StringComparison.Ordinal));
        diagnostics.ShouldContain(diagnostic => diagnostic.Id == "PAPPLICATION007"
            && diagnostic.GetMessage().Contains("Parameter 'value'", StringComparison.Ordinal)
            && diagnostic.GetMessage().Contains("WriteOnly", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "Repository event accessors are checked as public instance contracts")]
    public async Task Analyze_ReportsInputAndResultViolations_When_RepositoryDeclaresAnEvent()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Items/Abstractions/IItemsReadRepository.cs", """
            using System;
            using PANiXiDA.Core.Application.Persistence;
            namespace Example.Application.Items.Abstractions;
            public interface IItemsReadRepository : IReadRepository<Guid>
            {
                event Action Changed;
            }
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe(["PAPPLICATION007", "PAPPLICATION007", "PAPPLICATION008", "PAPPLICATION008"]);
        diagnostics.ShouldAllBe(diagnostic => diagnostic.GetMessage().Contains("Changed", StringComparison.Ordinal));
    }
}
