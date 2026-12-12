using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Application.Analyzers.Architecture;
using PANiXiDA.Core.Application.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Architecture;

public sealed partial class ApplicationArchitectureAnalyzerTests
{
    private const string WriteRepositoryParameterId = "PAPPLICATION027";

    private const string WriteRepositoryContracts = """
        using System;
        using System.Collections.Generic;
        using System.Threading;
        using System.Threading.Tasks;
        using PANiXiDA.Core.Domain.Abstractions;
        using PANiXiDA.Core.Domain.AggregateRoots;
        using PANiXiDA.Core.Domain.DomainEvents;
        using PANiXiDA.Core.Domain.Identifiers;

        namespace Example.Contracts;
        public readonly record struct ItemId(Guid Value) : IStronglyTypedId;
        public sealed class Item : IAggregateRoot
        {
            public IReadOnlyCollection<DomainEvent> GetDomainEvents() => [];
            public void ClearDomainEvents() { }
        }
        public interface IBaseRepository<T> : IRepository<ItemId, Item>;
        public interface IItemsRepository<T> : IBaseRepository<T>;
        public interface I : IBaseRepository<int>;
        public record ConcreteRepository : IItemsRepository<int>
        {
            public Task<Item?> GetByIdAsync(ItemId id, CancellationToken cancellationToken) => Task.FromResult<Item?>(null);
            public void Add(Item item) { }
            public void Update(Item item) { }
            public void Delete(Item item) { }
        }
        public sealed record ItemRepository : ConcreteRepository, PANiXiDA.Core.Application.Persistence.IReadRepository<Guid>
        {
            public Task<bool> ExistsByIdAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult(false);
            public Task<bool> AnyAsync(CancellationToken cancellationToken) => Task.FromResult(false);
        }
        """;

    [Fact(DisplayName = "Write repository names come from the actual parameter types on every instance constructor")]
    public async Task Analyze_WriteRepositoryParameters_UsesActualTypesThroughInheritanceAndAliases()
    {
        using var workspace = new ApplicationWorkspace();
        var application = AddWriteRepositoryConsumerProject(workspace, "Example.Application");
        var consumer = workspace.AddDocument(application, "Consumer.cs", """
            using Example.Contracts;
            using PANiXiDA.Core.Domain.Abstractions;
            using Items = Example.Contracts.IItemsRepository<int>;
            namespace Example.Application;
            internal sealed class Primary(Items injected);
            internal sealed record LocalRepository : ConcreteRepository;
            internal sealed class Consumer
            {
                private Consumer(IItemsRepository<long> hidden) { }
                internal Consumer(IRepository<ItemId, Item> direct, int count) { }
                public Consumer(ConcreteRepository implementation, long count) { }
                private Consumer(I i) { }
                private Consumer(IItemsRepository<string> itemsRepository) { }
            }
            internal sealed class Generic<T>(T dependency) where T : IBaseRepository<int>;
            internal sealed class Indirect<TContract, TRepository>(TRepository chained)
                where TContract : IBaseRepository<int>
                where TRepository : TContract;
            internal sealed class Unrelated<T, TFirst, TSecond, TRoot>(T ignored)
                where T : TFirst, TSecond
                where TFirst : TRoot
                where TSecond : TRoot;
            """);

        var compilation = await consumer.Project.GetCompilationAsync(ApplicationWorkspace.CancellationToken);
        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(consumer.Project);

        compilation!.GetDiagnostics(ApplicationWorkspace.CancellationToken).ShouldNotContain(item => item.Severity == DiagnosticSeverity.Error);
        diagnostics.ShouldAllBe(item => item.Id == WriteRepositoryParameterId && item.Severity == DiagnosticSeverity.Warning);
        diagnostics.Select(item => item.GetMessage().Split('\'')[1]).Order().ShouldBe(
            ["chained", "dependency", "direct", "hidden", "implementation", "injected", "original"]);
        diagnostics.ShouldContain(item => item.GetMessage().Contains("'injected'", StringComparison.Ordinal)
            && item.GetMessage().EndsWith("'itemsRepository'", StringComparison.Ordinal));
        diagnostics.ShouldContain(item => item.GetMessage().Contains("'direct'", StringComparison.Ordinal)
            && item.GetMessage().EndsWith("'repository'", StringComparison.Ordinal));
        diagnostics.ShouldContain(item => item.GetMessage().Contains("'implementation'", StringComparison.Ordinal)
            && item.GetMessage().EndsWith("'concreteRepository'", StringComparison.Ordinal));
        diagnostics.ShouldContain(item => item.GetMessage().Contains("'dependency'", StringComparison.Ordinal)
            && item.GetMessage().EndsWith("'t'", StringComparison.Ordinal));
        diagnostics.ShouldContain(item => item.GetMessage().Contains("'chained'", StringComparison.Ordinal)
            && item.GetMessage().EndsWith("'tRepository'", StringComparison.Ordinal));
        diagnostics.ShouldContain(item => item.GetMessage().Contains("'original'", StringComparison.Ordinal)
            && item.GetMessage().EndsWith("'localRepository'", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "Concrete repository names keep their initial letter for both repository contracts")]
    public async Task Analyze_WriteRepositoryParameters_AgreesWithReadRepositoryNamingOnConcreteTypes()
    {
        using var workspace = new ApplicationWorkspace();
        var project = AddWriteRepositoryConsumerProject(workspace, "Example.Application");
        var document = workspace.AddDocument(project, "Consumer.cs", """
            using Example.Contracts;
            namespace Example.Application;
            public sealed class Consumer(ItemRepository itemRepository);
            public sealed class InvalidConsumer(ItemRepository dependency);
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        diagnostics.Select(item => item.Id).Order().ShouldBe(["PAPPLICATION015", WriteRepositoryParameterId]);
        diagnostics.ShouldAllBe(item => item.GetMessage().Contains("parameter 'dependency'", StringComparison.Ordinal)
            && item.GetMessage().EndsWith("must be named 'itemRepository'", StringComparison.Ordinal));
    }

    [Theory(DisplayName = "Write repository naming applies only to value parameters on concrete Application classes")]
    [InlineData("Example.Application", true)]
    [InlineData("Example.Infrastructure", false)]
    [InlineData("Example.Application.Tests", false)]
    public async Task Analyze_WriteRepositoryParameters_UsesOnlyTheApplicationClassAndContractScope(string assembly, bool analyzes)
    {
        using var workspace = new ApplicationWorkspace();
        var project = AddWriteRepositoryConsumerProject(workspace, assembly);
        var consumer = workspace.AddDocument(project, "Consumer.cs", """
            using System;
            using Example.Contracts;
            using PANiXiDA.Core.Application.Persistence;
            namespace Example.Scope;
            public interface IRepository<T, TItem>;
            public abstract class AbstractConsumer(IItemsRepository<int> ignored);
            public readonly struct ValueConsumer(IItemsRepository<int> ignored);
            public sealed class OtherConsumer(IRepository<ItemId, Item> ignored, IReadRepository<Guid> readRepository);
            public sealed class EmptyConsumer;
            public sealed class Consumer
            {
                private Consumer(ref IItemsRepository<int> byRef, in IItemsRepository<int> byReadOnlyRef,
                    out IItemsRepository<int> writeOnlyRef) { writeOnlyRef = byRef; }
                public Consumer(IItemsRepository<int> wrong) { }
            }
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(consumer.Project);

        diagnostics.Select(item => item.Id).ShouldBe(analyzes ? [WriteRepositoryParameterId] : []);
        if (analyzes)
        {
            var diagnostic = diagnostics.ShouldHaveSingleItem();
            var text = await consumer.GetTextAsync(ApplicationWorkspace.CancellationToken);
            text.ToString(diagnostic.Location.SourceSpan).ShouldBe("wrong");
        }
    }

    [Fact(DisplayName = "Source generator constructors are checked in generated-only and mixed partial classes")]
    public async Task Analyze_WriteRepositoryParameters_ReportsFromSourceGeneratorAndManualPartial()
    {
        using var workspace = new ApplicationWorkspace();
        var project = AddWriteRepositoryConsumerProject(workspace, "Example.Application");
        var manual = workspace.AddDocument(project, "MixedConsumer.cs", """
            using Example.Contracts;
            namespace Example.Application;
            public sealed partial class MixedConsumer
            {
                internal MixedConsumer(IItemsRepository<long> manualDependency) { }
            }
            """);
        var compilation = await manual.Project.GetCompilationAsync(ApplicationWorkspace.CancellationToken);
        var driver = CSharpGeneratorDriver.Create([new WriteRepositoryConsumerGenerator().AsSourceGenerator()],
            parseOptions: (CSharpParseOptions)manual.Project.ParseOptions!);
        driver.RunGeneratorsAndUpdateCompilation(compilation!, out var generated, out var generatorDiagnostics,
            ApplicationWorkspace.CancellationToken);

        var diagnostics = await generated.WithAnalyzers([new ApplicationArchitectureAnalyzer()], manual.Project.AnalyzerOptions)
            .GetAnalyzerDiagnosticsAsync(ApplicationWorkspace.CancellationToken);

        generatorDiagnostics.ShouldBeEmpty();
        generated.GetDiagnostics(ApplicationWorkspace.CancellationToken).ShouldNotContain(item => item.Severity == DiagnosticSeverity.Error);
        diagnostics.ShouldAllBe(item => item.Id == WriteRepositoryParameterId);
        diagnostics.Select(item => (Path.GetFileName(item.Location.SourceTree!.FilePath),
                item.Location.SourceTree.GetText(ApplicationWorkspace.CancellationToken).ToString(item.Location.SourceSpan)))
            .OrderBy(item => item.Item2, StringComparer.Ordinal)
            .ShouldBe([("RepositoryConsumers.g.cs", "generatedDependency"), ("MixedConsumer.cs", "manualDependency"),
                ("RepositoryConsumers.g.cs", "partialDependency")]);
    }

    private static Project AddWriteRepositoryConsumerProject(ApplicationWorkspace workspace, string name)
    {
        var contracts = workspace.AddProject("Example.Contracts");
        workspace.AddDocument(contracts, "WriteRepositories.cs", WriteRepositoryContracts);
        var consumer = workspace.AddProject(name);
        workspace.AddReference(consumer, contracts);
        return workspace.Current.GetProject(consumer.Id)!;
    }

    private sealed class WriteRepositoryConsumerGenerator : IIncrementalGenerator
    {
        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            context.RegisterPostInitializationOutput(output => output.AddSource("RepositoryConsumers.g.cs", """
                using Example.Contracts;
                namespace Example.Application;
                public sealed class GeneratedConsumer(IItemsRepository<int> generatedDependency);
                public sealed partial class MixedConsumer
                {
                    private MixedConsumer(IItemsRepository<int> partialDependency) { }
                }
                """));
        }
    }
}
