namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Each control-flow path reaching the page call must preserve the request")]
    [InlineData("if (flag) sort = SortingParameters.None; else sort = sortingParameters;", 1)]
    [InlineData("if (flag) sort = sortingParameters; else sort = SortingParameters.None;", 1)]
    [InlineData("if (flag) { sort = SortingParameters.None; return null!; }", 0)]
    [InlineData("while (flag) { sort = SortingParameters.None; flag = false; }", 1)]
    [InlineData("if (flag) sort = sort.WithDefault(SortingParameters.None);", 0)]
    [InlineData("sort = flag ? sort : sortingParameters;", 0)]
    public async Task Analyze_WhenBranchesJoin_UsesOnlyReachingInputs(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper(bool flag)
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var sort = sortingParameters;
                    {{statement}}
                    return new PageQuery(paginationParameters, sort);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Page calls in handlers and after finally observe changes to the inputs")]
    [InlineData("try { Work(); } catch { return new PageQuery(paginationParameters, SortingParameters.None); }", 1)]
    [InlineData("try { Work(); } catch { sortingParameters = SortingParameters.None; }", 1)]
    [InlineData("try { Work(); } catch (Exception) when (Reject(ref sortingParameters)) { return null!; } catch { return new PageQuery(paginationParameters, sortingParameters); }", 1)]
    [InlineData("try { Work(); } catch (Exception) when (flag) { return null!; } catch { return new PageQuery(paginationParameters, sortingParameters); }", 0)]
    [InlineData("var saved = sortingParameters; try { try { sortingParameters = SortingParameters.None; Work(); } finally { sortingParameters = saved; } } catch (Exception) when (flag && Accept(new PageQuery(paginationParameters, sortingParameters))) { return new PageQuery(paginationParameters, sortingParameters); }", 1)]
    [InlineData("try { try { Work(); } finally { sortingParameters = SortingParameters.None; } } catch (Exception) when (Accept(new PageQuery(paginationParameters, sortingParameters))) { return new PageQuery(paginationParameters, sortingParameters); }", 2)]
    [InlineData("var original = sortingParameters; try { sortingParameters = SortingParameters.None; Work(); sortingParameters = original; } catch { return new PageQuery(paginationParameters, sortingParameters); }", 1)]
    [InlineData("try { Work(); sortingParameters = SortingParameters.None; return null!; } catch { return new PageQuery(paginationParameters, sortingParameters); }", 0)]
    [InlineData("try { Work(); } catch { return new PageQuery(paginationParameters, sortingParameters); } finally { Work(); }", 0)]
    [InlineData("var saved = sortingParameters; try { try { sortingParameters = SortingParameters.None; Work(); } finally { sortingParameters = saved; } } catch { return new PageQuery(paginationParameters, sortingParameters); }", 0)]
    [InlineData("try { try { Work(); } finally { sortingParameters = SortingParameters.None; } } catch { return new PageQuery(paginationParameters, sortingParameters); }", 2)]
    [InlineData("try { Work(); } finally { sortingParameters = SortingParameters.None; }", 1)]
    [InlineData("try { if (flag) { sortingParameters = SortingParameters.None; return null!; } } finally { Work(); }", 0)]
    [InlineData("try { Work(); } finally { if (flag) sortingParameters = SortingParameters.None; }", 1)]
    [InlineData("try { try { Work(); } finally { Work(); } } finally { sortingParameters = SortingParameters.None; }", 1)]
    [InlineData("try { Work(); } finally { _ = new PageQuery(paginationParameters, SortingParameters.None); }", 1)]
    [InlineData("try { Work(); } finally { sortingParameters = sortingParameters.WithDefault(SortingParameters.None); }", 0)]
    [InlineData("try { Work(); } catch { return new PageQuery(paginationParameters, sortingParameters); }", 0)]
    public async Task Analyze_WhenExceptionsCrossTheCall_TracksHandlers(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                private bool flag;
                private static void Work() { }
                private static bool Accept(PageQuery query) => true;
                private static bool Reject(ref SortingParameters sortingParameters)
                {
                    sortingParameters = SortingParameters.None;
                    return false;
                }
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Deconstruction reads all original values before assigning tuple elements")]
    [InlineData("(paginationParameters, sortingParameters) = (paginationParameters, sortingParameters.WithDefault(SortingParameters.None));", 0)]
    [InlineData("(paginationParameters, sortingParameters) = (new PaginationParameters(1, 5), sortingParameters);", 1)]
    [InlineData("(var page, var sort) = (paginationParameters, sortingParameters); (paginationParameters, sortingParameters) = (page, sort);", 0)]
    [InlineData("var other = SortingParameters.None; (other, sortingParameters) = (sortingParameters, other);", 1)]
    [InlineData("var values = (new PaginationParameters(1, 5), SortingParameters.None); (paginationParameters, sortingParameters) = values;", 2)]
    [InlineData("var values = (paginationParameters, sortingParameters); (paginationParameters, sortingParameters) = values;", 0)]
    [InlineData("var values = (page: paginationParameters, sort: sortingParameters); values.sort = SortingParameters.None; paginationParameters = values.page; sortingParameters = values.sort;", 1)]
    [InlineData("var values = (paginationParameters, sortingParameters); var copy = values; copy.Item1 = new(2, 5); (paginationParameters, sortingParameters) = values;", 0)]
    [InlineData("var values = default((PaginationParameters, SortingParameters)); values.Item2 = sortingParameters; (paginationParameters, sortingParameters) = values;", 1)]
    [InlineData("var values = (new PageQuery(paginationParameters, sortingParameters), 3); sortingParameters = values.Item1.SortingParameters;", 0)]
    public async Task Analyze_WhenAssigningTuples_ChecksEachElement(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Record copies retain each unchanged member separately")]
    [InlineData("query with { }", 0)]
    [InlineData("query with { Filter = 1 }", 0)]
    [InlineData("query with { SortingParameters = SortingParameters.None }", 1)]
    [InlineData("query with { PaginationParameters = new(1, 20) }", 1)]
    [InlineData("query with { SortingParameters = query.SortingParameters.WithDefault(SortingParameters.None) }", 0)]
    [InlineData("flag ? query : query with { Filter = 1 }", 0)]
    [InlineData("flag ? query with { SortingParameters = SortingParameters.None } : query", 1)]
    [InlineData("other with { }", 2)]
    [InlineData("(query with { SortingParameters = SortingParameters.None }) with { SortingParameters = query.SortingParameters }", 0)]
    [InlineData("(query with { SortingParameters = SortingParameters.None }) with { Filter = 2 }", 1)]
    [InlineData("other with { SortingParameters = query.SortingParameters }", 1)]
    public async Task Analyze_WhenCopyingAQuery_SeparatesTheCloneFromItsSource(string expression, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public record Filtered(PaginationParameters PaginationParameters, SortingParameters SortingParameters, int Filter)
                : IQuery<Result<PaginationResult<int>>>;
            public class Mapper(Filtered other, bool flag)
            {
                public PageQuery Map(Filtered query)
                {
                    var request = {{expression}};
                    _ = new PageQuery(query.PaginationParameters, query.SortingParameters);
                    return new PageQuery(request.PaginationParameters, request.SortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Unmodified copies of the paging values preserve the input")]
    [InlineData("paginationParameters with { }", "sortingParameters with { }", 0)]
    [InlineData("paginationParameters with { PageNumber = 1, PageSize = 2 }", "sortingParameters with { Fields = [] }", 2)]
    public async Task Analyze_WhenCloningPageInputs_RejectsReplacedMembers(string page, string sort, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public static PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                    => new({{page}}, {{sort}});
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Asynchronous factories pair and forward pagination and sorting")]
    [InlineData("Task<PageQuery>")]
    [InlineData("ValueTask<PageQuery>")]
    [InlineData("Task<Result<PageQuery>>")]
    public async Task Analyze_WhenAFactoryWrapsItsQuery_ChecksTheUnwrappedResult(string type)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public abstract class Mapper
            {
                public abstract {{type}} Missing(PaginationParameters paginationParameters);
                public abstract {{type}} Create(PaginationParameters paginationParameters, SortingParameters sortingParameters);
                public {{type}} Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                    => Create(paginationParameters, sortingParameters);
                public {{type}} Lost(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                    => Create(paginationParameters, SortingParameters.None);
            }
            """);

        diagnostics.Count(item => item.Id == MethodSorting).ShouldBe(1);
        diagnostics.Count(item => item.Id == Forwarding).ShouldBe(1);
    }

    [Theory(DisplayName = "Awaited transformations preserve only their incoming inputs")]
    [InlineData("sortingParameters", 0)]
    [InlineData("SortingParameters.None", 1)]
    public async Task Analyze_WhenAwaitingPageInputs_ChecksAwaitedValues(string sort, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public async Task<PageQuery> Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var page = await Task.FromResult(paginationParameters);
                    return new PageQuery(page, await Task.FromResult({{sort}}));
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Fact(DisplayName = "Both omitted optional page inputs belong to the same invocation")]
    public async Task Analyze_WhenBothArgumentsAreOmitted_ReportsEachReplacement()
    {
        var diagnostics = await AnalyzeAsync(PageSource + """
            public class Mapper
            {
                private static PageQuery Optional(PaginationParameters paginationParameters = default!, SortingParameters sortingParameters = default!)
                    => new(paginationParameters, sortingParameters);
                public static PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                    => Optional();
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe([Forwarding, Forwarding]);
    }

    [Fact(DisplayName = "Lambda and local function parameters belong to their own control-flow graphs")]
    public async Task Analyze_WhenTheMapperIsNested_UsesItsOwnInputs()
    {
        var diagnostics = await AnalyzeAsync(PageSource + """
            public class Mapper
            {
                public static readonly Func<PageQuery, PageQuery> Field = query => new PageQuery(query.PaginationParameters, query.SortingParameters);
                public void Register()
                {
                    Func<PageQuery, PageQuery> create = query => new PageQuery(query.PaginationParameters, SortingParameters.None);
                    PageQuery Local(PageQuery query) => new(query.PaginationParameters, SortingParameters.None);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe([Forwarding, Forwarding]);
    }

    [Theory(DisplayName = "Nested methods preserve their own inputs independently of the invoking expression")]
    [InlineData("static PageQuery Local(PageQuery query) => new(query.PaginationParameters, query.SortingParameters); _ = Local(created);", 0)]
    [InlineData("PageQuery Local(PageQuery query) => new(query.PaginationParameters, query.SortingParameters); _ = Local(cached);", 0)]
    [InlineData("Func<PageQuery, PageQuery> map = query => new(query.PaginationParameters, query.SortingParameters); _ = map(created);", 0)]
    [InlineData("static PageQuery Local(PageQuery query) => new(query.PaginationParameters, SortingParameters.None); _ = Local(created);", 1)]
    [InlineData("PageQuery Local(PageQuery query) { query = created; return new(query.PaginationParameters, query.SortingParameters); } _ = Local(cached);", 2)]
    public async Task Analyze_WhenPassingANewQueryToANestedMapper_UsesTheMappersOwnInputs(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                private PageQuery cached = null!;
                public void Register()
                {
                    var created = new PageQuery(new PaginationParameters(1, 10), SortingParameters.None);
                    {{statement}}
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Recursive tuple storage reaches a fixed point during loop analysis")]
    [InlineData("for (var i = 0; i < 3; i++) value = (value, i);", 0)]
    [InlineData("for (var i = 0; i < 3; i++) { value = (value, i); sortingParameters = SortingParameters.None; }", 1)]
    [InlineData("while (flag) value = (value, value);", 0)]
    [InlineData("var pair = (value, 0); for (var i = 0; i < 3; i++) pair.Item1 = pair;", 0)]
    [InlineData("var pair = (value, sortingParameters); while (flag) pair.Item1 = pair; sortingParameters = pair.Item2;", 0)]
    public async Task Analyze_WhenBoxingNestedTuplesInALoop_ConvergesWithoutLosingOtherInputs(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    object value = sortingParameters;
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
