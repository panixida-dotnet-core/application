using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

using PANiXiDA.Core.Application.Analyzers.Architecture;
using PANiXiDA.Core.Application.Analyzers.UnitTests.Workspace;

namespace PANiXiDA.Core.Application.Analyzers.UnitTests.Architecture.ReadContracts;

public sealed class ReadSideContractsTests
{
    [Fact(DisplayName = "Core type exceptions require a resolved Core Application marker")]
    public async Task InvalidType_WhenTheCoreAssemblyIsUnresolved_RejectsUnknownApplicationTypes()
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "CoreMarker.cs", """
            namespace PANiXiDA.Core.Application.Querying;
            public sealed class CoreMarker;
            """);
        var references = document.Project.MetadataReferences
            .Where(reference => Path.GetFileName(reference.Display) != "PANiXiDA.Core.Application.dll");
        var compilation = await document.Project.WithMetadataReferences(references)
            .GetCompilationAsync(ApplicationWorkspace.CancellationToken);
        var type = compilation!.GetTypeByMetadataName("PANiXiDA.Core.Application.Querying.CoreMarker")!;
        var contracts = new ReadSideContracts(compilation, new ApplicationSymbols(compilation));

        contracts.InvalidInput(type, ApplicationWorkspace.CancellationToken).ShouldBe(type);
        contracts.InvalidQueryResult(type, ApplicationWorkspace.CancellationToken).ShouldBe(type);
    }

    [Fact(DisplayName = "A repository result cannot use a nonprimitive identifier as a result exception")]
    public async Task InvalidRepositoryResult_WhenIdentifierIsNotPrimitive_StillRejectsIt()
    {
        var sample = await GetTypesAsync("public class Sample { public System.Uri Value; }");
        var contracts = new ReadSideContracts(sample.Compilation, new ApplicationSymbols(sample.Compilation));

        var invalid = contracts.InvalidRepositoryResult(sample.Type, [sample.Type], ApplicationWorkspace.CancellationToken);

        SymbolEqualityComparer.Default.Equals(invalid, sample.Type).ShouldBeTrue();
    }

    [Theory(DisplayName = "Stateless contracts from Core Application are only allowed in Querying")]
    [InlineData("PANiXiDA.Core.Application.Querying", true)]
    [InlineData("PANiXiDA.Core.Application.Querying.Extensions", true)]
    [InlineData("PANiXiDA.Core.Application.Persistence", false)]
    public async Task InvalidInput_WhenCheckingStatelessCoreTypes_RequiresTheQueryingNamespace(string names, bool allowed)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("PANiXiDA.Core.Application");
        var document = workspace.AddDocument(project, "Core.cs", $$"""
            namespace PANiXiDA.Core.Application.Querying { public interface IReadModel; }
            namespace {{names}} { public sealed class CoreMarker; }
            """);
        var references = document.Project.MetadataReferences
            .Where(reference => Path.GetFileName(reference.Display) != "PANiXiDA.Core.Application.dll");
        var compilation = await document.Project.WithMetadataReferences(references)
            .GetCompilationAsync(ApplicationWorkspace.CancellationToken);
        var type = compilation!.GetTypeByMetadataName(names + ".CoreMarker")!;
        var contracts = new ReadSideContracts(compilation, new ApplicationSymbols(compilation));

        var invalidType = contracts.InvalidInput(type, ApplicationWorkspace.CancellationToken);

        (invalidType is null).ShouldBe(allowed);
    }

    [Fact(DisplayName = "Unresolved result types are ignored until the compiler can bind their symbols")]
    public async Task InvalidQueryResult_WhenTypeIsUnresolved_WaitsForCompilation()
    {
        var sample = await GetTypesAsync("public class Sample { public Unknown Value; }", allowUnresolvedType: true);
        var contracts = new ReadSideContracts(sample.Compilation, new ApplicationSymbols(sample.Compilation));

        var invalid = contracts.InvalidQueryResult(sample.Type, ApplicationWorkspace.CancellationToken);

        sample.Type.TypeKind.ShouldBe(TypeKind.Error);
        invalid.ShouldBeNull();
    }

    [Theory(DisplayName = "Repository inputs distinguish stateless infrastructure contracts from Application query markers")]
    [InlineData("PANiXiDA.Core.Application.Querying.Filtering.IFilter", true)]
    [InlineData("PANiXiDA.Core.Application.Messaging.Mediator.Contracts.IRequest<PANiXiDA.Core.ResultPattern.Result>", false)]
    [InlineData("System.Collections.Generic.IEnumerable<int>", true)]
    [InlineData("System.Collections.Generic.IEnumerable<System.Uri>", false)]
    [InlineData("int*", true)]
    [InlineData("System.Guid*", true)]
    [InlineData("System.Uri", false)]
    [InlineData("nuint", true)]
    [InlineData("bool", true)]
    [InlineData("char", true)]
    [InlineData("decimal", true)]
    [InlineData("System.DateTime", true)]
    [InlineData("Accepted", true)]
    [InlineData("nint", true)]
    [InlineData("EmptyInput", false)]
    public async Task InvalidInput_WhenParameterHasNoPublicState_ChecksItsElementOrContract(string parameterType, bool allowed)
    {
        var sample = await GetTypesAsync($$"""
            public sealed class EmptyInput;
            public enum Accepted { Item }
            public unsafe class Sample
            {
                public {{parameterType}} Value;
            }
            """);
        var contracts = new ReadSideContracts(sample.Compilation, new ApplicationSymbols(sample.Compilation));

        var invalidType = contracts.InvalidInput(sample.Type, ApplicationWorkspace.CancellationToken);

        (invalidType is null).ShouldBe(allowed);
    }

    [Theory(DisplayName = "Repository results accept the declared identifier through an enumerable or task")]
    [InlineData("System.Guid", true)]
    [InlineData("System.Collections.Generic.IEnumerable<System.Guid>", true)]
    [InlineData("System.Threading.Tasks.Task<System.Collections.Generic.IEnumerable<System.Guid>>", true)]
    [InlineData("System.Collections.Generic.IEnumerable<long>", false)]
    [InlineData("System.Threading.Tasks.ValueTask<System.Guid>", false)]
    [InlineData("System.Threading.Tasks.Task<bool>", true)]
    [InlineData("System.Guid", false, true)]
    public async Task InvalidRepositoryResult_WhenResultUsesAnIdentifier_VerifiesEveryResultElement(string resultType,
        bool allowed, bool hasNoIdentifier = false)
    {
        var sample = await GetTypesAsync($$"""
            public class Sample
            {
                public {{resultType}} Value;
            }
            """);
        var contracts = new ReadSideContracts(sample.Compilation, new ApplicationSymbols(sample.Compilation));
        var id = sample.Compilation.GetTypeByMetadataName("System.Guid")!;

        var invalidType = contracts.InvalidRepositoryResult(sample.Type, hasNoIdentifier ? [] : [id],
            ApplicationWorkspace.CancellationToken);

        (invalidType is null).ShouldBe(allowed);
    }

    [Theory(DisplayName = "Recursive result types terminate when collection elements repeat or expand")]
    [InlineData("Chain<int>", false, true)]
    [InlineData("Repeated", false, true)]
    [InlineData("string[]", false, true)]
    [InlineData("Chain<int>", true, true)]
    [InlineData("Repeated", true, false)]
    public async Task InvalidType_WhenCollectionRecurses_ReportsTheUnsupportedElement(string typeName,
        bool isInput, bool invalid)
    {
        var sample = await GetTypesAsync($$"""
            using System;
            using System.Collections;
            using System.Collections.Generic;
            public sealed class Repeated : IEnumerable<Repeated>
            {
                public IEnumerator<Repeated> GetEnumerator() => throw new NotSupportedException();
                IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
            }
            public sealed class Chain<T> : IEnumerable<Chain<List<T>>>
            {
                public IEnumerator<Chain<List<T>>> GetEnumerator() => throw new NotSupportedException();
                IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
            }
            public class Sample
            {
                public {{typeName}} Value;
            }
            """);
        var contracts = new ReadSideContracts(sample.Compilation, new ApplicationSymbols(sample.Compilation));

        var result = isInput
            ? contracts.InvalidInput(sample.Type, ApplicationWorkspace.CancellationToken)
            : contracts.InvalidQueryResult(sample.Type, ApplicationWorkspace.CancellationToken);

        (result is not null).ShouldBe(invalid);
    }

    private static async Task<(Compilation Compilation, ITypeSymbol Type)> GetTypesAsync(string source, bool allowUnresolvedType = false)
    {
        using var workspace = new ApplicationWorkspace();
        var project = workspace.AddProject("Example.Application");
        var document = workspace.AddDocument(project, "Sample.cs", source);
        var options = ((CSharpCompilationOptions)document.Project.CompilationOptions!).WithAllowUnsafe(true);
        var compilation = await document.Project.WithCompilationOptions(options)
            .GetCompilationAsync(ApplicationWorkspace.CancellationToken);
        if (!allowUnresolvedType)
        {
            compilation!.GetDiagnostics(ApplicationWorkspace.CancellationToken)
                .ShouldNotContain(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        }
        var sample = compilation!.GetTypeByMetadataName("Sample")!;
        var member = sample.GetMembers("Value").OfType<IFieldSymbol>().ShouldHaveSingleItem();
        return (compilation, member.Type);
    }
}
