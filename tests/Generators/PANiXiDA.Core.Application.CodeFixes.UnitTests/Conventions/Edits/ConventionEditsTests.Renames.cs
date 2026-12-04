using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using PANiXiDA.Core.Application.Analyzers.Architecture;
using PANiXiDA.Core.Application.CodeFixes.Conventions;
using PANiXiDA.Core.Application.CodeFixes.UnitTests.Workspace;

namespace PANiXiDA.Core.Application.CodeFixes.UnitTests;

public sealed partial class ConventionEditsTests
{
    [Fact(DisplayName = "Repository migration skips a declaration that is no longer tracked")]
    public async Task RenameRepositoryParameters_WhenDeclarationIsMissing_RejectsTheEdit()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Repository.cs", "public interface IRepository;");

        var updated = await ConventionEdits.RenameRepositoryParametersAsync(document, new SyntaxAnnotation(),
            "repository", ApplicationWorkspace.CancellationToken);

        updated.ShouldBeNull();
    }

    [Fact(DisplayName = "Repository migration renames only matching constructor parameters")]
    public async Task RenameRepositoryParameters_WhenOtherParametersReferenceTheRepository_KeepsTheirNames()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var repository = workspace.AddDocument(project, "Items/Abstractions/IItemsReadRepository.cs", """
            namespace Example.Application.Items.Abstractions;
            public interface IItemsReadRepository;
            """);
        var consumer = workspace.AddDocument(project, "Consumer.cs", """
            using System;
            using Example.Application.Items.Abstractions;
            namespace Example.Application;
            public sealed class Consumer(IItemsReadRepository oldRepository, IItemsReadRepository alternate)
            {
                public IItemsReadRepository Read() => oldRepository;
                public IItemsReadRepository Alternate() => alternate;
                public static IItemsReadRepository Echo(IItemsReadRepository oldRepository) => oldRepository;
            }
            public sealed class DeferredConsumer(Lazy<IItemsReadRepository> oldRepository)
            {
                public IItemsReadRepository Read() => oldRepository.Value;
            }
            """);
        repository = workspace.Current.GetDocument(repository.Id)!;
        var root = (await repository.GetSyntaxRootAsync(ApplicationWorkspace.CancellationToken))!;
        var declaration = root.DescendantNodes().OfType<InterfaceDeclarationSyntax>().ShouldHaveSingleItem();
        var annotation = new SyntaxAnnotation();
        repository = repository.WithSyntaxRoot(root.ReplaceNode(declaration, declaration.WithAdditionalAnnotations(annotation)));

        var solution = await ConventionEdits.RenameRepositoryParametersAsync(repository, annotation, "oldRepository",
            ApplicationWorkspace.CancellationToken);

        solution.ShouldNotBeNull();
        var updated = await ApplicationWorkspace.TextAsync(solution, consumer);
        updated.ShouldContain("Consumer(IItemsReadRepository itemsReadRepository, IItemsReadRepository alternate)");
        updated.ShouldContain("Read() => itemsReadRepository;");
        updated.ShouldContain("Echo(IItemsReadRepository oldRepository) => oldRepository;");
        updated.ShouldContain("DeferredConsumer(Lazy<IItemsReadRepository> oldRepository)");
    }

    [Theory(DisplayName = "Repository migration rejects missing parameter anchors and conflicting names")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RenameParameters_WhenPreconditionsFail_RejectsTheEdit(bool trackParameter)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Consumer.cs", """
            public class Consumer(object oldRepository, object repository)
            {
                public object Old { get; } = oldRepository;
                public object Current { get; } = repository;
            }
            """);
        var annotation = new SyntaxAnnotation();
        if (trackParameter)
        {
            var root = (await document.GetSyntaxRootAsync(ApplicationWorkspace.CancellationToken))!;
            var parameter = root.DescendantNodes().OfType<ParameterSyntax>().Single(node => node.Identifier.ValueText == "oldRepository");
            document = document.WithSyntaxRoot(root.ReplaceNode(parameter, parameter.WithAdditionalAnnotations(annotation)));
        }

        var updated = await ConventionEdits.RenameParametersAsync(document.Project.Solution, [(document.Id, annotation)],
            "repository", ApplicationWorkspace.CancellationToken);

        updated.ShouldBeNull();
    }

    [Theory(DisplayName = "A type rename requires a type declaration with a valid name and matching file")]
    [InlineData("namespace Example.Application; public class Item;", "Expected", "Expected.cs", true)]
    [InlineData("namespace Example.Application; public class Item;", "bad-name", "bad-name.cs", false)]
    [InlineData("namespace Example.Application; public class Item;", "Expected", "Different.cs", false)]
    public async Task Apply_WhenRenameTargetIsInvalid_RejectsTheEdit(string source, string name, string file, bool isNamespace)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, file, source);
        var root = await document.GetSyntaxRootAsync(ApplicationWorkspace.CancellationToken);
        var node = isNamespace
            ? (SyntaxNode)root!.DescendantNodes().OfType<BaseNamespaceDeclarationSyntax>().ShouldHaveSingleItem()
            : root!.DescendantNodes().OfType<BaseTypeDeclarationSyntax>().ShouldHaveSingleItem();
        var rule = new ApplicationArchitectureAnalyzer().SupportedDiagnostics.Single(item => item.Id == "PAPPLICATION003");
        var properties = ImmutableDictionary<string, string?>.Empty.Add("ExpectedName", name);
        ConventionEdit.TryCreate(Diagnostic.Create(rule, node.GetLocation(), properties, "Item", "Command"), out var edit).ShouldBeTrue();

        var updated = await ConventionEdits.ApplyAsync(document, node, edit, ApplicationWorkspace.CancellationToken);

        updated.ShouldBeNull();
    }
}
