using Microsoft.CodeAnalysis;

using PANiXiDA.Core.Application.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Architecture;

public sealed partial class ApplicationArchitectureAnalyzerTests
{
    private const string AggregateFilterId = "PAPPLICATION026";
    private const string FilterPath = "People/Common/Filters/PeopleFilter.cs";
    private const string FilterValidatorPath = "People/Common/Filters/PeopleFilterValidator.cs";
    private const string ValidFilter = "public sealed record PeopleFilter : IFilter;";
    private const string ValidValidator = "public sealed class PeopleFilterValidator : AbstractValidator<PeopleFilter>;";

    [Fact(DisplayName = "An aggregate requires a filter even when the Application project has no declarations")]
    public async Task Analyze_FindsMissingFiltersFromAggregateDeclarations()
    {
        using var workspace = new ApplicationWorkspace();
        var domain = AddFilterDomain(workspace);
        var application = workspace.AddProject("Example.Application");
        workspace.AddReference(application, domain);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(workspace.Current.GetProject(application.Id)!);

        var diagnostic = diagnostics.ShouldHaveSingleItem();
        diagnostic.Id.ShouldBe(AggregateFilterId);
        diagnostic.GetMessage().ShouldContain("Example.Application.People.Common.Filters.PeopleFilter");
        diagnostic.Location.ShouldBe(Location.None);
    }

    [Theory(DisplayName = "Aggregate filters and validators require an exact namespace, declaration and project-relative file")]
    [InlineData(ValidFilter, ValidValidator, FilterPath, FilterValidatorPath, true, 0)]
    [InlineData(ValidFilter, null, FilterPath, FilterValidatorPath, true, 1)]
    [InlineData(ValidFilter, ValidValidator, "Common/PeopleFilter.cs", "Common/PeopleFilterValidator.cs", true, 2)]
    [InlineData(ValidFilter, ValidValidator, "Common/PeopleFilter.cs", "Common/PeopleFilterValidator.cs", false, 0)]
    [InlineData("public sealed class PeopleFilter : IFilter;", ValidValidator, FilterPath, FilterValidatorPath, true, 1)]
    [InlineData("public abstract record PeopleFilter : IFilter;", ValidValidator, FilterPath, FilterValidatorPath, true, 1)]
    [InlineData("public sealed record PeopleFilter;", ValidValidator, FilterPath, FilterValidatorPath, true, 1)]
    [InlineData(ValidFilter, "public abstract class PeopleFilterValidator : AbstractValidator<PeopleFilter>;", FilterPath, FilterValidatorPath, true, 1)]
    [InlineData(ValidFilter, "public sealed class PeopleFilterValidator : AbstractValidator<string>;", FilterPath, FilterValidatorPath, true, 1)]
    [InlineData(ValidFilter, "public sealed class PeopleFilterValidator<T> : AbstractValidator<PeopleFilter>;", FilterPath, FilterValidatorPath, true, 1)]
    public async Task Analyze_ChecksAggregateFilterPair(string filter, string? validator, string filterFile, string validatorFile,
        bool hasProjectDirectory, int expected)
    {
        using var workspace = new ApplicationWorkspace();
        var domain = AddFilterDomain(workspace);
        var application = workspace.AddProject("Example.Application");
        workspace.AddReference(application, domain);
        workspace.AddDocument(application, filterFile, "using PANiXiDA.Core.Application.Querying.Filtering;\n"
            + "namespace Example.Application.People.Common.Filters;\n" + filter);
        if (validator is not null)
        {
            workspace.AddDocument(application, validatorFile, "using FluentValidation;\n"
                + "namespace Example.Application.People.Common.Filters;\n" + validator);
        }

        application = workspace.Current.GetProject(application.Id)!;
        if (!hasProjectDirectory)
        {
            var config = application.AnalyzerConfigDocuments.Single();
            application = application.Solution.RemoveAnalyzerConfigDocument(config.Id).GetProject(application.Id)!;
        }

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(application);

        diagnostics.Count(item => item.Id == AggregateFilterId).ShouldBe(expected);
    }

    [Theory(DisplayName = "Similarly named filters in a different namespace or with generic parameters do not satisfy the aggregate")]
    [InlineData("Example.Application.People.Filters", "PeopleFilter")]
    [InlineData("Example.Application.People.Common.Filters", "PeopleFilter<T>")]
    public async Task Analyze_RequiresTheExactNonGenericFilter(string names, string type)
    {
        using var workspace = new ApplicationWorkspace();
        var domain = AddFilterDomain(workspace);
        var application = workspace.AddProject("Example.Application");
        workspace.AddReference(application, domain);
        var document = workspace.AddDocument(application, FilterPath, $$"""
            using PANiXiDA.Core.Application.Querying.Filtering;
            namespace {{names}};
            public sealed record {{type}} : IFilter;
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        diagnostics.Single(item => item.Id == AggregateFilterId).GetMessage().ShouldContain("missing");
    }

    [Fact(DisplayName = "Only declarations in the sibling Domain assembly supply aggregates")]
    public async Task Analyze_DoesNotRequireAnApplicationDomainReference()
    {
        using var workspace = new ApplicationWorkspace();
        var domain = AddFilterDomain(workspace, "Other.Domain");
        var application = workspace.AddProject("Example.Application");
        workspace.AddReference(application, domain);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(workspace.Current.GetProject(application.Id)!);

        diagnostics.ShouldBeEmpty();
    }

    private static Project AddFilterDomain(ApplicationWorkspace workspace, string assembly = "Example.Domain")
    {
        var domain = workspace.AddProject(assembly);
        workspace.AddDocument(domain, "Person.cs", """
            using System.Collections.Generic;
            using PANiXiDA.Core.Domain.AggregateRoots;
            using PANiXiDA.Core.Domain.DomainEvents;

            namespace Example.Domain;

            public abstract class Aggregate : IAggregateRoot
            {
                public IReadOnlyCollection<DomainEvent> GetDomainEvents() => [];
                public void ClearDomainEvents() { }
            }

            public sealed class Person : Aggregate;
            public sealed class NonAggregate;
            """);
        return domain;
    }
}
