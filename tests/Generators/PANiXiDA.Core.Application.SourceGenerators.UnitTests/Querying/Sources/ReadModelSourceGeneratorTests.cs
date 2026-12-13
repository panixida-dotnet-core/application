using System.Collections.Immutable;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Emit;

using PANiXiDA.Core.Application.SourceGenerators.Querying.Sources;

namespace PANiXiDA.Core.Application.SourceGenerators.UnitTests.Querying.Sources;

public sealed class ReadModelSourceGeneratorTests
{
    private const string Project = "/checkout/src/Example.Application/";
    private const string Model = """
        namespace Unrelated;
        public sealed partial record Item : PANiXiDA.Core.Application.Querying.IReadModel;
        """;
    private const string Part = "namespace Unrelated; public sealed partial record Item;";
    private const string Key = "PANiXiDA.Core.Application.ReadModelSource.v1:T:Unrelated.Item";

    private static readonly ImmutableArray<MetadataReference> References =
    [
        .. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path))
    ];

    [Theory(DisplayName = "Reference assemblies carry only the physical feature and final read folder")]
    [InlineData("/home/Generated/repo/Example.Application", "/home/Generated/repo/Example.Application/Items/Read/List/Item.cs", "Items/List")]
    [InlineData(Project, Project + "Items/Read/Search/Details/Info.cs", "Items/Details")]
    [InlineData(Project, Project + "Items/Common/ReadModels/Shared/Info.cs", "Items/Common")]
    [InlineData(Project, Project + "Items/Common/ReadModels/Info.cs", "Items/Common")]
    [InlineData(@"C:\src\Example.Application", "c:/src/Example.Application/Items/Read/Browse/Item.cs", "Items/Browse")]
    [InlineData(Project, Project + "Items/Read/Item.cs", "")]
    [InlineData(Project, Project + "Items/Common/Other/Item.cs", "")]
    [InlineData(Project, Project + "Items/Write/Create/Item.cs", "")]
    [InlineData(Project, Project + "Items/read/Details/Item.cs", "")]
    [InlineData(Project, Project + "Items/Read/../Details/Item.cs", "")]
    [InlineData(Project, Project + "Item.cs", "")]
    [InlineData(Project, "/checkout/src/Example.Application.Other/Items/Read/Browse/Item.cs", "")]
    [InlineData(Project, "/checkout/src/example.Application/Items/Read/Browse/Item.cs", "")]
    [InlineData(null, Project + "Items/Read/Browse/Item.cs", "")]
    [InlineData(" ", Project + "Items/Read/Browse/Item.cs", "")]
    public void ModelLocation(string? project, string path, string expected)
    {
        var compilation = Create((path, Model));
        var generated = Generate(compilation, project);

        ReadReference(generated).ShouldBe([(Key, expected)]);
        generated.SyntaxTrees.Last().ToString().ShouldNotContain(path);
    }

    [Theory(DisplayName = "All authored partial declarations contribute even without a base list")]
    [InlineData("Items/Read/Details", "Items/Details")]
    [InlineData("Items/Read/Nested/Details", "Items/Details")]
    [InlineData("Items/Read/Other", "!")]
    [InlineData("Different/Read/Details", "!")]
    [InlineData("Items/Write/Other", "!")]
    [InlineData("Generated", "Items/Details")]
    [InlineData("obj/Debug", "Items/Details")]
    [InlineData("BIN", "Items/Details")]
    [InlineData("Items/Migrations", "Items/Details")]
    public void PartialLocations(string folder, string expected)
    {
        var compilation = Create((Project + "Items/Read/Details/Item.cs", Model), (Project + folder + "/Part.cs", Part));

        ReadReference(Generate(compilation, Project)).ShouldBe([(Key, expected)]);
    }

    [Fact(DisplayName = "Inherited markers, nested types and same-named records have distinct keys in stable order")]
    public void DistinctModels()
    {
        var compilation = Create((Project + "Items/Read/Details/Models.cs", """
            using PANiXiDA.Core.Application.Querying;
            namespace B { public record Item : IReadModel; }
            namespace A
            {
                public static class Container { public readonly record struct Item : IReadModel; }
                public sealed record Item : B.Item;
                internal sealed class Other : System.IDisposable { public void Dispose() { } }
            }
            """));

        var metadata = ReadReference(Generate(compilation, Project));

        metadata.Select(pair => pair.Key).ShouldBe([
            "PANiXiDA.Core.Application.ReadModelSource.v1:T:A.Container.Item",
            "PANiXiDA.Core.Application.ReadModelSource.v1:T:A.Item",
            "PANiXiDA.Core.Application.ReadModelSource.v1:T:B.Item"
        ]);
    }

    [Fact(DisplayName = "An incremental file move changes the reference even with identical source text")]
    public void FileMove()
    {
        var compilation = Create((Project + "Items/Read/List/Item.cs", Model));
        var tree = compilation.SyntaxTrees.Single();
        var moved = compilation.ReplaceSyntaxTree(tree, tree.WithFilePath(Project + "Items/Read/Details/Item.cs"));
        var cancellation = TestContext.Current.CancellationToken;
        var driver = Driver(Project).RunGeneratorsAndUpdateCompilation(compilation, out var before, out _, cancellation);

        driver.RunGeneratorsAndUpdateCompilation(moved, out var after, out _, cancellation);

        ReadReference(before).ShouldBe([(Key, "Items/List")]);
        ReadReference(after).ShouldBe([(Key, "Items/Details")]);
    }

    [Fact(DisplayName = "Unrelated consumers, excluded sources and foreign markers produce no metadata")]
    public void UnrelatedInputs()
    {
        var application = Create((Project + "Items/Read/List/Item.cs", Model));
        var missingContract = application.RemoveReferences(application.References.Where(reference =>
            Path.GetFileName(reference.Display) == "PANiXiDA.Core.Application.dll"));
        var unrelated = Create(("Other.cs", "internal sealed class Other;"));
        var excluded = Create((Project + "Generated/Item.cs", Model));
        var foreign = Create(("Fake.cs", """
            namespace PANiXiDA.Core.Application.Querying;
            public interface IReadModel;
            public record Item : IReadModel;
            """));

        foreach (var input in new[] { application.WithAssemblyName("Example.Infrastructure"), unrelated, excluded, foreign, missingContract })
        {
            Generate(input, Project).SyntaxTrees.Count().ShouldBe(1);
        }
    }

    private static CSharpCompilation Create(params (string Path, string Source)[] files) =>
        CSharpCompilation.Create("Example.Application", files.Select(file => CSharpSyntaxTree.ParseText(file.Source,
            path: file.Path, cancellationToken: TestContext.Current.CancellationToken)), References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

    private static CSharpGeneratorDriver Driver(string? directory) =>
        CSharpGeneratorDriver.Create([new ReadModelSourceGenerator().AsSourceGenerator()], optionsProvider: new Options(directory));

    private static Compilation Generate(Compilation input, string? directory)
    {
        Driver(directory).RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics, TestContext.Current.CancellationToken);
        diagnostics.ShouldBeEmpty();
        return output;
    }

    private static (string Key, string Value)[] ReadReference(Compilation output)
    {
        using var stream = new MemoryStream();
        var result = output.Emit(stream, options: new EmitOptions(metadataOnly: true, includePrivateMembers: false),
            cancellationToken: TestContext.Current.CancellationToken);
        result.Success.ShouldBeTrue(string.Join(Environment.NewLine, result.Diagnostics));
        var reference = MetadataReference.CreateFromImage(stream.ToArray());
        var consumer = CSharpCompilation.Create("Example.Infrastructure", references: References.Add(reference));
        var assembly = (IAssemblySymbol)consumer.GetAssemblyOrModuleSymbol(reference)!;
        return [.. assembly.GetAttributes()
            .Where(attribute => attribute.AttributeClass?.ToDisplayString() == "System.Reflection.AssemblyMetadataAttribute")
            .Select(attribute => ((string)attribute.ConstructorArguments[0].Value!, (string)attribute.ConstructorArguments[1].Value!))];
    }

    private sealed class Options(string? project) : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions { get; } = new Properties(project);
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => GlobalOptions;
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => GlobalOptions;
    }

    private sealed class Properties(string? project) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, out string value)
        {
            value = project!;
            return key == "build_property.ProjectDir" && project is not null;
        }
    }
}
