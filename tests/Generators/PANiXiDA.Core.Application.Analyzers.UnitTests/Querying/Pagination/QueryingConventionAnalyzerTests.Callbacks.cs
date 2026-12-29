namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Multicast delegates execute in order and remove the last matching invocation list")]
    [InlineData("callback += () => sortingParameters = SortingParameters.None; callback();", 1)]
    [InlineData("callback += Reset; callback -= Reset; callback();", 0)]
    [InlineData("callback += Reset; callback += Restore; callback();", 0)]
    [InlineData("callback += Restore; callback += Reset; callback();", 1)]
    [InlineData("callback += Reset; callback += Reset; callback -= Reset; callback();", 1)]
    [InlineData("callback += Reset; callback += Restore; callback += Reset; callback -= Reset; callback();", 0)]
    [InlineData("callback += Reset; callback -= Restore; callback();", 1)]
    [InlineData("callback += Reset; callback -= callback; callback?.Invoke();", 0)]
    [InlineData("callback = callback + Reset; callback();", 1)]
    [InlineData("callback = callback + Reset; callback = callback - Reset; callback();", 0)]
    [InlineData("Action pair = (Action)Restore + Reset; callback += pair; callback -= pair; callback();", 0)]
    [InlineData("callback = null; callback += Reset; callback();", 1)]
    [InlineData("callback = null; callback -= Reset; callback?.Invoke();", 0)]
    [InlineData("callback += Reset; callback += unknown; callback();", 1)]
    [InlineData("for (int i = 0; i < 2; i++) callback += Reset; callback -= Reset; callback();", 1)]
    [InlineData("for (int i = 0; i < 3; i++) callback += Reset; callback();", 1)]
    public async Task Analyze_WhenCombiningDelegates_TracksTheInvocationList(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, Action unknown)
                {
                    var original = sortingParameters;
                    void Reset() => sortingParameters = SortingParameters.None;
                    void Restore() => sortingParameters = original;
                    Action callback = () => { };
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Iterator creation defers captured writes until enumeration")]
    [InlineData("var values = Enumerable.Range(1, 3); var iterator = values.GetEnumerator(); iterator.MoveNext();", 0)]
    [InlineData("var pending = Reset();", 0)]
    [InlineData("_ = Reset().Take(0).ToArray();", 0)]
    [InlineData("_ = Reset().Take(-1).ToList();", 0)]
    [InlineData("_ = Reset().Take(1).ToList();", 1)]
    [InlineData("_ = Reset().ToHashSet();", 1)]
    [InlineData("_ = Reset().AsEnumerable().First();", 1)]
    [InlineData("var pending = Reset(); var iterator = pending.GetEnumerator();", 0)]
    [InlineData("var iterator = Reset().GetEnumerator(); iterator.MoveNext();", 1)]
    [InlineData("var pending = Reset(); foreach (var value in pending) { }", 1)]
    [InlineData("var pending = Reset(); _ = pending.ToArray();", 1)]
    [InlineData("_ = Enumerable.Empty<int>().Concat(Reset()).ToArray();", 1)]
    [InlineData("_ = Reset().Concat(Enumerable.Empty<int>()).ToArray();", 1)]
    [InlineData("_ = Reset().Any();", 1)]
    [InlineData("_ = Reset().First();", 1)]
    [InlineData("_ = Reset().Select(value => value).ToArray();", 1)]
    [InlineData("var pending = Reset().Where(value => value > 0).OrderBy(value => value); _ = pending.ToList();", 1)]
    [InlineData("var pending = Reset().Select(value => value); foreach (var item in pending) { }", 1)]
    [InlineData("var other = Enumerable.Range(0, 3).Select(value => value); _ = other.ToArray();", 0)]
    [InlineData("_ = Enumerable.Repeat<IProducts>(null!, 1).First();", 0)]
    [InlineData("var pending = Reset(); _ = pending.Select(value => value);", 0)]
    [InlineData("var pending = Reset(); _ = ToList(pending);", 0)]
    [InlineData("void Execute() { System.Collections.Generic.IEnumerable<int> Nested() { yield break; } sortingParameters = SortingParameters.None; } Execute();", 1)]
    public async Task Analyze_WhenCreatingAnIterator_SeparatesEnumeration(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                static object ToList(object value) => value;
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    System.Collections.Generic.IEnumerable<int> Reset()
                    {
                        sortingParameters = SortingParameters.None;
                        yield return 0;
                    }
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Each advance suspends at the next yield and preserves iterator locals")]
    [InlineData("iterator.MoveNext();", 1)]
    [InlineData("iterator.MoveNext(); iterator.MoveNext();", 0)]
    [InlineData("iterator.MoveNext(); iterator.MoveNext(); iterator.MoveNext();", 1)]
    [InlineData("iterator.MoveNext(); iterator.MoveNext(); iterator.MoveNext(); sortingParameters = saved; iterator.MoveNext();", 0)]
    [InlineData("iterator.MoveNext(); var alias = iterator; alias.MoveNext();", 0)]
    [InlineData("iterator.MoveNext(); var second = pending.GetEnumerator(); second.MoveNext();", 1)]
    [InlineData("iterator.MoveNext(); var second = pending.GetEnumerator(); second.MoveNext(); iterator.MoveNext();", 0)]
    [InlineData("iterator.MoveNext(); if (flag) iterator.MoveNext();", 1)]
    [InlineData("var selected = flag ? iterator : Reset().GetEnumerator(); selected.MoveNext();", 1)]
    [InlineData("if (flag) iterator = Reset().GetEnumerator(); iterator.MoveNext();", 1)]
    [InlineData("if (!flag) { iterator.MoveNext(); } else { iterator.MoveNext(); iterator.MoveNext(); } iterator.MoveNext();", 1)]
    public async Task Analyze_WhenAdvancingAnIterator_ResumesAfterEachYield(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag)
                {
                    var saved = sortingParameters;
                    System.Collections.Generic.IEnumerable<int> Reset()
                    {
                        var original = sortingParameters;
                        sortingParameters = SortingParameters.None;
                        yield return 0;
                        sortingParameters = original;
                        yield return 1;
                        sortingParameters = SortingParameters.None;
                    }
                    var pending = Reset();
                    var iterator = pending.GetEnumerator();
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Iterator arguments retain their creation values while captured variables remain live")]
    [InlineData("sortingParameters", "original", "_ = pending.ToArray();", 0)]
    [InlineData("sortingParameters", "original", "pending.GetEnumerator().MoveNext();", 0)]
    [InlineData("sortingParameters", "sortingParameters", "_ = pending.ToList();", 1)]
    [InlineData("SortingParameters.None", "original", "sortingParameters = saved; _ = pending.ToArray();", 1)]
    [InlineData("sortingParameters", "original", "var other = Restore(SortingParameters.None); _ = other.ToArray(); _ = pending.ToArray();", 0)]
    public async Task Analyze_WhenEnumeratingAfterAssignment_SnapshotsArguments(string argument, string result, string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var saved = sortingParameters;
                    System.Collections.Generic.IEnumerable<int> Restore(SortingParameters original)
                    {
                        sortingParameters = {{result}};
                        yield return 0;
                    }
                    var pending = Restore({{argument}});
                    sortingParameters = SortingParameters.None;
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Short LINQ terminals stop at the first yield and concatenation respects source order")]
    [InlineData("_ = Change().First();", 1)]
    [InlineData("_ = Change().Any();", 1)]
    [InlineData("_ = Change().FirstOrDefault();", 1)]
    [InlineData("_ = Change().ToList();", 0)]
    [InlineData("_ = Change().Concat(Reset()).ToArray();", 1)]
    [InlineData("_ = Reset().Concat(Change()).ToArray();", 0)]
    [InlineData("_ = Restore().Concat(Reset()).First();", 0)]
    [InlineData("_ = Restore().Concat(Reset()).Reverse().First();", 1)]
    [InlineData("_ = Restore().Concat(Reset()).OrderBy(value => value).First();", 1)]
    [InlineData("_ = Reset().Concat(Restore()).Reverse().First();", 0)]
    [InlineData("_ = Restore().Reverse().Concat(Reset()).First();", 0)]
    [InlineData("_ = None().Concat(Reset()).Any();", 1)]
    [InlineData("_ = None().Reverse().Any();", 0)]
    [InlineData("_ = None().Concat(Reset()).Reverse().First();", 1)]
    [InlineData("_ = Change().Concat(Reset());", 0)]
    [InlineData("_ = FinalizeOnDispose().First();", 1)]
    public async Task Analyze_WhenEnumeratingAPipeline_RespectsTerminalAndSourceOrder(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var saved = sortingParameters;
                    System.Collections.Generic.IEnumerable<int> Change()
                    {
                        sortingParameters = SortingParameters.None;
                        yield return 0;
                        sortingParameters = saved;
                    }
                    System.Collections.Generic.IEnumerable<int> Reset() { sortingParameters = SortingParameters.None; yield return 0; }
                    System.Collections.Generic.IEnumerable<int> Restore() { sortingParameters = saved; yield return 0; }
                    System.Collections.Generic.IEnumerable<int> None() { yield break; }
                    System.Collections.Generic.IEnumerable<int> FinalizeOnDispose()
                    {
                        try { yield return 0; }
                        finally { sortingParameters = SortingParameters.None; }
                    }
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Bounded enumeration advances only as far as its limit or matching predicate")]
    [InlineData("Skip(1).First()", 1)]
    [InlineData("Skip(1).Any()", 1)]
    [InlineData("Skip(0).First()", 0)]
    [InlineData("Skip(-1).First()", 0)]
    [InlineData("Skip(1).Take(1).ToArray()", 1)]
    [InlineData("Take(1).Skip(1).ToArray()", 0)]
    [InlineData("Skip(1).First(value => value == 1)", 1)]
    [InlineData("All(value => value == 0)", 1)]
    [InlineData("All(value => flag)", 1)]
    [InlineData("All(value => false)", 0)]
    [InlineData("Take(1).Where(value => value == 1).ToArray()", 0)]
    [InlineData("Where(value => value == 1).Take(1).ToArray()", 1)]
    [InlineData("Take(1).Where(value => value == 1).Any()", 0)]
    [InlineData("Take(2).Where(value => value == 1).ToArray()", 1)]
    [InlineData("Select(value => 1).First(value => value == 1)", 0)]
    [InlineData("Select(value => value).First(value => value == 1)", 1)]
    [InlineData("Select(value => 1).Where(value => value == 1).First()", 0)]
    [InlineData("Select(value => 0).Where(value => value == 1).Any()", 0)]
    [InlineData("Where(value => value == 1).First()", 1)]
    [InlineData("Where(value => value == 0).First()", 0)]
    [InlineData("Where(value => value != 0).Where(value => value == 1).Any()", 1)]
    [InlineData("Where(value => flag).First()", 1)]
    [InlineData("Where(value => value == 1).First(value => true)", 1)]
    [InlineData("First(value => value == 1)", 1)]
    [InlineData("Any(value => value == 1)", 1)]
    [InlineData("FirstOrDefault(value => value != 0)", 1)]
    [InlineData("First(value => value == 0)", 0)]
    [InlineData("Any(value => true)", 0)]
    [InlineData("Any(value => false)", 0)]
    [InlineData("Any(value => value > 0)", 1)]
    [InlineData("First(Matches)", 1)]
    [InlineData("Any(value => flag)", 1)]
    [InlineData("Any(value => { if (flag) return true; return value == 1; })", 1)]
    [InlineData("Take(1).ToArray()", 0)]
    [InlineData("Take(2).ToList()", 1)]
    [InlineData("Take(3).ToList()", 0)]
    [InlineData("Take(2).Take(1).ToList()", 0)]
    public async Task Analyze_WhenFilteringOrLimitingASource_StopsAtTheSelectedElement(string terminal, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper(bool flag)
            {
                static bool Matches(int value) => value == 1;
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    System.Collections.Generic.IEnumerable<int> Values()
                    {
                        var saved = sortingParameters;
                        yield return 0;
                        sortingParameters = SortingParameters.None;
                        yield return 1;
                        sortingParameters = saved;
                    }
                    _ = Values().{{terminal}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Enumerator names alone never bypass ordinary local function execution")]
    [InlineData("GetEnumerator")]
    [InlineData("GetAsyncEnumerator")]
    public async Task Analyze_WhenLocalFunctionsShareEnumeratorNames_TracksTheirWrites(string method)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    System.Collections.Generic.IEnumerator<int> {{method}}()
                    {
                        sortingParameters = SortingParameters.None;
                        return Enumerable.Empty<int>().GetEnumerator();
                    }
                    _ = {{method}}();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe([Forwarding]);
    }

    [Theory(DisplayName = "Evaluated predicates and projections update captured paging inputs")]
    [InlineData("Any(value => { sortingParameters = SortingParameters.None; return true; })", 1)]
    [InlineData("Count(value => { sortingParameters = SortingParameters.None; return true; })", 1)]
    [InlineData("LongCount(value => { sortingParameters = SortingParameters.None; return true; })", 1)]
    [InlineData("Count(value => true)", 0)]
    [InlineData("Count()", 0)]
    [InlineData("ToDictionary(value => value, value => { sortingParameters = SortingParameters.None; return value; })", 1)]
    [InlineData("ToDictionary(value => { sortingParameters = SortingParameters.None; return value; }, value => { sortingParameters = saved; return value; })", 0)]
    [InlineData("ToDictionary(value => { sortingParameters = SortingParameters.None; return value; })", 1)]
    [InlineData("All(value => { sortingParameters = SortingParameters.None; return true; })", 1)]
    [InlineData("FirstOrDefault(value => { sortingParameters = SortingParameters.None; return false; })", 1)]
    [InlineData("First(value => { sortingParameters = saved; return true; })", 0)]
    [InlineData("Where(value => { sortingParameters = SortingParameters.None; return false; }).Any()", 1)]
    [InlineData("Where(value => false).Any(value => { sortingParameters = SortingParameters.None; return true; })", 0)]
    [InlineData("Select(value => { sortingParameters = SortingParameters.None; return value; }).ToArray()", 1)]
    [InlineData("DistinctBy(value => { sortingParameters = SortingParameters.None; return value; }).ToArray()", 1)]
    [InlineData("Select(value => { sortingParameters = SortingParameters.None; return value; })", 0)]
    public async Task Analyze_WhenEvaluatingPipelineCallbacks_AppliesWritesInOrder(string pipeline, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var saved = sortingParameters;
                    System.Collections.Generic.IEnumerable<int> Values() { yield return 0; }
                    _ = Values().{{pipeline}};
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Paging calls inside a predicate observe iterator writes before the predicate runs")]
    [InlineData("", 0)]
    [InlineData("sortingParameters = SortingParameters.None;", 1)]
    public async Task Analyze_WhenAPredicateForwardsInputs_UsesTheStateAtEnumeration(string update, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public bool Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    System.Collections.Generic.IEnumerable<int> Values() { {{update}} yield return 0; }
                    return Values().Any(value =>
                    {
                        _ = new PageQuery(paginationParameters, sortingParameters);
                        return true;
                    });
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Recursive LINQ callbacks summarize repeated entry without exhausting the stack")]
    [InlineData("int Project(int value) => value == 0 ? 0 : new[] { 0 }.Select(Project).First();", 0)]
    [InlineData("int Project(int value) { sortingParameters = SortingParameters.None; return value == 0 ? 0 : new[] { 0 }.Select(Project).First(); }", 1)]
    [InlineData("int Project(int value) => new[] { value }.Select(Next).First(); int Next(int value) => value == 0 ? 0 : new[] { 0 }.Select(Project).First();", 0)]
    public async Task Analyze_WhenInvokingARecursiveProjection_BoundsReentry(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    {{statement}}
                    _ = new[] { 1 }.Select(Project).ToArray();
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Constructed generic callbacks execute the indexed local definition")]
    [InlineData("_ = new[] { 0 }.Select(Project<int>).ToArray();", 1)]
    [InlineData("_ = new[] { 0 }.Select(Identity<int>).ToArray();", 0)]
    [InlineData("_ = new[] { 1 }.OrderBy(Project<int>).First();", 1)]
    [InlineData("sortingParameters = new[] { sortingParameters }.Select(Identity<SortingParameters>).First();", 0)]
    [InlineData("sortingParameters = new[] { SortingParameters.None }.Select(Identity<SortingParameters>).First();", 1)]
    public async Task Analyze_WhenBindingGenericMethodGroups_AnalyzesTheDeclaredBody(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    T Project<T>(T value) { sortingParameters = SortingParameters.None; return value; }
                    T Identity<T>(T value) => value;
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Deferred LINQ callbacks observe values when the consumer invokes them")]
    [InlineData("sortingParameters = saved; pending.ToArray();", 0)]
    [InlineData("pending.ToArray(); sortingParameters = saved;", 1)]
    [InlineData("sortingParameters = saved; pending.First(); sortingParameters = SortingParameters.None; pending.ToArray();", 1)]
    [InlineData("sortingParameters = saved; pending.GetEnumerator().MoveNext();", 0)]
    public async Task Analyze_WhenEnumeratingALaterProjection_ReadsTheClosureAtExecution(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters)
                {
                    var saved = sortingParameters;
                    sortingParameters = SortingParameters.None;
                    var pending = new[] { 0 }.Select(_ => new PageQuery(paginationParameters, sortingParameters));
                    {{statement}}
                    sortingParameters = saved;
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }

    [Theory(DisplayName = "Callbacks passed to an indexer capture their arguments without method assumptions")]
    [InlineData("_ = registry[() => new PageQuery(paginationParameters, sortingParameters)];", 0)]
    [InlineData("var copy = SortingParameters.None; _ = registry[() => new PageQuery(paginationParameters, copy)];", 1)]
    public async Task Analyze_WhenCapturingAnIndexerArgument_HandlesPropertyParameters(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public class Registry
            {
                public PageQuery this[Func<PageQuery> factory] => factory();
            }
            public class Mapper
            {
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, Registry registry)
                {
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
