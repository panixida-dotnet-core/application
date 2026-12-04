namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Architecture;

public sealed partial class RequestTypeMatcherTests
{
    [Theory(DisplayName = "Matching a request enforces public parameterless constructor constraints")]
    [InlineData("int", "", true)]
    [InlineData("Public", "", true)]
    [InlineData("Private", "", false)]
    [InlineData("Parameterized", "", false)]
    [InlineData("Abstract", "", false)]
    [InlineData("U", "where U : new()", true)]
    [InlineData("U", "", false)]
    public async Task Matches_WhenParticipantNeedsAConstructor_ChecksTheArgument(string request, string constraints, bool matches)
    {
        var source = $$"""
            public class Public;
            public class Private { private Private() { } }
            public class Parameterized(int value) { public int Value => value; }
            public abstract class Abstract;
            public class Cases<T, U> where T : new() {{constraints}}
            {
                public void Match(T pattern, {{request}} request) { }
            }
            """;

        var actual = await MatchAsync(source);

        actual.ShouldBe(matches);
    }

    [Theory(DisplayName = "Matching a request enforces reference and value type nullability constraints")]
    [InlineData("notnull", "string", "", true)]
    [InlineData("notnull", "string?", "", false)]
    [InlineData("notnull", "int?", "", false)]
    [InlineData("notnull", "U", "", false)]
    [InlineData("notnull", "U", "where U : struct", true)]
    [InlineData("notnull", "U", "where U : notnull", true)]
    [InlineData("class", "U", "where U : class", true)]
    [InlineData("class", "U", "where U : class?", false)]
    [InlineData("class?", "string?", "", true)]
    [InlineData("notnull", "U", "where U : Base", true)]
    [InlineData("notnull", "U", "where U : Base?", false)]
    [InlineData("notnull", "U", "where U : V", false)]
    [InlineData("struct", "int?", "", false)]
    [InlineData("unmanaged", "Managed", "", false)]
    public async Task Matches_WhenParticipantRestrictsNullability_ChecksTheArgument(string constraint, string request,
        string additionalConstraints, bool matches)
    {
        var source = $$"""
            #nullable enable
            public class Base;
            public record struct Managed(string Value);
            public class Cases<T, U, V> where T : {{constraint}} {{additionalConstraints}}
            {
                public void Match(T pattern, {{request}} request) { }
            }
            """;

        var actual = await MatchAsync(source);

        actual.ShouldBe(matches);
    }

    [Theory(DisplayName = "Nullable pattern parameters infer the underlying argument before checking constraints")]
    [InlineData("Query<T?>", "Query<string?>", "class", true)]
    [InlineData("Query<T?>", "Query<string>", "class", true)]
    [InlineData("Query<T>", "Query<string?>", "class", false)]
    [InlineData("Query<T?>", "Query<int?>", "notnull", false)]
    [InlineData("Pair<T?, T>", "Pair<string?, string>", "class", true)]
    [InlineData("Pair<T, T?>", "Pair<string, string?>", "class", true)]
    [InlineData("Pair<T?, T>", "Pair<string?, string?>", "class", false)]
    [InlineData("Pair<T, T?>", "Pair<string?, string?>", "class", false)]
    public async Task Matches_WhenThePatternAddsNullability_UsesTheUnderlyingArgument(string pattern, string request,
        string constraint, bool matches)
    {
        var source = $$"""
            #nullable enable
            public class Query<T>;
            public class Pair<T, U>;
            public class Cases<T> where T : {{constraint}}
            {
                public void Match({{pattern}} pattern, {{request}} request) { }
            }
            """;

        var actual = await MatchAsync(source);

        actual.ShouldBe(matches);
    }
}
