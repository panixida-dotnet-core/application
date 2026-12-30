namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Querying;

public sealed partial class QueryingConventionAnalyzerTests
{
    [Theory(DisplayName = "Field round trips preserve incoming values until the actual receiver is overwritten")]
    [InlineData("holder.Sort = input; sortingParameters = holder.Sort;", 0)]
    [InlineData("holder.Sort = other; sortingParameters = holder.Sort;", 1)]
    [InlineData("holder.Sort = input; holder.Sort = other; sortingParameters = holder.Sort;", 1)]
    [InlineData("holder.Sort = input; var alias = holder; alias.Sort = other; sortingParameters = holder.Sort;", 1)]
    [InlineData("holder.Sort = input; second.Sort = other; sortingParameters = holder.Sort;", 0)]
    [InlineData("holder.Sort = input; holder.Alternative = other; sortingParameters = holder.Sort;", 0)]
    [InlineData("holder.Sort = input; if (flag) holder.Sort = other; sortingParameters = holder.Sort;", 1)]
    [InlineData("if (flag) holder.Sort = input; sortingParameters = holder.Sort;", 1)]
    [InlineData("holder.Sort = input; second.Sort = input; var alias = flag ? holder : second; alias.Sort = input; sortingParameters = holder.Sort;", 0)]
    [InlineData("holder.Sort = input; second.Sort = input; var alias = flag ? holder : second; alias.Sort = other; sortingParameters = holder.Sort;", 1)]
    [InlineData("var alias = flag ? holder : second; alias.Sort = input; sortingParameters = holder.Sort;", 1)]
    [InlineData("var alias = flag ? holder : second; holder.Sort = input; second.Sort = input; sortingParameters = alias.Sort;", 0)]
    [InlineData("holder.Sort = input; ref var alias = ref holder.Sort; alias = other; sortingParameters = holder.Sort;", 1)]
    [InlineData("holder.Sort = input; ref var alias = ref holder.Sort; sortingParameters = alias;", 0)]
    [InlineData("holder.Sort = input; void Change() => holder.Sort = other; Change(); sortingParameters = holder.Sort;", 1)]
    [InlineData("holder.Sort = input; sortingParameters = holder is { Sort: var sort } ? sort : input;", 0)]
    [InlineData("sortingParameters = new Holder { Sort = input }.Sort;", 0)]
    [InlineData("holder.Property = input; sortingParameters = holder.Property;", 0)]
    [InlineData("holder.Property = input; holder.Property = other; sortingParameters = holder.Property;", 1)]
    [InlineData("external.Sort = input; sortingParameters = external.Sort;", 0)]
    [InlineData("this.current = input; sortingParameters = current;", 0)]
    [InlineData("Holder.Shared = input; sortingParameters = Holder.Shared;", 0)]
    [InlineData("var pair = new Pair(); pair.Sort = input; sortingParameters = pair.Sort;", 0)]
    [InlineData("var pair = new Pair(); pair.Sort = input; var copy = pair; copy.Sort = other; sortingParameters = pair.Sort;", 0)]
    [InlineData("var pair = new Pair(); pair.Sort = input; var copy = pair; copy.Sort = other; sortingParameters = copy.Sort;", 1)]
    [InlineData("paginationParameters = (holder.Page = paginationParameters); paginationParameters = holder.Page;", 0)]
    [InlineData("Holder unknown = null!; unknown.Sort = input; sortingParameters = unknown.Sort;", 1)]
    [InlineData("holder.Sort = input; sortingParameters = holder.Computed;", 1)]
    [InlineData("holder.Sort = other; second.Sort = input; ref var alias = ref holder.Sort; holder = second; sortingParameters = alias;", 1)]
    [InlineData("holder.Sort = input; second.Sort = other; ref var alias = ref holder.Sort; holder = second; sortingParameters = alias;", 0)]
    [InlineData("holder.Sort = input; second.Sort = input; var first = holder; ref var alias = ref holder.Sort; holder = second; alias = other; sortingParameters = first.Sort;", 1)]
    [InlineData("holder.Sort = input; second.Sort = input; ref var alias = ref holder.Sort; holder = second; alias = other; sortingParameters = second.Sort;", 0)]
    [InlineData("holder.Sort = input; void Set(ref SortingParameters x) => x = other; Set(ref holder.Sort); sortingParameters = holder.Sort;", 1)]
    [InlineData("var derived = new Derived(); derived.Sort = input; sortingParameters = derived.Sort;", 0)]
    [InlineData("var derived = new Derived(); derived.Sort = other; sortingParameters = derived.Sort;", 1)]
    [InlineData("var derived = new Derived { Sort = input }; holder = derived; holder.Sort = other; sortingParameters = derived.Sort;", 1)]
    [InlineData("var derived = new Derived(); derived.Property = input; sortingParameters = derived.Property;", 0)]
    [InlineData("var cells = new Pair[1]; var others = new Pair[1]; cells[0].Sort = other; others[0].Sort = input; ref var alias = ref cells[0].Sort; cells = others; sortingParameters = alias;", 1)]
    [InlineData("var cells = new Pair[1]; var others = new Pair[1]; cells[0].Sort = input; others[0].Sort = other; ref var alias = ref cells[0].Sort; cells = others; sortingParameters = alias;", 0)]
    [InlineData("var cells = new Pair[1]; var first = cells; cells[0].Sort = input; ref var alias = ref cells[0].Sort; cells = new Pair[1]; alias = other; sortingParameters = first[0].Sort;", 1)]
    [InlineData("var cells = new Pair[1]; var others = new Pair[1]; others[0].Sort = input; ref var alias = ref cells[0].Sort; cells = others; alias = other; sortingParameters = cells[0].Sort;", 0)]
    [InlineData("var cells = flag ? new Pair[1] : new Pair[1]; cells[0].Sort = input; ref var alias = ref cells[0].Sort; alias = other; sortingParameters = cells[0].Sort;", 1)]
    [InlineData("var pair = new Pair(); pair.Sort = input; ref var item = ref pair.Sort; sortingParameters = item;", 0)]
    [InlineData("ref var shared = ref Holder.Shared; shared = input; sortingParameters = Holder.Shared;", 0)]
    [InlineData("ref var alias = ref Current.Sort; sortingParameters = alias;", 1)]
    public async Task Analyze_WhenForwardingThroughAField_TracksWritesByReceiver(string statement, int count)
    {
        var diagnostics = await AnalyzeAsync(PageSource + $$"""
            public sealed class Derived : Holder { }
            public class Holder
            {
                public static SortingParameters Shared = null!;
                public SortingParameters Sort = null!;
                public SortingParameters Alternative = null!;
                public PaginationParameters Page = null!;
                public SortingParameters Property { get; set; } = null!;
                public SortingParameters Computed => SortingParameters.None;
            }
            public struct Pair
            {
                public SortingParameters Sort;
            }
            public class Mapper
            {
                private SortingParameters current = null!;
                private Pair stored;
                private ref Pair Current => ref stored;
                public PageQuery Map(PaginationParameters paginationParameters, SortingParameters sortingParameters, bool flag, Holder external)
                {
                    var input = sortingParameters;
                    var other = SortingParameters.None;
                    var holder = new Holder();
                    var second = new Holder();
                    {{statement}}
                    return new PageQuery(paginationParameters, sortingParameters);
                }
            }
            """);

        diagnostics.Select(item => item.Id).ShouldBe(Enumerable.Repeat(Forwarding, count));
    }
}
