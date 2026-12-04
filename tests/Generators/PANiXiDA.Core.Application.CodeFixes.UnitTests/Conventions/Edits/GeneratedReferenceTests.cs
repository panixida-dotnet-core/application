using System.Reflection;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Application.CodeFixes.Conventions.Edits;
using PANiXiDA.Core.Application.CodeFixes.UnitTests.Workspace;

namespace PANiXiDA.Core.Application.CodeFixes.UnitTests.Conventions.Edits;

public sealed class GeneratedReferenceTests
{
    [Fact(DisplayName = "Repository and namespace edits preserve generated references")]
    public async Task Track_WhenReferencesComeFromAGenerator_DoesNotEditGeneratedDocuments()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Repository.cs", """
            namespace Example.Application;
            public interface IPeopleReadRepository;
            public sealed class Consumer(IPeopleReadRepository personReadRepository)
            {
                public object Repository { get; } = personReadRepository;
            }
            """);
        using var generator = new GeneratorFixture(document.Project, """
            namespace Example.Application;
            public sealed class GeneratedConsumer(global::Example.Application.IPeopleReadRepository personReadRepository)
            {
                public object Repository { get; } = personReadRepository;
            }
            """);
        var withGenerator = document.Project.AddAnalyzerReference(generator.Reference).GetDocument(document.Id)!;
        var annotation = new SyntaxAnnotation();
        var root = (await withGenerator.GetSyntaxRootAsync(ApplicationWorkspace.CancellationToken))!;
        var declaration = root.DescendantNodes().OfType<InterfaceDeclarationSyntax>().ShouldHaveSingleItem();
        var tracked = withGenerator.WithSyntaxRoot(root.ReplaceNode(declaration, declaration.WithAdditionalAnnotations(annotation)));
        var compilation = await tracked.Project.GetCompilationAsync(ApplicationWorkspace.CancellationToken);
        var repository = compilation!.GetTypeByMetadataName("Example.Application.IPeopleReadRepository")!;

        var references = await NamespaceReferenceEdits.TrackAsync(tracked.Project.Solution, repository,
            ApplicationWorkspace.CancellationToken);
        var renamed = await ConventionEdits.RenameRepositoryParametersAsync(tracked, annotation,
            "personReadRepository", ApplicationWorkspace.CancellationToken);

        references.Solution.ShouldBeSameAs(tracked.Project.Solution);
        renamed.ShouldNotBeNull();
        (await ApplicationWorkspace.TextAsync(renamed, document)).ShouldContain("IPeopleReadRepository peopleReadRepository");
        var generated = (await renamed.GetProject(project.Id)!.GetSourceGeneratedDocumentsAsync(ApplicationWorkspace.CancellationToken))
            .ShouldHaveSingleItem();
        (await generated.GetTextAsync(ApplicationWorkspace.CancellationToken)).ToString().ShouldContain("personReadRepository");
    }

    private sealed class GeneratorFixture : IAnalyzerAssemblyLoader, IDisposable
    {
        private readonly string _path = Path.Combine(Path.GetTempPath(), $"ApplicationGenerator-{Guid.NewGuid():N}.dll");

        internal GeneratorFixture(Project project, string code)
        {
            var source = $$"""
                using Microsoft.CodeAnalysis;

                [Generator]
                public sealed class FixtureGenerator : IIncrementalGenerator
                {
                    public void Initialize(IncrementalGeneratorInitializationContext context)
                    {
                        context.RegisterPostInitializationOutput(static output =>
                            output.AddSource("Fixture.g.cs", {{SymbolDisplay.FormatLiteral(code, quote: true)}}));
                    }
                }
                """;
            var tree = CSharpSyntaxTree.ParseText(source, cancellationToken: ApplicationWorkspace.CancellationToken);
            var compilation = CSharpCompilation.Create("ApplicationTestGenerator", [tree], project.MetadataReferences,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            using var image = new MemoryStream();
            var emitted = compilation.Emit(image, cancellationToken: ApplicationWorkspace.CancellationToken);
            emitted.Success.ShouldBeTrue(string.Join(Environment.NewLine, emitted.Diagnostics));
            File.WriteAllBytes(_path, image.ToArray());
            Reference = new AnalyzerFileReference(_path, this);
        }

        internal AnalyzerFileReference Reference { get; }

        public void AddDependencyLocation(string fullPath)
        {
        }

        public Assembly LoadFromPath(string fullPath) => Assembly.Load(File.ReadAllBytes(fullPath));

        public void Dispose() => File.Delete(_path);
    }
}
