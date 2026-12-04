using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

using PANiXiDA.Core.Application.Shared;

namespace PANiXiDA.Core.Application.Analyzers.Architecture;

public sealed partial class ApplicationArchitectureAnalyzer
{
    private sealed partial class Conventions
    {
        private void AnalyzeInjectedRepositories(SymbolAnalysisContext context, INamedTypeSymbol type)
        {
            foreach (var parameter in type.InstanceConstructors.SelectMany(constructor => constructor.Parameters))
            {
                if (ApplicationSymbolFacts.Implements(parameter.Type, _symbols.ReadRepository)
                    && ApplicationConventions.RepositoryParameterName(parameter.Type) is { } expected && expected != parameter.Name
                    && SourceLocation(parameter) is { } parameterLocation)
                {
                    ReportFix(context, ApplicationRules.InjectedRepositoryName, parameterLocation, expected, null,
                        parameter.Name, parameter.Type, expected);
                }
            }
        }

        private void AnalyzeRepository(SymbolAnalysisContext context, INamedTypeSymbol type, Location location,
            INamedTypeSymbol[] repositories)
        {
            var identifiers = repositories.Select(repository => repository.TypeArguments[0]).ToArray();
            foreach (var repository in repositories)
            {
                var identifier = repository.TypeArguments[0];
                if (identifier.TypeKind != TypeKind.Error && !_readSide.IsRepositoryIdentifier(identifier))
                {
                    Report(context, ApplicationRules.RepositoryIdentifier,
                        GetTypeArgumentLocation(context, type, repository, 0) ?? location, type, identifier);
                }
            }

            AnalyzeRepositoryMembers(context, type, location, identifiers);
            AnalyzeRepositoryPlacement(context, type, location);
        }

        private void AnalyzeRepositoryMembers(SymbolAnalysisContext context, INamedTypeSymbol type, Location location,
            ITypeSymbol[] identifiers)
        {
            foreach (var member in GetRepositoryMembers(type))
            {
                if (member is IMethodSymbol method)
                {
                    AnalyzeRepositoryParameters(context, method, method.Parameters, location);
                    AnalyzeRepositoryResult(context, method, method.ReturnType, identifiers, location);
                    continue;
                }

                var property = (IPropertySymbol)member;
                var propertyLocation = RepositoryMemberTypeLocation(context, property) ?? location;
                AnalyzeRepositoryParameters(context, property, property.Parameters, propertyLocation);
                if (property.SetMethod is { DeclaredAccessibility: Accessibility.Public } setter)
                {
                    AnalyzeRepositoryParameters(context, property, [setter.Parameters.Last()], propertyLocation);
                    AnalyzeRepositoryResult(context, setter, setter.ReturnType, identifiers, propertyLocation);
                }

                if (property.GetMethod?.DeclaredAccessibility == Accessibility.Public)
                {
                    AnalyzeRepositoryResult(context, property, property.Type, identifiers, propertyLocation);
                }
            }
        }

        private void AnalyzeRepositoryParameters(SymbolAnalysisContext context, ISymbol member,
            IEnumerable<IParameterSymbol> parameters, Location location)
        {
            foreach (var parameter in parameters)
            {
                if (_readSide.InvalidInput(parameter.Type, context.CancellationToken) is { } invalid)
                {
                    Report(context, ApplicationRules.RepositoryInput, LocalLocation(context.Compilation, parameter) ?? location,
                        parameter.Name, member, invalid);
                }
            }
        }

        private void AnalyzeRepositoryResult(SymbolAnalysisContext context, ISymbol member, ITypeSymbol result,
            IReadOnlyList<ITypeSymbol> identifiers, Location location)
        {
            if (_readSide.InvalidRepositoryResult(result, identifiers, context.CancellationToken) is { } invalid)
            {
                Report(context, ApplicationRules.RepositoryResult, RepositoryMemberTypeLocation(context, member) ?? location,
                    member, invalid, result);
            }
        }

        private static Location? RepositoryMemberTypeLocation(SymbolAnalysisContext context, ISymbol member)
        {
            var reference = member.DeclaringSyntaxReferences.FirstOrDefault(candidate =>
                context.Compilation.ContainsSyntaxTree(candidate.SyntaxTree));
            return reference?.GetSyntax(context.CancellationToken) switch
            {
                MethodDeclarationSyntax method => method.ReturnType.GetLocation(),
                BasePropertyDeclarationSyntax property => property.Type.GetLocation(),
                _ => LocalLocation(context.Compilation, member)
            };
        }

        private IEnumerable<ISymbol> GetRepositoryMembers(INamedTypeSymbol repository)
        {
            return repository.AllInterfaces.Where(contract => !ApplicationSymbolFacts.Same(contract.OriginalDefinition, _symbols.ReadRepository))
                .Append(repository).SelectMany(contract => contract.GetMembers())
                .Where(member => member.DeclaredAccessibility == Accessibility.Public && !member.IsStatic
                    && member is IMethodSymbol { MethodKind: MethodKind.Ordinary or MethodKind.EventAdd or MethodKind.EventRemove }
                        or IPropertySymbol)
                .Distinct(SymbolEqualityComparer.Default);
        }
    }
}
