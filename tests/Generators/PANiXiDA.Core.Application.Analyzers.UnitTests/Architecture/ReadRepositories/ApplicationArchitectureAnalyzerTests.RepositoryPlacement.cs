using PANiXiDA.Core.Application.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Architecture;

public sealed partial class ApplicationArchitectureAnalyzerTests
{
    [Theory(DisplayName = "Child read repository naming follows the owning aggregate collection")]
    [InlineData("Products", "IProductVariantsReadRepository", false)]
    [InlineData("Products", "IProductAlternateVariantsReadRepository", false)]
    [InlineData("OtherProducts", "IProductVariantsReadRepository", true)]
    [InlineData("Products", "IProductLabelsReadRepository", true)]
    [InlineData("Products", "IProductParentProductsReadRepository", true)]
    [InlineData("Products", "IProductStaticVariantsReadRepository", true)]
    [InlineData("Products", "IProductHiddenVariantsReadRepository", true)]
    [InlineData("Products", "IProductAbstractVariantsReadRepository", true)]
    [InlineData("Products", "IProductCatalogVariantsReadRepository", true)]
    [InlineData("Products", "IProductMisplacedVariantsReadRepository", true)]
    [InlineData("Products", "IProductGlobalVariantsReadRepository", true)]
    [InlineData("Catalogs", "ICatalogVariantsReadRepository", false)]
    public async Task Analyze_WhenRepositoryReadsChildren_ChecksTheOwningCollection(
        string feature, string repository, bool reportDiagnostic)
    {
        using var workspace = new ApplicationWorkspace();
        var domain = workspace.AddProject("Example.Domain");
        workspace.AddDocument(domain, "Product.cs", """
            using System.Collections.Generic;
            using PANiXiDA.Core.Domain.AggregateRoots;
            using PANiXiDA.Core.Domain.Entities;
            using PANiXiDA.Core.Domain.Identifiers;
            using Example.Domain.Catalogs.Entities.CatalogVariants;
            using Example.Domain.Products;
            using Example.Domain.Products.Entities.Variants;

            namespace Example.Domain.Products
            {
                public readonly record struct Id(System.Guid Value) : IStronglyTypedId;
                public sealed class Product() : AggregateRoot<Id>(default)
                {
                    public IReadOnlyCollection<Variant> Variants => [];
                    public Variant[] AlternateVariants => [];
                    public IReadOnlyCollection<string> Labels => [];
                    public IReadOnlyCollection<Product> ParentProducts => [];
                    public static IReadOnlyCollection<Variant> StaticVariants => [];
                    public IReadOnlyCollection<AbstractVariant> AbstractVariants => [];
                    public IReadOnlyCollection<IEntity> UnknownVariants => [];
                    public IReadOnlyCollection<Variant> this[int index] => [];
                    public IReadOnlyCollection<Variant> WriteOnlyVariants { set { } }
                    public IReadOnlyCollection<CatalogVariant> CatalogVariants => [];
                    public IReadOnlyCollection<MisplacedVariant> MisplacedVariants => [];
                    public IReadOnlyCollection<GlobalVariant> GlobalVariants => [];
                    private IReadOnlyCollection<Variant> HiddenVariants => [];
                }

                public sealed class MisplacedVariant() : Entity<Id>(default);
            }

            namespace Example.Domain.Products.Entities.Variants
            {
                public sealed class Variant() : Entity<Id>(default);
                public abstract class AbstractVariant() : Entity<Id>(default);
            }

            namespace Example.Domain.Catalogs
            {
                public sealed class Catalog() : AggregateRoot<Id>(default)
                {
                    public IReadOnlyCollection<CatalogVariant> Variants => [];
                }
            }

            namespace Example.Domain.Catalogs.Entities.CatalogVariants
            {
                public sealed class CatalogVariant() : Entity<Id>(default);
            }

            public sealed class GlobalVariant() : Entity<Id>(default);
            """);
        var project = workspace.AddProject("Example.Application");
        workspace.AddReference(project, domain);
        var document = workspace.AddDocument(project, $"{feature}/Abstractions/{repository}.cs", $$"""
            using PANiXiDA.Core.Application.Persistence;
            namespace Example.Application.{{feature}}.Abstractions;
            public interface {{repository}} : IReadRepository<System.Guid>;
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        diagnostics.Any(item => item.Id == "PAPPLICATION014").ShouldBe(reportDiagnostic);
    }

    [Fact(DisplayName = "Repository naming suggests the intended name and Abstractions namespace together")]
    public async Task Analyze_WhenTheFileIdentifiesAUniqueAggregate_OffersNameAndNamespace()
    {
        using var workspace = new ApplicationWorkspace();
        var domain = workspace.AddProject("Example.Domain");
        workspace.AddDocument(domain, "Person.cs", """
            using System.Collections.Generic;
            using PANiXiDA.Core.Domain.AggregateRoots;
            using PANiXiDA.Core.Domain.DomainEvents;
            public sealed class Person : IAggregateRoot
            {
                public IReadOnlyCollection<DomainEvent> GetDomainEvents() => [];
                public void ClearDomainEvents() { }
            }
            """);
        var project = workspace.AddProject("Example.Application");
        workspace.AddReference(project, domain);
        var repository = workspace.AddDocument(project, "People/Abstractions/IPeopleReadRepository.cs", """
            using PANiXiDA.Core.Application.Persistence;
            namespace Example.Application.Legacy;
            public interface IPersonReadRepository : IReadRepository<System.Guid>;
            """);
        workspace.AddDocument(project, "People/Abstractions/IExistingReadRepository.cs", """
            using PANiXiDA.Core.Application.Persistence;
            namespace Example.Application.Legacy;
            public interface IExistingReadRepository : IReadRepository<System.Guid>;
            """);

        workspace.AddDocument(project, "Export/People/Abstractions/IPeopleReadRepository.cs", """
            using PANiXiDA.Core.Application.Persistence;
            namespace Example.Application.Previous;
            public interface ILegacyPersonReadRepository : IReadRepository<System.Guid>;
            """);
        workspace.AddDocument(project, "Export/People/Abstractions/ILegacyReadRepository.cs", """
            using PANiXiDA.Core.Application.Persistence;
            namespace Example.Application.Previous;
            public interface ILegacyReadRepository : IReadRepository<System.Guid>;
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(workspace.Current.GetProject(project.Id)!);

        var naming = diagnostics.Single(item => item.Id == "PAPPLICATION014" && item.Location.SourceTree!.FilePath == repository.FilePath);
        naming.Properties["ExpectedName"].ShouldBe("IPeopleReadRepository");
        naming.Properties["ExpectedNamespace"].ShouldBe("Example.Application.People.Abstractions");
        diagnostics.ShouldContain(item => item.Id == "PAPPLICATION013"
            && item.Properties["ExpectedNamespace"] == "Example.Application.People.Abstractions");
    }

    [Fact(DisplayName = "Repository location diagnostics respect the file name in the correct namespace")]
    public async Task Analyze_WhenRepositoryHasWrongFileName_ReportsItsLocation()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var repository = workspace.AddDocument(project, "Items/Abstractions/Unexpected.cs", """
            using PANiXiDA.Core.Application.Persistence;
            namespace Example.Application.Items.Abstractions;
            public interface IItemsReadRepository : IReadRepository<System.Guid>;
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(repository.Project);

        diagnostics.ShouldContain(diagnostic => diagnostic.Id == "PAPPLICATION013" && diagnostic.Properties["ExpectedNamespace"] == null);
    }

    [Fact(DisplayName = "Repository naming reports that the matching Domain assembly contains no aggregates")]
    public async Task Analyze_WhenARepositoryHasNoMatchingAggregate_LeavesItsNameForManualReview()
    {
        using var workspace = new ApplicationWorkspace();
        var domain = workspace.AddProject("Example.Domain");
        workspace.AddDocument(domain, "Person.cs", "namespace Example.Domain; public readonly record struct Person;");
        var project = workspace.AddProject("Example.Application");
        workspace.AddReference(project, domain);
        var document = workspace.AddDocument(project, "People/Abstractions/IPeopleReadRepository.cs", """
            using PANiXiDA.Core.Application.Persistence;
            namespace Example.Application.People.Abstractions;
            public interface IPeopleReadRepository : IReadRepository<System.Guid>;
            """);

        var diagnostic = (await ApplicationWorkspace.DiagnosticsAsync(document.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PAPPLICATION014");
        diagnostic.GetMessage().ShouldContain("has no aggregates");
        diagnostic.Properties["ExpectedName"].ShouldBeNull();
        diagnostic.Properties["ExpectedNamespace"].ShouldBeNull();
    }

    [Theory(DisplayName = "Repository location diagnostics offer a namespace when the path supplies an unambiguous target")]
    [InlineData("People/Abstractions/IPeopleReadRepository.cs", "Example.Application.People.Abstractions")]
    [InlineData("People/Abstractions/IOtherReadRepository.cs", null)]
    public async Task Analyze_WhenRepositoryIsMisplaced_UsesItsFileToDecideWhetherToOfferAMove(string path, string? expected)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, path, """
            using PANiXiDA.Core.Application.Persistence;
            namespace Example.Application.People;
            public interface IPeopleReadRepository : IReadRepository<System.Guid>;
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        diagnostics.Single(item => item.Id == "PAPPLICATION013").Properties["ExpectedNamespace"].ShouldBe(expected);
    }

    [Theory(DisplayName = "A correctly named repository in the wrong folder reports its placement")]
    [InlineData("Items/Abstractions/IPeopleReadRepository.cs", true)]
    [InlineData("People/IPeopleReadRepository.cs", false)]
    public async Task Analyze_WhenValidRepositoryNameIsInAnotherFolder_ReportsTheLocationMismatch(string path, bool reportName)
    {
        using var workspace = new ApplicationWorkspace();
        var domain = workspace.AddProject("Example.Domain");
        workspace.AddDocument(domain, "Aggregates.cs", """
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
            public sealed class Item : Aggregate;
            """);
        var project = workspace.AddProject("Example.Application");
        workspace.AddReference(project, domain);
        var document = workspace.AddDocument(project, path, """
            using PANiXiDA.Core.Application.Persistence;
            namespace Example.Application.People.Abstractions;
            public interface IPeopleReadRepository : IReadRepository<System.Guid>;
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        diagnostics.ShouldContain(item => item.Id == "PAPPLICATION013");
        if (reportName)
        {
            var naming = diagnostics.Single(item => item.Id == "PAPPLICATION014");
            naming.GetMessage().ShouldContain("IItemsReadRepository, IPeopleReadRepository");
            naming.Properties["ExpectedName"].ShouldBeNull();
        }
        else
        {
            diagnostics.ShouldNotContain(item => item.Id == "PAPPLICATION014");
        }
    }

    [Fact(DisplayName = "Repository diagnostics require Abstractions even when the name matches the aggregate")]
    public async Task Analyze_WhenAnAggregateRepositoryIsOutsideAbstractions_ReportsItsLocationAndName()
    {
        using var workspace = new ApplicationWorkspace();
        var domain = workspace.AddProject("Example.Domain");
        workspace.AddDocument(domain, "Person.cs", """
            using System.Collections.Generic;
            using PANiXiDA.Core.Domain.AggregateRoots;
            using PANiXiDA.Core.Domain.DomainEvents;
            namespace Example.Domain;
            public sealed class Person : IAggregateRoot
            {
                public IReadOnlyCollection<DomainEvent> GetDomainEvents() => [];
                public void ClearDomainEvents() { }
            }
            """);
        var project = workspace.AddProject("Example.Application");
        workspace.AddReference(project, domain);
        var document = workspace.AddDocument(project, "People/IPeopleReadRepository.cs", """
            using PANiXiDA.Core.Application.Persistence;
            namespace Example.Application.People;
            public interface IPeopleReadRepository : IReadRepository<System.Guid>;
            """);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        var placement = diagnostics.Where(diagnostic => diagnostic.Id != AggregateFilterId).ToArray();
        placement.Select(diagnostic => diagnostic.Id).Order().ShouldBe(["PAPPLICATION013", "PAPPLICATION014"]);
        placement.ShouldAllBe(diagnostic => diagnostic.Properties["ExpectedNamespace"] == null);
    }

    [Fact(DisplayName = "Injected concrete repositories keep their type name and interfaces can omit a conventional prefix")]
    public async Task Analyze_PreservesInitialLetter_When_RepositoryTypeHasNoInterfacePrefix()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        workspace.AddDocument(project, "Items/Abstractions/ItemsRepository.cs", """
            using PANiXiDA.Core.Application.Persistence;
            namespace Example.Application.Items.Abstractions;
            public interface ItemsRepository : IReadRepository<System.Guid>;
            """);
        var document = workspace.AddDocument(project, "Consumer.cs", """
            using System;
            using System.Threading;
            using System.Threading.Tasks;
            using PANiXiDA.Core.Application.Persistence;
            using Example.Application.Items.Abstractions;
            namespace Example.Application;
            public sealed class OrdersReadRepository : IReadRepository<Guid>
            {
                public Task<bool> ExistsByIdAsync(Guid id, CancellationToken token) => Task.FromResult(false);
                public Task<bool> AnyAsync(CancellationToken token) => Task.FromResult(false);
            }
            public sealed class Correct(OrdersReadRepository ordersReadRepository, ItemsRepository itemsRepository)
            {
                public object Orders { get; } = ordersReadRepository;
                public object Items { get; } = itemsRepository;
            }
            public sealed class Incorrect(OrdersReadRepository repo)
            {
                public object Orders { get; } = repo;
            }
            """);

        var diagnostic = (await ApplicationWorkspace.DiagnosticsAsync(document.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe("PAPPLICATION015");
        diagnostic.GetMessage().ShouldContain("'ordersReadRepository'");
    }
}
