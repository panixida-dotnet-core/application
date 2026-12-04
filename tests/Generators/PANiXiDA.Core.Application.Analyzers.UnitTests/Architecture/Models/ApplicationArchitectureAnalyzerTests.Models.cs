using PANiXiDA.Core.Application.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Architecture;

public sealed partial class ApplicationArchitectureAnalyzerTests
{
    [Theory(DisplayName = "A read model without its role suffix gets a rename only in its intended file")]
    [InlineData("Item.cs", null)]
    [InlineData("ItemReadModel.cs", "ItemReadModel")]
    public async Task Analyze_WhenReadModelOmitsSuffix_UsesExpectedFileName(string path, string? expected)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Items/Common/ReadModels/" + path, """
            using PANiXiDA.Core.Application.Querying;
            namespace Example.Application.Items.Common.ReadModels;
            public sealed record Item : IReadModel;
            """);

        var diagnostic = (await ApplicationWorkspace.DiagnosticsAsync(document.Project))
            .Single(item => item.Id == "PAPPLICATION003");

        diagnostic.Id.ShouldBe("PAPPLICATION003");
        diagnostic.Properties["ExpectedName"].ShouldBe(expected);
    }

    [Fact(DisplayName = "The Tactical Heroes sealed-record convention includes abstract read model and filter bases")]
    public async Task Analyze_WhenAnAbstractBaseImplementsAModelContract_ReportsTheRecordShape()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        workspace.AddDocument(project, "Items/Common/ReadModels/ModelBase.cs", """
            using PANiXiDA.Core.Application.Querying;
            namespace Example.Application.Items.Common.ReadModels;
            public abstract record ModelBase : IReadModel;
            """);
        workspace.AddDocument(project, "Items/Common/ReadModels/ItemReadModel.cs", """
            namespace Example.Application.Items.Common.ReadModels;
            public sealed record ItemReadModel : ModelBase;
            """);
        var document = workspace.AddDocument(project, "Filters.cs", """
            using PANiXiDA.Core.Application.Querying.Filtering;
            namespace Example.Application;
            public abstract record CriteriaBase : IFilter;
            public sealed record ItemsFilter : CriteriaBase;
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        diagnostics.Length.ShouldBe(2);
        diagnostics.ShouldAllBe(item => item.Id == "PAPPLICATION005");
        diagnostics.ShouldContain(item => item.GetMessage().Contains("ModelBase", StringComparison.Ordinal));
        diagnostics.ShouldContain(item => item.GetMessage().Contains("CriteriaBase", StringComparison.Ordinal));
    }

    [Theory(DisplayName = "Query diagnostics highlight the handler for an inherited result contract")]
    [InlineData("IInherited", "Evidence")]
    [InlineData("IQueryHandler<LoadQuery, Result<string>>", "Result<string>")]
    public async Task Analyze_WhenQueryResultIsUnsupported_ChoosesTheTypeArgumentOrHandlerLocation(string contract, string target)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Evidence.cs", $$"""
            using System.Threading;
            using System.Threading.Tasks;
            using PANiXiDA.Core.Application.Messaging.Mediator.Contracts;
            using PANiXiDA.Core.Application.Messaging.Mediator.Handlers;
            using PANiXiDA.Core.ResultPattern;
            namespace Example.Application;
            public sealed record LoadQuery : IQuery<Result<string>>;
            public interface IInherited : IQueryHandler<LoadQuery, Result<string>>;
            public sealed class Evidence : object, {{contract}}
            {
                public Task<Result<string>> HandleAsync(LoadQuery query, CancellationToken token) =>
                    Task.FromResult(Result.Success(string.Empty));
            }
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        var diagnostic = diagnostics.Single(item => item.Id == "PAPPLICATION009");
        var text = await document.GetTextAsync(ApplicationWorkspace.CancellationToken);
        text.ToString(diagnostic.Location.SourceSpan).ShouldBe(target);
    }
}
