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
}
