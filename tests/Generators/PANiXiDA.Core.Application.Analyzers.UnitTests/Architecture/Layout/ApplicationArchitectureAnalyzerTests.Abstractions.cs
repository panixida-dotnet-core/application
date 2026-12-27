using PANiXiDA.Core.Application.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Architecture;

public sealed partial class ApplicationArchitectureAnalyzerTests
{
    [Theory(DisplayName = "Application Abstractions require allowed declarations, the exact filename and the matching namespace")]
    [InlineData("Items/Abstractions/Item.cs", "Example.Application.Items.Abstractions", "public interface Item<T>;", false)]
    [InlineData("Items/Abstractions/Item.cs", "Example.Application.Items.Abstractions", "public abstract class Item;", false)]
    [InlineData("Items/Abstractions/Item.cs", "Example.Application.Items.Abstractions", "public delegate void Item();", false)]
    [InlineData("Items/Abstractions/Item.cs", "Example.Application.Items.Abstractions", "public static class Item;", true)]
    [InlineData("Items/Abstractions/Item.cs", "Example.Application.Items.Abstractions", "public sealed class Item;", true)]
    [InlineData("Items/Abstractions/Item.cs", "Example.Application.Items.Abstractions", "public enum Item { Default }", true)]
    [InlineData("Items/Abstractions/Items.cs", "Example.Application.Items.Abstractions", "public interface Item;", true)]
    [InlineData("Items/Abstractions/Item.cs", "Example.Application.Items", "public interface Item;", true)]
    [InlineData("Items/Contracts/Item.cs", "Example.Application.Items.Abstractions", "public interface Item;", true)]
    [InlineData("Items/Contracts/Item.cs", "Foreign.Items.Abstractions", "public interface Item;", true)]
    [InlineData("Items/Contracts/Item.cs", "Example.Application.Items.Contracts", "public static class Item;", false)]
    [InlineData("Items/abstractions/Item.cs", "Example.Application.Items.abstractions", "public interface Item;", true)]
    [InlineData("obj/Abstractions/Item.cs", "Example.Application.Abstractions", "public sealed class Item;", true)]
    [InlineData("Bin/Abstractions/Item.cs", "Example.Application.Abstractions", "public sealed class Item;", true)]
    [InlineData("Items/Abstractions/Item.g.cs", "Example.Application.Abstractions", "public sealed class Item;", true)]
    [InlineData("Items/Contracts/Item.g.cs", "Example.Application.Items.Abstractions", "public interface Item;", false)]
    [InlineData("Items/Abstractions/Item.cs", "Example.Application.Items.Abstractions", "", true)]
    public async Task Analyze_EnforcesAbstractionsInBothDirections_When_FilesAreCompiled(string path, string ns, string declaration, bool invalid)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, path, $"namespace {ns};\n{declaration}");

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(invalid ? ["PAPPLICATION012"] : Array.Empty<string>());
    }

    [Fact(DisplayName = "Abstractions check every authored partial declaration and every additional type in the file")]
    public async Task Analyze_ReportsEachIncompatibleDeclaration_When_AnAbstractionSpansFiles()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        workspace.AddDocument(project, "Items/Abstractions/Item.cs", """
            namespace Example.Application.Items.Abstractions;
            public partial interface Item;
            public interface Extra;
            """);
        workspace.AddDocument(project, "Items/Abstractions/Item.g.cs", """
            namespace Example.Application.Items.Abstractions;
            public partial interface Item;
            """);
        var document = workspace.AddDocument(project, "Items/Profiles/Item.cs", """
            namespace Example.Application.Items.Abstractions;
            public partial interface Item;
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        diagnostics.Length.ShouldBe(2);
        diagnostics.ShouldAllBe(diagnostic => diagnostic.Id == "PAPPLICATION012");
        diagnostics.ShouldContain(diagnostic => diagnostic.GetMessage().Contains("Extra", StringComparison.Ordinal));
        diagnostics.ShouldContain(diagnostic => diagnostic.GetMessage().Contains("Abstractions.Item", StringComparison.Ordinal));
        diagnostics.ShouldNotContain(diagnostic => diagnostic.Location.SourceTree!.FilePath.EndsWith("Item.g.cs", StringComparison.Ordinal));
    }

    [Theory(DisplayName = "A file tagged as generated only checks the kind of declarations in an Abstractions namespace")]
    [InlineData("IItem.cs", "public interface IItem;", false)]
    [InlineData("Other.cs", "public interface IItem;", false)]
    [InlineData("Empty.g.cs", "", false)]
    [InlineData("Other.cs", "public sealed class Item;", true)]
    public async Task Analyze_ChecksAbstractionKinds_When_TheFileIsMarkedGenerated(string file, string declaration, bool invalid)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, $"Items/Abstractions/{file}", $$"""
            // <auto-generated/>
            namespace Example.Application.Items.Abstractions;
            {{declaration}}
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(invalid ? ["PAPPLICATION012"] : Array.Empty<string>());
        diagnostics.ShouldAllBe(diagnostic => diagnostic.Properties.ContainsKey("GeneratedCode"));
    }

    [Theory(DisplayName = "Generated nested types follow the Abstractions convention in an Abstractions namespace")]
    [InlineData("Items/Contracts/Container.cs", "Example.Application.Items.Abstractions", true)]
    [InlineData("Items/Abstractions/Container.cs", "Example.Application.Items", false)]
    public async Task Analyze_ChecksAbstractionKinds_When_TheContainingTypeIsMarkedGenerated(string path, string ns, bool invalid)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, path, $$"""
            namespace {{ns}};
            [System.CodeDom.Compiler.GeneratedCode("Test", "1.0")]
            public abstract class Container
            {
                public sealed class Nested;
            }
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(invalid ? ["PAPPLICATION012"] : Array.Empty<string>());
        diagnostics.ShouldAllBe(diagnostic => diagnostic.GetMessage().Contains("Nested", StringComparison.Ordinal)
            && diagnostic.Properties.ContainsKey("GeneratedCode"));
    }

    [Theory(DisplayName = "A linked abstraction must match the project folder when project directory information is available")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Analyze_ChecksProjectRelativeAbstractionLayout_When_SourceIsLinked(bool hasProjectDirectory)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Items/Abstractions/IItem.cs", """
            namespace Example.Application.Items.Abstractions;
            public interface IItem;
            """);
        var solution = document.Project.Solution.WithDocumentFilePath(document.Id, Path.Combine(Path.GetTempPath(), "Linked", "IItem.cs"));
        if (!hasProjectDirectory)
        {
            solution = solution.RemoveAnalyzerConfigDocument(document.Project.AnalyzerConfigDocuments.Single().Id);
        }

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(solution.GetProject(project.Id)!);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(hasProjectDirectory ? ["PAPPLICATION012"] : Array.Empty<string>());
    }

    [Fact(DisplayName = "An in-memory source tree with no physical filename is safe to analyze")]
    public async Task Analyze_IgnoresUnrelatedInMemorySources_When_FilePathIsEmpty()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Item.cs", "public interface Item;");
        var solution = document.Project.Solution.WithDocumentFilePath(document.Id, string.Empty);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(solution.GetProject(project.Id)!);

        diagnostics.ShouldBeEmpty();
    }
}
