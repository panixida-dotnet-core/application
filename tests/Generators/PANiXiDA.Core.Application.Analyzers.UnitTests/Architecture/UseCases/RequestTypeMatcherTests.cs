using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

using PANiXiDA.Core.Application.Analyzers.Architecture;
using PANiXiDA.Core.Application.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Architecture;

public sealed partial class RequestTypeMatcherTests
{
    [Theory(DisplayName = "Generic matching preserves the types of dynamic and nested declarations")]
    [InlineData("Pair<dynamic, T>", "Pair<string, int>", false)]
    [InlineData("Pair<string, T>", "Pair<object, int>", false)]
    [InlineData("Pair<dynamic, T>", "Pair<dynamic, int>", true)]
    [InlineData("Outer<T>.Inner<T>", "Outer<int>.Other<int>", false)]
    public async Task Matches_WhenConstructedTypesHaveDifferentShapes_ChecksEveryComponent(string pattern, string request, bool matches)
    {
        var source = $$"""
            public class Pair<T, U>;
            public class Outer<T> { public class Inner<U>; public class Other<U>; }
            public class Cases<T>
            {
                public void Match({{pattern}} pattern, {{request}} request) { }
            }
            """;

        var actual = await MatchAsync(source);

        actual.ShouldBe(matches);
    }

    [Theory(DisplayName = "Matching a generic request preserves array rank and consistent inference")]
    [InlineData("Pair<T[], T>", "Pair<int[], int>", true)]
    [InlineData("Pair<T[], T>", "Pair<int[,], int>", false)]
    [InlineData("Pair<T[], T>", "Pair<int, int>", false)]
    [InlineData("Pair<T[,], T>", "Pair<int[,], int>", true)]
    [InlineData("Pair<T[], T>", "Pair<int[], string>", false)]
    [InlineData("Pair<int, T>", "Pair<int[], int>", false)]
    [InlineData("Outer<T>.Inner<T>", "Outer<int>.Inner<int>", true)]
    [InlineData("Outer<T>.Inner<T>", "Outer<int>.Inner<string>", false)]
    public async Task Matches_WhenTheRequestHasGenericArguments_ChecksTheFullType(string pattern, string request, bool matches)
    {
        var source = $$"""
            public class Pair<T, U>;
            public class Outer<T> { public class Inner<U>; }
            public class Cases<T>
            {
                public void Match({{pattern}} pattern, {{request}} request) { }
            }
            """;

        var actual = await MatchAsync(source);

        actual.ShouldBe(matches);
    }

    private static async Task<bool> MatchAsync(string source)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Cases.cs", source);
        var compilation = await document.Project.GetCompilationAsync(ApplicationWorkspace.CancellationToken);
        var cases = compilation!.GlobalNamespace.GetTypeMembers("Cases").ShouldHaveSingleItem();
        compilation.GetDiagnostics(ApplicationWorkspace.CancellationToken)
            .ShouldNotContain(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        var match = cases.GetMembers("Match").OfType<IMethodSymbol>().ShouldHaveSingleItem();

        return RequestTypeMatcher.Matches((CSharpCompilation)compilation, match.Parameters[0].Type, match.Parameters[1].Type);
    }
}
