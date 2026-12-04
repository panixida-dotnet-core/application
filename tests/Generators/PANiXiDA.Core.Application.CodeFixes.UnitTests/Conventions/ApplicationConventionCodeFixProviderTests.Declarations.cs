using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeFixes;
using PANiXiDA.Core.Application.CodeFixes.UnitTests.Workspace;

namespace PANiXiDA.Core.Application.CodeFixes.UnitTests;

public sealed partial class ApplicationConventionCodeFixProviderTests
{
    [Fact(DisplayName = "Fix All applies multiple compatible changes to the same declaration")]
    public async Task FixAll_WhenReadModelNeedsSealingAndAMarker_AppliesBothChanges()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var safe = workspace.AddDocument(project, "Items/Common/ReadModels/ItemReadModel.cs", """
            namespace Example.Application.Items.Common.ReadModels;
            public record ItemReadModel;
            """);
        var manual = workspace.AddDocument(project, "LegacyReadModel.cs", "public class LegacyReadModel;");
        safe = workspace.Current.GetDocument(safe.Id)!;
        var provider = new ApplicationConventionCodeFixProvider();
        var context = new FixAllContext(safe, provider, FixAllScope.Solution, null, provider.FixableDiagnosticIds,
            new ApplicationWorkspace.SolutionDiagnostics(), ApplicationWorkspace.CancellationToken);

        var action = await provider.GetFixAllProvider().GetFixAsync(context);
        action.ShouldNotBeNull();
        var solution = await ApplicationWorkspace.ApplyAsync(action);

        (await ApplicationWorkspace.TextAsync(solution, safe)).ShouldContain("public sealed record ItemReadModel :");
        (await ApplicationWorkspace.TextAsync(solution, safe)).ShouldContain(".IReadModel");
        (await ApplicationWorkspace.TextAsync(solution, manual)).ShouldBe("public class LegacyReadModel;");
        (await ApplicationWorkspace.DiagnosticsAsync(solution.GetProject(project.Id)!))
            .ShouldAllBe(item => item.Location.SourceTree!.FilePath == manual.FilePath);
    }

    [Theory(DisplayName = "Sealing inserts the modifier before partial and avoids declarations split across files")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Fix_WhenRecordHasPartialDeclarations_RespectsDeclarationBoundaries(bool hasSecondDeclaration)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "ItemFilter.cs", "public partial record ItemFilter;");
        if (hasSecondDeclaration)
        {
            workspace.AddDocument(project, "ItemFilter.Extra.cs", "public partial record ItemFilter { public int Value { get; init; } }");
        }
        document = workspace.Current.GetDocument(document.Id)!;
        var diagnostic = (await ApplicationWorkspace.DiagnosticsAsync(document.Project)).ShouldHaveSingleItem();
        var provider = new ApplicationConventionCodeFixProvider();

        var actions = await ApplicationWorkspace.ActionsAsync(document, diagnostic, provider);

        if (hasSecondDeclaration)
        {
            actions.ShouldBeEmpty();
        }
        else
        {
            var updated = await ApplicationWorkspace.ApplyAsync(actions.ShouldHaveSingleItem());
            (await ApplicationWorkspace.TextAsync(updated, document)).ShouldBe("public sealed partial record ItemFilter;");
        }
    }

    [Theory(DisplayName = "Record shape fixes stay manual when sealing would change the type contract")]
    [InlineData("public abstract record ItemFilter;")]
    [InlineData("public record struct ItemFilter;")]
    [InlineData("file record ItemFilter;")]
    [InlineData("public record ItemFilter { public virtual int Version => 1; }")]
    [InlineData("public record ItemFilter { protected int Version => 1; }")]
    public async Task Fix_WhenRecordCannotSafelyBeSealed_LeavesTheDeclarationForManualCorrection(string source)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "ItemFilter.cs", source);
        var diagnostic = (await ApplicationWorkspace.DiagnosticsAsync(document.Project)).ShouldHaveSingleItem();
        var provider = new ApplicationConventionCodeFixProvider();

        var actions = await ApplicationWorkspace.ActionsAsync(document, diagnostic, provider);

        diagnostic.Id.ShouldBe("PAPPLICATION005");
        actions.ShouldBeEmpty();
    }

    [Theory(DisplayName = "A validator can be made public when every containing type is already public")]
    [InlineData("public", true)]
    [InlineData("internal", false)]
    public async Task Fix_WhenAValidatorIsNested_PublishesItOnlyInAPublicContainer(string containerVisibility, bool offersFix)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Container.cs", $$"""
            using FluentValidation;
            {{containerVisibility}} class Container
            {
                private sealed class ItemValidator : AbstractValidator<string>;
            }
            """);
        var diagnostic = (await ApplicationWorkspace.DiagnosticsAsync(document.Project)).ShouldHaveSingleItem();
        var provider = new ApplicationConventionCodeFixProvider();

        var actions = await ApplicationWorkspace.ActionsAsync(document, diagnostic, provider);

        diagnostic.Id.ShouldBe("PAPPLICATION001");
        if (offersFix)
        {
            var solution = await ApplicationWorkspace.ApplyAsync(actions.ShouldHaveSingleItem());
            (await ApplicationWorkspace.TextAsync(solution, document)).ShouldContain("public sealed class ItemValidator");
        }
        else
        {
            actions.ShouldBeEmpty();
        }
    }

    [Fact(DisplayName = "Validator visibility and sealing fixes preserve compilability and inheritance")]
    public async Task Fix_ChangesSafeModifiers_When_ValidatorHasNoAccessibilityOrInheritanceConflicts()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var good = workspace.AddDocument(project, "GoodValidator.cs", """
            using FluentValidation;
            namespace Example.Application;
            internal class GoodValidator : AbstractValidator<string>;
            """);
        var bad = workspace.AddDocument(project, "BadValidator.cs", """
            using FluentValidation;
            namespace Example.Application;
            internal class BadValidator : AbstractValidator<string>;
            internal sealed class DerivedValidator : BadValidator;
            internal static class Container
            {
                public sealed class HiddenValidator : AbstractValidator<string>;
            }
            """);
        good = workspace.Current.GetDocument(good.Id)!;
        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(good.Project);
        var provider = new ApplicationConventionCodeFixProvider();
        var visibility = diagnostics.Single(diagnostic => diagnostic.Id == "PAPPLICATION001" && diagnostic.Location.SourceTree!.FilePath == good.FilePath);
        var makePublic = (await ApplicationWorkspace.ActionsAsync(good, visibility, provider)).ShouldHaveSingleItem();
        var solution = await ApplicationWorkspace.ApplyAsync(makePublic);

        var publicDocument = solution.GetDocument(good.Id)!;
        var sealing = (await ApplicationWorkspace.DiagnosticsAsync(publicDocument.Project))
            .Single(diagnostic => diagnostic.Id == "PAPPLICATION018" && diagnostic.Location.SourceTree!.FilePath == good.FilePath);
        var seal = (await ApplicationWorkspace.ActionsAsync(publicDocument, sealing, provider)).ShouldHaveSingleItem();
        var fixedSolution = await ApplicationWorkspace.ApplyAsync(seal);

        (await ApplicationWorkspace.TextAsync(fixedSolution, good)).ShouldContain("public sealed class GoodValidator");
        foreach (var diagnostic in diagnostics.Where(diagnostic => diagnostic.Location.SourceTree!.FilePath == bad.FilePath
            && (diagnostic.Id == "PAPPLICATION018" || diagnostic.GetMessage().Contains("HiddenValidator", StringComparison.Ordinal))))
        {
            (await ApplicationWorkspace.ActionsAsync(workspace.Current.GetDocument(bad.Id)!, diagnostic, provider)).ShouldBeEmpty();
        }
    }

    [Fact(DisplayName = "Record sealing is offered only when the record has no derived types")]
    public async Task Fix_SealsLeafRecords_When_TheirDeclarationIsOtherwiseValid()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var good = workspace.AddDocument(project, "SimpleFilter.cs", "public record SimpleFilter(string Name);");
        var bad = workspace.AddDocument(project, "BaseFilter.cs", """
            public record BaseFilter;
            public sealed record DerivedFilter : BaseFilter;
            """);
        good = workspace.Current.GetDocument(good.Id)!;
        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(good.Project);
        var provider = new ApplicationConventionCodeFixProvider();

        var action = (await ApplicationWorkspace.ActionsAsync(good,
            diagnostics.Single(diagnostic => diagnostic.Location.SourceTree!.FilePath == good.FilePath), provider)).ShouldHaveSingleItem();
        var updated = await ApplicationWorkspace.ApplyAsync(action);

        (await ApplicationWorkspace.TextAsync(updated, good)).ShouldContain("sealed record SimpleFilter");
        (await ApplicationWorkspace.ActionsAsync(bad,
            diagnostics.Single(diagnostic => diagnostic.Location.SourceTree!.FilePath == bad.FilePath), provider)).ShouldBeEmpty();
    }
}
