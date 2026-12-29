using Microsoft.CodeAnalysis;

using PANiXiDA.Core.Application.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Architecture;

public sealed partial class ApplicationArchitectureAnalyzerTests
{
    private const string ModelLayoutId = "PAPPLICATION010";
    private const string ModelName = "SampleReadModel";
    private const string ModelDeclaration = $"public sealed partial record {ModelName} : PANiXiDA.Core.Application.Querying.IReadModel;";
    private const string ModelPart = $"public sealed partial record {ModelName};";

    [Theory(DisplayName = "Every authored read model part follows its namespace folders")]
    [InlineData("Things/Read/Get/Nested", true)]
    [InlineData("Things/Read/Get", false)]
    [InlineData("Things/Read/Other/Nested", false)]
    [InlineData("things/Read/Get/Nested", false)]
    public async Task Analyze_ReportsEachMisplacedReadModelPart_When_ThePrimaryFileMatches(string partFolder, bool matches)
    {
        const string modelFolder = "Things/Read/Get/Nested";
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        AddModelPart(workspace, project, modelFolder, $"{modelFolder}/{ModelName}.cs", ModelDeclaration);
        var first = AddModelPart(workspace, project, modelFolder, $"{partFolder}/First.Part.cs", ModelPart);
        var second = AddModelPart(workspace, project, modelFolder, $"{partFolder}/Second.Part.cs", ModelPart);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(second.Project);

        string[] expected = matches ? [] : [first.FilePath!, second.FilePath!];
        diagnostics.ShouldAllBe(diagnostic => diagnostic.Id == ModelLayoutId);
        diagnostics.Select(diagnostic => diagnostic.Location.SourceTree!.FilePath).Order()
            .ShouldBe(expected);
    }

    [Fact(DisplayName = "A linked read model part is validated against its physical path")]
    public async Task Analyze_ReportsLinkedReadModelPart_When_ItsPhysicalPathIsOutsideTheProject()
    {
        const string folder = "Things/Read/Get";
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        AddModelPart(workspace, project, folder, $"{folder}/{ModelName}.cs", ModelDeclaration);
        var part = AddModelPart(workspace, project, folder, $"{folder}/Linked.Part.cs", ModelPart);
        var externalPath = Path.Combine(Path.GetTempPath(), "Linked", "Linked.Part.cs");
        var solution = part.Project.Solution.WithDocumentFilePath(part.Id, externalPath);

        var diagnostic = (await ApplicationWorkspace.DiagnosticsAsync(solution.GetProject(project.Id)!)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe(ModelLayoutId);
        diagnostic.Location.SourceTree!.FilePath.ShouldBe(externalPath);
    }

    [Theory(DisplayName = "Read model partials preserve the allowed operation and common layouts")]
    [InlineData("Things/Write/Change")]
    [InlineData("Things/Recurring/Process")]
    [InlineData("Things/Deferred/Confirm")]
    [InlineData("Things/Common/ReadModels/Nested")]
    public async Task Analyze_AcceptsAuthoredReadModelParts_When_TheNamespaceAndFolderMatch(string folder)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        AddModelPart(workspace, project, folder, $"{folder}/{ModelName}.cs", ModelDeclaration);
        var part = AddModelPart(workspace, project, folder, $"{folder}/Details.Part.cs", ModelPart);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(part.Project);

        diagnostics.ShouldBeEmpty();
    }

    [Theory(DisplayName = "Generated read model parts contribute the contract without imposing file placement")]
    [InlineData("Generated.g.cs", "", true)]
    [InlineData("Generated.g.cs", "", false)]
    [InlineData("Generated.cs", "[System.CodeDom.Compiler.GeneratedCode(\"Test\", \"1\")]", false)]
    public async Task Analyze_ChecksOnlyAuthoredReadModelPaths_When_TheGeneratedPartDeclaresTheContract(string fileName, string attribute, bool matches)
    {
        const string folder = "Things/Common/ReadModels";
        const string otherFolder = "Things/Read/Get";
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        AddModelPart(workspace, project, folder, $"{otherFolder}/{fileName}", $"{attribute}\n{ModelDeclaration}");
        AddModelPart(workspace, project, folder, $"{folder}/{ModelName}.cs", ModelPart);
        var part = AddModelPart(workspace, project, folder, $"{(matches ? folder : otherFolder)}/Details.Part.cs", ModelPart);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(part.Project);

        if (matches)
        {
            diagnostics.ShouldBeEmpty();
        }
        else
        {
            var diagnostic = diagnostics.ShouldHaveSingleItem();
            diagnostic.Id.ShouldBe(ModelLayoutId);
            diagnostic.Location.SourceTree!.FilePath.ShouldBe(part.FilePath);
        }
    }

    [Fact(DisplayName = "A read model still needs a file matching the type name")]
    public async Task Analyze_ReportsMissingCanonicalFile_When_ReadModelPartFoldersMatch()
    {
        const string folder = "Things/Read/Get";
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        AddModelPart(workspace, project, folder, $"{folder}/Primary.Part.cs", ModelDeclaration);
        var part = AddModelPart(workspace, project, folder, $"{folder}/Details.Part.cs", ModelPart);

        var diagnostic = (await ApplicationWorkspace.DiagnosticsAsync(part.Project)).ShouldHaveSingleItem();

        diagnostic.Id.ShouldBe(ModelLayoutId);
    }

    [Theory(DisplayName = "Physical read model layout checks require an authored declaration")]
    [InlineData("SampleReadModel.cs", false)]
    [InlineData("SampleReadModel.g.cs", true)]
    public async Task Analyze_ChecksForeignReadModelNamespace_When_TheDeclarationIsAuthored(string fileName, bool generated)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, $"Things/Read/Get/{fileName}", $"namespace Other.Application;\n{ModelDeclaration}");

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(document.Project);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(generated ? [] : [ModelLayoutId]);
    }

    [Theory(DisplayName = "Without ProjectDir only the read model namespace can be validated")]
    [InlineData("Things/Read/Get", true)]
    [InlineData("Things/Common/Other", false)]
    public async Task Analyze_ChecksReadModelNamespace_When_ProjectDirectoryIsUnavailable(string folder, bool valid)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        AddModelPart(workspace, project, folder, $"{folder}/{ModelName}.cs", ModelDeclaration);
        var part = AddModelPart(workspace, project, folder, "Other/Details.Part.cs", ModelPart);
        var withoutProjectDirectory = part.Project.RemoveAnalyzerConfigDocument(part.Project.AnalyzerConfigDocuments.Single().Id);

        var diagnostics = await ApplicationWorkspace.DiagnosticsAsync(withoutProjectDirectory);

        diagnostics.Select(diagnostic => diagnostic.Id).ShouldBe(valid ? [] : [ModelLayoutId]);
    }

    private static Document AddModelPart(ApplicationWorkspace workspace, Project project, string folder, string path, string part)
    {
        return workspace.AddDocument(project, path, $"namespace {project.Name}.{folder.Replace('/', '.')};\n{part}");
    }
}
