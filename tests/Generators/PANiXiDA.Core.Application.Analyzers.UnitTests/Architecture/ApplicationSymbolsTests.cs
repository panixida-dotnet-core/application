using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using PANiXiDA.Core.Application.Analyzers.Architecture;
using PANiXiDA.Core.Application.Analyzers.UnitTests.Workspace;
using PANiXiDA.Core.Application.Shared;

namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Architecture;

public sealed class ApplicationSymbolsTests
{
    [Fact(DisplayName = "Symbol checks handle missing symbols and recognize a contract by its own definition")]
    public async Task Implements_WhenCheckingMissingAndActualContracts_DistinguishesThem()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var compilation = await project.GetCompilationAsync(ApplicationWorkspace.CancellationToken);
        var symbols = new ApplicationSymbols(compilation!);
        symbols.ReadModel.ShouldNotBeNull();

        ApplicationSymbolFacts.Same(null, null).ShouldBeFalse();
        ApplicationSymbolFacts.Same(symbols.ReadModel, null).ShouldBeFalse();
        ApplicationConventions.IsApplication(null).ShouldBeFalse();
        ApplicationConventions.IsApplication(compilation!.Assembly).ShouldBeTrue();
        ApplicationSymbolFacts.Implements(symbols.ReadModel, symbols.ReadModel).ShouldBeTrue();
    }

    [Theory(DisplayName = "Repository parameter names retain short interface names and only strip a conventional prefix")]
    [InlineData("interface I;", "I", "i")]
    [InlineData("interface Iitems;", "Iitems", "iitems")]
    [InlineData("interface IItems;", "IItems", "items")]
    [InlineData("class ItemRepository;", "ItemRepository", "itemRepository")]
    public async Task RepositoryParameterName_WhenATypeHasAnExplicitName_UsesItsConvention(string source, string typeName, string expected)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Repository.cs", source);
        var compilation = await document.Project.GetCompilationAsync(ApplicationWorkspace.CancellationToken);
        var type = compilation!.GetTypeByMetadataName(typeName)!;

        ApplicationConventions.RepositoryParameterName(type).ShouldBe(expected);
    }

    [Fact(DisplayName = "A compiler symbol lacking a name cannot supply a naming convention")]
    public async Task RepositoryParameterName_WhenTypeIsAnonymous_ReturnsNull()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Item.cs", "class Item { object Get() => new { Value = 1 }; }");
        var root = await document.GetSyntaxRootAsync(ApplicationWorkspace.CancellationToken);
        var model = await document.GetSemanticModelAsync(ApplicationWorkspace.CancellationToken);
        var expression = root!.DescendantNodes().OfType<AnonymousObjectCreationExpressionSyntax>().ShouldHaveSingleItem();
        var type = model!.GetTypeInfo(expression, ApplicationWorkspace.CancellationToken).Type!;

        ApplicationConventions.RepositoryParameterName(type).ShouldBeNull();
    }
}
