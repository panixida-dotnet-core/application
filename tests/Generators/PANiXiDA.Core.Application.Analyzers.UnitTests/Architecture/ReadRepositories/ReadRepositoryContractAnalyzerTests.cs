using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

using PANiXiDA.Core.Application.Analyzers.Architecture.ReadRepositories;
using PANiXiDA.Core.Application.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Architecture.ReadRepositories;

public sealed class ReadRepositoryContractAnalyzerTests
{
    [Theory(DisplayName = "Read repository interfaces belong to Application assemblies")]
    [InlineData("Example.Application", true)]
    [InlineData("Example.Infrastructure", false)]
    [InlineData("Example.Presentation", false)]
    public async Task Analyze_RequiresApplicationForInheritedReadRepositories(string assembly, bool isApplication)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject(assembly);
        var document = workspace.AddDocument(project, "Contracts.cs", """
            public interface IItems : PANiXiDA.Core.Application.Persistence.IReadRepository<System.Guid>;
            public interface IExtended : IItems;
            public interface IUnrelated;
            public interface IReadRepository<T>;
            public interface ISameName : IReadRepository<System.Guid>;

            public abstract class Implementation : IItems
            {
                public abstract System.Threading.Tasks.Task<bool> ExistsByIdAsync(System.Guid id, System.Threading.CancellationToken token);
                public abstract System.Threading.Tasks.Task<bool> AnyAsync(System.Threading.CancellationToken token);
                public abstract ref System.Guid FindByReference();
            }
            """);

        var analyzer = new ReadRepositoryContractAnalyzer();
        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project, analyzer);

        var location = await document.GetTextAsync(ApplicationWorkspace.CancellationToken);
        diagnostics.Select(item => location.ToString(item.Location.SourceSpan)).Order().ShouldBe(isApplication ? [] : ["IExtended", "IItems"]);
        diagnostics.ShouldAllBe(item => item.Id == "PAPPLICATION023");
        analyzer.SupportedDiagnostics.Select(rule => rule.Id).ShouldBe(["PAPPLICATION023", "PAPPLICATION024"]);
    }

    [Fact(DisplayName = "Read repository checks require the package contract")]
    public async Task Analyze_SkipsCompilationsWithoutTheReadRepositoryContract()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Infrastructure");
        var document = workspace.AddDocument(project, "Contract.cs", "public interface IReadRepository<T>; public interface ILocal : IReadRepository<int>;");
        var withoutPackage = document.Project.WithMetadataReferences(document.Project.MetadataReferences
            .Where(reference => Path.GetFileName(reference.Display) != "PANiXiDA.Core.Application.dll"));

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(withoutPackage, new ReadRepositoryContractAnalyzer());

        diagnostics.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Read repository checks skip a project marked as a test application")]
    public async Task Analyze_SkipsTestingPlatformProjects()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.UnitTests");
        var document = workspace.AddDocument(project, "Repository.cs",
            "public interface IItems : PANiXiDA.Core.Application.Persistence.IReadRepository<System.Guid>;");
        const string configName = "Test.GeneratedMSBuildEditorConfig.editorconfig";
        var configured = document.Project.AddAnalyzerConfigDocument(configName,
            SourceText.From("is_global = true\nbuild_property.IsTestingPlatformApplication = true"),
            filePath: Path.Combine(Path.GetTempPath(), project.Name, configName)).Project;

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(configured, new ReadRepositoryContractAnalyzer());

        diagnostics.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Public instance methods and getters may return only read models by reference")]
    public async Task Analyze_ChecksRefAndRefReadonlyMethodsPropertiesAndIndexers()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Repository.cs", """
            using System;
            using System.Collections.Generic;
            using System.Threading.Tasks;
            using PANiXiDA.Core.Application.Persistence;
            using PANiXiDA.Core.Application.Querying;
            using PANiXiDA.Core.Application.Querying.Cursor;
            using PANiXiDA.Core.Application.Querying.Pagination;
            using PANiXiDA.Core.ResultPattern;

            public record Item : IReadModel;
            public struct Mask : IReadModel;
            public interface IBase
            {
                ref bool InheritedFromUnrelatedInterface();
            }

            public unsafe interface IItems : IReadRepository<Guid>, IBase
            {
                ref Guid Identifier();
                ref readonly Guid Id { get; }
                ref readonly bool this[int index] { get; }
                ref IReadModel Direct();
                ref readonly Result<Item[]> Wrapped { get; }
                ref Task<ValueTask<CursorPaginationResult<Item>>> WrappedCursor();
                ref PaginationResult<Item> Paged();
                ref IEnumerable<Item> Collection();
                ref Mask* Pointer();
                ref T GenericModel<T>() where T : IReadModel;
                ref T GenericDerived<T, TModel>() where T : TModel where TModel : IReadModel;
                ref T Unknown<T>();
                ref Task<Guid> WrongWrapper();
                ref IReadOnlyList<bool> WrongCollection();
                Guid IdentifierByValue();
                Guid Value { get; }
                protected ref Guid ProtectedIdentifier();
                static abstract ref Guid StaticIdentifier();
            }
            """);
        var application = document.Project.WithCompilationOptions(((CSharpCompilationOptions)document.Project.CompilationOptions!).WithAllowUnsafe(true));
        var compilation = (await application.GetCompilationAsync(ApplicationWorkspace.CancellationToken))!;
        compilation.GetDiagnostics(ApplicationWorkspace.CancellationToken).ShouldNotContain(item => item.Severity == DiagnosticSeverity.Error);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(application, new ReadRepositoryContractAnalyzer());

        var source = await document.GetTextAsync(ApplicationWorkspace.CancellationToken);
        diagnostics.Select(item => source.ToString(item.Location.SourceSpan)).Order(StringComparer.Ordinal)
            .ShouldBe(["Id", "Identifier", "Unknown", "WrongCollection", "WrongWrapper", "this"]);
        diagnostics.ShouldAllBe(item => item.Id == "PAPPLICATION024");
    }

    [Fact(DisplayName = "Circular and expanding collections cannot supply a read model")]
    public async Task Analyze_RejectsRecursiveCollectionChains()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Repository.cs", """
            using System;
            using System.Collections.Generic;
            using PANiXiDA.Core.Application.Persistence;

            public class Loop : List<Loop>;
            public class Expanding<T> : List<Expanding<T[]>>;
            public interface IItems : IReadRepository<Guid>
            {
                ref Loop Cycle();
                ref Expanding<int> Recursion();
                ref MissingType Unresolved();
            }
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project, new ReadRepositoryContractAnalyzer());

        diagnostics.Length.ShouldBe(2);
        diagnostics.ShouldAllBe(item => item.Id == "PAPPLICATION024");
        diagnostics.ShouldContain(item => item.GetMessage().Contains("Cycle", StringComparison.Ordinal));
        diagnostics.ShouldContain(item => item.GetMessage().Contains("Recursion", StringComparison.Ordinal));
    }
}
