namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Paging helpers consume the current member of the incoming query")]
    [InlineData("", "GetSorting(query)", 0)]
    [InlineData("", "query.GetSorting()", 0)]
    [InlineData("query.SortingParameters = SortingParameters.None;", "GetSorting(query)", 1)]
    [InlineData("query.SortingParameters = SortingParameters.None;", "query.GetSorting()", 1)]
    [InlineData("query.PaginationParameters = new(2, 10);", "GetSorting(query)", 1)]
    public async Task Analyze_WhenAHelperConsumesAQuery_TracksIndividualMembers(string update, string sorting, int count)
    {
        var diagnostics = await AnalyzeAsync(MutableSource + $$"""
            public sealed class Request : Mutable
            {
                public SortingParameters GetSorting() => SortingParameters;
            }
            public class Mapper
            {
                static SortingParameters GetSorting(Mutable request) => request.SortingParameters;
                static PaginationParameters GetPagination(Mutable request) => request.PaginationParameters;

                public PageQuery Map(Request query)
                {
                    {{update}}
                    return new PageQuery(GetPagination(query), {{sorting}});
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "A method group retains its receiver and observes later writes to that receiver")]
    [InlineData("", "sort()", 0)]
    [InlineData("query.SortingParameters = SortingParameters.None;", "sort()", 1)]
    [InlineData("query = new Request();", "sort()", 0)]
    [InlineData("query.SortingParameters = SortingParameters.None; query = new Request();", "sort()", 1)]
    [InlineData("", "copy().SortingParameters", 0)]
    [InlineData("query.SortingParameters = SortingParameters.None;", "copy().SortingParameters", 1)]
    public async Task Analyze_WhenBindingAMethodGroup_PreservesTheReceiver(string update, string sort, int count)
    {
        var diagnostics = await AnalyzeAsync(MutableSource + $$"""
            public sealed class Request : Mutable
            {
                public SortingParameters GetSorting() => SortingParameters;
                public Request Copy() => (Request)MemberwiseClone();
            }
            public class Mapper
            {
                public PageQuery Map(Request query)
                {
                    var page = query.PaginationParameters;
                    Func<SortingParameters> sort = query.GetSorting;
                    Func<Request> copy = query.Copy;
                    {{update}}
                    return new PageQuery(page, {{sort}});
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Only executed functions update the paging values forwarded by their caller")]
    [InlineData("Reset();", 1)]
    [InlineData("Action callback = Reset; callback();", 1)]
    [InlineData("Action callback = () => Reset(); callback();", 1)]
    [InlineData("Action callback = () => Reset();", 0)]
    [InlineData("void Restore() => sortingParameters = original; Reset(); Restore();", 0)]
    [InlineData("void Set(SortingParameters sort) => sortingParameters = sort; Set(original);", 0)]
    [InlineData("void Set(SortingParameters sort) => sortingParameters = sort; Set(SortingParameters.None);", 1)]
    [InlineData("void Change() { if (flag) Reset(); } Change();", 1)]
    [InlineData("void Change(bool once) { if (once) Change(false); Reset(); } Change(flag);", 1)]
    [InlineData("Action callback = flag ? Reset : () => { }; callback();", 1)]
    [InlineData("Action callback = External; callback();", 0)]
    [InlineData("unknown();", 0)]
    [InlineData("void Fail() => throw new Exception(); if (flag) Fail();", 0)]
    [InlineData("void Drop() => paginationParameters = new(2, 10); Drop(); Reset();", 2)]
    public async Task Analyze_WhenCallingClosures_TracksCapturedWrites(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public static void External() { }
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag, Action unknown)
                {
                    var original = sortingParameters;
                    void Reset() => sortingParameters = SortingParameters.None;
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Nested calls update the aliased request before forwarding")]
    [InlineData("void Drop(Mutable other) => other.SortingParameters = SortingParameters.None; Drop(query);", 1)]
    [InlineData("void Clear() => query.SortingParameters = SortingParameters.None; Clear();", 1)]
    [InlineData("var original = query.SortingParameters; Clear(); query.SortingParameters = original; void Clear() => query.SortingParameters = SortingParameters.None;", 0)]
    public async Task Analyze_WhenFunctionsMutateTheQuery_TracksAliasedMembers(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(MutableSource + $$"""
            public class Mapper
            {
                public PageQuery Map(Mutable query)
                {
                    PageQuery Forward()
                    {
                        {{statement}}
                        return new PageQuery(query.PaginationParameters, query.SortingParameters);
                    }
                    return Forward();
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Closure results retain the origin of the returned value at each call site")]
    [InlineData("SortingParameters Sort() => sortingParameters;", "Sort()", 0)]
    [InlineData("SortingParameters Sort() => SortingParameters.None;", "Sort()", 1)]
    [InlineData("SortingParameters Sort(SortingParameters input) => SortingParameters.None;", "Sort(sortingParameters)", 1)]
    [InlineData("Func<SortingParameters> sort = () => sortingParameters;", "sort()", 0)]
    [InlineData("SortingParameters Sort() { if (flag) return sortingParameters; return SortingParameters.None; }", "Sort()", 1)]
    [InlineData("SortingParameters Sort() => sortingParameters; var first = Sort(); sortingParameters = SortingParameters.None;", "first", 0)]
    [InlineData("SortingParameters Sort() => sortingParameters; var first = Sort(); sortingParameters = SortingParameters.None;", "Sort()", 1)]
    [InlineData("PageQuery Get() => new PageQuery(paginationParameters, sortingParameters);", "Get().SortingParameters", 0)]
    [InlineData("SortingParameters Sort() { try { return sortingParameters; } finally { sortingParameters = SortingParameters.None; } }", "Sort()", 0)]
    public async Task Analyze_WhenReturningCapturedValues_TracksFunctionResults(string statement, string sort, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    {{statement}}
                    return new PageQuery(paginationParameters, {{sort}});
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "A caller observes the captured values that reach its exception handler")]
    [InlineData("sortingParameters = SortingParameters.None; throw new Exception();", 1)]
    [InlineData("sortingParameters = SortingParameters.None; Work(); sortingParameters = saved;", 1)]
    [InlineData("Work(); sortingParameters = SortingParameters.None;", 0)]
    [InlineData("try { throw new Exception(); } finally { sortingParameters = SortingParameters.None; }", 1)]
    [InlineData("try { sortingParameters = SortingParameters.None; throw new Exception(); } finally { sortingParameters = saved; }", 0)]
    [InlineData("try { sortingParameters = SortingParameters.None; Work(); } catch { sortingParameters = saved; }", 0)]
    [InlineData("try { Work(); sortingParameters = SortingParameters.None; Work(); } catch { sortingParameters = saved; }", 0)]
    [InlineData("try { sortingParameters = SortingParameters.None; throw new Exception(); } catch (Exception) { sortingParameters = saved; }", 0)]
    [InlineData("try { sortingParameters = SortingParameters.None; throw new Exception(); } catch (Exception) when (flag) { sortingParameters = saved; }", 1)]
    [InlineData("try { Work(); } catch (Exception) { sortingParameters = SortingParameters.None; throw; }", 1)]
    [InlineData("try { Work(); } catch (Exception) when (flag) { sortingParameters = SortingParameters.None; throw; }", 1)]
    [InlineData("try { Work(); } catch (InvalidOperationException) { sortingParameters = SortingParameters.None; throw; }", 1)]
    [InlineData("try { Work(); } finally { if (flag) sortingParameters = SortingParameters.None; }", 1)]
    [InlineData("void Reset() { sortingParameters = SortingParameters.None; throw new Exception(); } Reset();", 1)]
    public async Task Analyze_WhenAClosureThrows_PropagatesExceptionalWrites(string body, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                static void Work() { }
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var saved = sortingParameters;
                    void Change() { {{body}} }
                    try { Change(); }
                    catch { return new PageQuery(paginationParameters, sortingParameters); }
                    return null!;
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Ref and out arguments in analyzed functions refer to the caller's storage")]
    [InlineData("Trace(__arglist(sortingParameters));", "sortingParameters", 0)]
    [InlineData("Restore(out sortingParameters);", "sortingParameters", 0)]
    [InlineData("Restore(out var copy);", "copy", 0)]
    [InlineData("Restore(out _);", "sortingParameters", 0)]
    [InlineData("void Drop(out SortingParameters value) => value = SortingParameters.None; Drop(out sortingParameters);", "sortingParameters", 1)]
    [InlineData("void Keep(ref SortingParameters value) => value = value.WithDefault(SortingParameters.None); Keep(ref sortingParameters);", "sortingParameters", 0)]
    [InlineData("sortingParameters = SortingParameters.None; void Set(ref SortingParameters value) => value = saved; Set(ref sortingParameters);", "sortingParameters", 0)]
    [InlineData("void Copy(ref SortingParameters value) => Restore(out value); Copy(ref sortingParameters);", "sortingParameters", 0)]
    [InlineData("ref var alias = ref sortingParameters; Reset(ref alias);", "sortingParameters", 1)]
    [InlineData("var pair = (paginationParameters, sortingParameters); Reset(ref pair.Item2);", "pair.Item2", 1)]
    [InlineData("var pair = (paginationParameters, sortingParameters); void Keep(ref SortingParameters value) => value = value.WithDefault(SortingParameters.None); Keep(ref pair.Item2);", "pair.Item2", 0)]
    [InlineData("Change callback = Reset; callback(ref sortingParameters);", "sortingParameters", 1)]
    [InlineData("Change callback = (ref SortingParameters value) => value = saved; callback(ref sortingParameters);", "sortingParameters", 0)]
    [InlineData("Change callback = External; callback(ref sortingParameters);", "sortingParameters", 1)]
    [InlineData("var other = new Other(out sortingParameters);", "sortingParameters", 1)]
    public async Task Analyze_WhenCallingByReference_PropagatesInputWrites(string statement, string sort, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                delegate void Change(ref SortingParameters value);
                static void Trace(__arglist) { }
                static void External(ref SortingParameters value) => value = SortingParameters.None;
                class Other
                {
                    public Other(out SortingParameters value) => value = SortingParameters.None;
                }
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var saved = sortingParameters;
                    void Restore(out SortingParameters value) => value = saved;
                    void Reset(ref SortingParameters value) => value = SortingParameters.None;
                    {{statement}}
                    return new PageQuery(paginationParameters, {{sort}});
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Constructor outputs take effect after all inputs have been evaluated")]
    [InlineData("return new OutputQuery(out sortingParameters, paginationParameters, sortingParameters);", 0)]
    [InlineData("return new OutputQuery(out sortingParameters, paginationParameters, SortingParameters.None);", 1)]
    [InlineData("_ = new OutputQuery(out sortingParameters, paginationParameters, sortingParameters); return new OutputQuery(out _, paginationParameters, sortingParameters);", 1)]
    [InlineData("var copy = new OutputQuery(out sortingParameters, paginationParameters, sortingParameters); return new OutputQuery(out _, copy.PaginationParameters, copy.SortingParameters);", 0)]
    public async Task Analyze_WhenConstructorArgumentsAlias_AppliesOutputWritesAfterEvaluation(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class OutputQuery : IQuery<Result<PaginationResult<int>>>
            {
                public PaginationParameters PaginationParameters { get; }
                public SortingParameters SortingParameters { get; }
                public OutputQuery(out SortingParameters effective, PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    PaginationParameters = paginationParameters;
                    SortingParameters = sortingParameters;
                    effective = SortingParameters.None;
                }
            }
            public class Mapper
            {
                public OutputQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    {{statement}}
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Local value arguments snapshot the inputs before later arguments write to them")]
    [InlineData("sortingParameters, sortingParameters = SortingParameters.None", 0)]
    [InlineData("sortingParameters = SortingParameters.None, saved", 1)]
    [InlineData("ignored: sortingParameters = SortingParameters.None, value: sortingParameters", 1)]
    [InlineData("value: sortingParameters, ignored: sortingParameters = SortingParameters.None", 0)]
    public async Task Analyze_WhenEvaluatingArguments_RespectsEvaluationOrder(string arguments, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var saved = sortingParameters;
                    SortingParameters Keep(SortingParameters value, SortingParameters ignored) => value;
                    var sort = Keep({{arguments}});
                    return new PageQuery(paginationParameters, sort);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Struct method groups capture a boxed copy of the receiver")]
    [InlineData("", "query.SortingParameters = SortingParameters.None;", 0)]
    [InlineData("query.SortingParameters = SortingParameters.None;", "query.SortingParameters = original;", 1)]
    public async Task Analyze_WhenBindingAStructMethod_CopiesTheReceiver(string before, string after, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public struct Request : IQuery<Result<PaginationResult<int>>>
            {
                public PaginationParameters PaginationParameters { get; set; }
                public SortingParameters SortingParameters { get; set; }
                public SortingParameters Read() => SortingParameters;
            }
            public class Mapper
            {
                public PageQuery Map(Request query)
                {
                    var original = query.SortingParameters;
                    {{before}}
                    Func<SortingParameters> read = query.Read;
                    {{after}}
                    return new PageQuery(query.PaginationParameters, read());
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
