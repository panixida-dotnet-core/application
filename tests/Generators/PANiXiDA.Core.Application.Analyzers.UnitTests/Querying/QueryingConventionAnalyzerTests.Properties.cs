using System.Collections.Immutable;
using System.Reflection;

using Microsoft.CodeAnalysis;

using PANiXiDA.Core.Application.Messaging.Mediator.Contracts;
using PANiXiDA.Core.Application.Querying.Pagination;
using PANiXiDA.Core.Application.Querying.Sorting;

using PANiXiDA.Core.Application.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Fact(DisplayName = "Public query properties are named and paired by their types")]
    public async Task Analyze_WhenQueriesExposeQueryingProperties_ReportsNamesAndMissingSorting()
    {
        var diagnostics = await AnalyzeAsync(QueryingUsings + """
            internal sealed record Valid(PaginationParameters PaginationParameters, SortingParameters SortingParameters) : IQuery<Result>;

            internal sealed record WrongNames(PaginationParameters Page, SortingParameters Order) : IQuery<Result>;

            internal sealed class HiddenSorting : IQuery<Result>
            {
                public PaginationParameters PaginationParameters { get; private set; } = null!;
                private SortingParameters SortingParameters => null!;
            }

            internal sealed class SortingOnly : IQuery<Result>
            {
                public SortingParameters SortingParameters => null!;
            }

            internal sealed record Unrelated(PaginationParameters Page);
            """);

        diagnostics = diagnostics.Where(diagnostic => diagnostic.Id != QueryPagination).ToImmutableArray();
        diagnostics.Select(diagnostic => diagnostic.Id).Order().ShouldBe([PropertyName, PropertyName, QuerySorting]);
        diagnostics.Count(diagnostic => diagnostic.GetMessage().Contains("WrongNames", StringComparison.Ordinal)).ShouldBe(2);
        diagnostics.Single(diagnostic => diagnostic.Id == QuerySorting).GetMessage().ShouldContain("HiddenSorting");
    }

    [Fact(DisplayName = "Inherited public instance properties participate in query analysis")]
    public async Task Analyze_WhenQueriesInheritProperties_UsesVisibleInstantiatedMembers()
    {
        var diagnostics = await AnalyzeAsync(QueryingUsings + """
            internal abstract class Settings<T>
            {
                public T Page => default!;
                private SortingParameters PrivateOrder => null!;
                public static SortingParameters StaticOrder => null!;
            }

            internal sealed class Inherited : Settings<PaginationParameters>, IQuery<Result>;

            internal sealed class Sorted : Settings<PaginationParameters>, IQuery<Result>
            {
                public SortingParameters SortingParameters => null!;
            }

            internal sealed class OwnStatic : IQuery<Result>
            {
                public PaginationParameters PaginationParameters => null!;
                public static SortingParameters SortingParameters => null!;
            }

            internal sealed class ByReference : IQuery<Result>
            {
                private static PaginationParameters s_page = null!;
                public ref PaginationParameters Page => ref s_page;
            }

            internal interface IParent
            {
                PaginationParameters Page { get; }
            }

            internal interface IDerivedQuery : IParent, IQuery<Result>;

            [CompilerGenerated]
            internal sealed record Generated(PaginationParameters Page) : IQuery<Result>;
            """, "Example.Contracts");

        diagnostics = diagnostics.Where(diagnostic => diagnostic.Id != QueryPagination).ToImmutableArray();
        diagnostics.Select(diagnostic => diagnostic.Id).Order()
            .ShouldBe([PropertyName, PropertyName, PropertyName, QuerySorting, QuerySorting]);
        diagnostics.Count(diagnostic => diagnostic.GetMessage().Contains("Inherited", StringComparison.Ordinal)).ShouldBe(2);
        diagnostics.Count(diagnostic => diagnostic.GetMessage().Contains("Generated", StringComparison.Ordinal)).ShouldBe(2);
        diagnostics.Single(diagnostic => diagnostic.GetMessage().Contains("Sorted", StringComparison.Ordinal)).Id.ShouldBe(PropertyName);
    }

    [Fact(DisplayName = "Query properties follow reflection hiding and override rules")]
    public async Task Analyze_WhenPropertiesAreHiddenOrOverridden_UsesTheirMetadataSignatures()
    {
        string[]? reflectedTypes = null;
        var diagnostics = await AnalyzeAsync(QueryingUsings + """
            internal abstract class Settings
            {
                public virtual PaginationParameters PaginationParameters => null!;
                public SortingParameters SortingParameters => null!;
            }

            internal sealed class HiddenSorting : Settings, IQuery<Result>
            {
                public override PaginationParameters PaginationParameters => null!;
                private new SortingParameters SortingParameters => null!;
            }

            internal sealed class HiddenPage : Settings, IQuery<Result>
            {
                private new PaginationParameters PaginationParameters => null!;
                public new int SortingParameters => 0;
            }

            internal class GenericSettings<T>
            {
                public T SortingParameters => default!;
            }

            internal sealed class GenericHidden<TValue> : GenericSettings<TValue>, IQuery<Result>
            {
                private new TValue SortingParameters => default!;
                public PaginationParameters PaginationParameters => null!;
            }

            internal sealed class DifferentDeclaration : GenericSettings<SortingParameters>, IQuery<Result>
            {
                private new SortingParameters SortingParameters => null!;
                public PaginationParameters PaginationParameters => null!;
            }

            internal sealed class GenericHidesConcrete<TValue> : Settings, IQuery<Result>
            {
                private new TValue SortingParameters => default!;
            }

            internal sealed class DifferentOrdinal<TIgnored, TValue> : GenericSettings<TValue>, IQuery<Result>
            {
                private new TIgnored SortingParameters => default!;
                public PaginationParameters PaginationParameters => null!;
            }

            internal sealed class InheritedStaticSignature : Settings, IQuery<Result>
            {
                public new static SortingParameters SortingParameters => null!;
            }

            internal class IndexBase
            {
                [IndexerName("SortingParameters")]
                public SortingParameters this[int index] => null!;
            }

            internal sealed class SameIndex : IndexBase, IQuery<Result>
            {
                [IndexerName("SortingParameters")]
                private new SortingParameters this[int index] => null!;
                public PaginationParameters PaginationParameters => null!;
            }

            internal sealed class OtherIndex : IndexBase, IQuery<Result>
            {
                [IndexerName("SortingParameters")]
                private SortingParameters this[long index] => null!;
                public PaginationParameters PaginationParameters => null!;
            }

            internal sealed class OrdinaryProperty : IndexBase, IQuery<Result>
            {
                private SortingParameters SortingParameters => null!;
                public PaginationParameters PaginationParameters => null!;
            }

            internal class ByReferenceBase
            {
                protected static SortingParameters s_order = null!;
                public ref SortingParameters SortingParameters => ref s_order;
            }

            internal sealed class ByValueHidesByReference : ByReferenceBase, IQuery<Result>
            {
                public PaginationParameters PaginationParameters => null!;
                public new SortingParameters SortingParameters => null!;
            }
            """, assertCompilation: compilation => reflectedTypes = ReadQueriesWithoutSorting(compilation));

        var diagnosedTypes = diagnostics.Where(diagnostic => diagnostic.Id != QueryPagination).Select(diagnostic =>
        {
            diagnostic.Id.ShouldBe(QuerySorting);
            var span = diagnostic.Location.SourceSpan;
            return diagnostic.Location.SourceTree!.GetText(ApplicationWorkspace.CancellationToken).ToString(span);
        }).Order().ToArray();

        diagnosedTypes.ShouldBe(["DifferentOrdinal", "GenericHidden", "HiddenSorting", "SameIndex"]);
        diagnosedTypes.ShouldBe(reflectedTypes);
    }

    private static string[] ReadQueriesWithoutSorting(Compilation compilation)
    {
        using var stream = new MemoryStream();
        compilation.Emit(stream, cancellationToken: ApplicationWorkspace.CancellationToken).Success.ShouldBeTrue();
        var assembly = Assembly.Load(stream.ToArray());

        var unsorted = assembly.GetTypes()
            .Where(type => type.GetInterfaces().Any(contract => contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(IQuery<>)))
            .Where(type => type.GetProperties().Any(property => property.PropertyType == typeof(PaginationParameters)))
            .Where(type => !type.GetProperties().Any(property => property.PropertyType == typeof(SortingParameters)))
            .Select(type => type.Name.Split('`')[0])
            .Order();

        return [.. unsorted];
    }
}
