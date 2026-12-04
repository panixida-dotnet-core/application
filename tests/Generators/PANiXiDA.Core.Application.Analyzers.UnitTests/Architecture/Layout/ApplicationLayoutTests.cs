using PANiXiDA.Core.Application.Analyzers.Architecture.Layout;
using PANiXiDA.Core.Application.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Architecture.Layout;

public sealed class ApplicationLayoutTests
{
    [Fact(DisplayName = "Linked or mismatched namespaces cannot satisfy layout requirements on their own")]
    public void Layout_WhenNamespaceCannotBeResolved_DoesNotMatch()
    {
        ApplicationLayout.IsUseCase(null, "Command").ShouldBeFalse();
        ApplicationLayout.IsUseCase(["Items", "Unexpected", "List"], "Command").ShouldBeFalse();
        ApplicationLayout.IsSupportType(null, ["Services"]).ShouldBeFalse();
        ApplicationLayout.HasAbstractions(null).ShouldBeFalse();
    }

    [Theory(DisplayName = "Repository feature inference follows the Abstractions option")]
    [InlineData(null, false, null)]
    [InlineData("", false, null)]
    [InlineData("Items", true, null)]
    [InlineData("Items", false, "Items")]
    [InlineData("Items/Common/Abstractions", true, "Common")]
    [InlineData("Items/Abstractions", true, "Items")]
    public void RepositoryFeature_WhenFoldersAreKnown_UsesTheConfiguredLocation(string? location,
        bool requireAbstractions, string? expected)
    {
        string[]? folders = location is "" ? [] : location?.Split('/');

        var result = ApplicationLayout.RepositoryFeature(folders, requireAbstractions);

        result.ShouldBe(expected);
    }

    [Theory(DisplayName = "Namespace candidates use the project directory and verify valid C# folders")]
    [InlineData(@"C:\repo\App\", "c:/REPO/App/Items/Read/List/ListQuery.cs", "Example.Application.Items.Read.List")]
    [InlineData("/repo/App", "/repo/App/Items/Read/invalid-name/ListQuery.cs", null)]
    [InlineData("/repo/App", "/repo/Shared/Items/Read/List/ListQuery.cs", null)]
    [InlineData(null, "/repo/App/Items/Read/List/ListQuery.cs", null)]
    [InlineData("/repo/App", "/repo/App/Items/Write/List/ListQuery.cs", null)]
    public async Task NamespaceFromFile_WhenResolvingQueryDestination_UsesKnownFolders(string? projectDirectory,
        string path, string? expected)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "ListQuery.cs", "public sealed class ListQuery;").WithFilePath(path);
        var tree = await document.GetSyntaxTreeAsync(ApplicationWorkspace.CancellationToken);
        var layout = new ApplicationLayout("Example.Application", projectDirectory);

        var result = layout.NamespaceFromFile(tree!, folders => ApplicationLayout.IsUseCase(folders, "Query"));

        result.ShouldBe(expected);
    }

    [Theory(DisplayName = "Source matching accounts for linked files, declared namespaces and file names")]
    [InlineData("Example.Application", "/repo/App/Query.cs", true)]
    [InlineData("Example.Application.Items", "/repo/App/Items/Query.cs", true)]
    [InlineData("Example.Application.Items", "/repo/App/Items/Other.cs", false)]
    [InlineData("Example.Application.Items", "/repo/App/Other/Query.cs", false)]
    [InlineData("Example.Application.Items", "/shared/Query.cs", true)]
    [InlineData("Other.Application", "/repo/App/Query.cs", false)]
    public async Task HasMatchingFile_WhenCheckingTypeDeclaration_MatchesFileWithinProject(string names, string path, bool expected)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Query.cs", $"namespace {names}; public sealed class Query;").WithFilePath(path);
        var compilation = await document.Project.GetCompilationAsync(ApplicationWorkspace.CancellationToken);
        var type = compilation!.GetTypeByMetadataName(names + ".Query");
        type.ShouldNotBeNull();
        var layout = new ApplicationLayout("Example.Application", "/repo/App");

        var result = layout.HasMatchingFile(type);

        result.ShouldBe(expected);
    }
}
