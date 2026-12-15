using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace PANiXiDA.Core.Application.Analyzers.Architecture;

public sealed partial class ApplicationArchitectureAnalyzer
{
    private sealed class UseCaseParticipants
    {
        private readonly CSharpCompilation _compilation;
        private readonly Dictionary<ITypeSymbol, List<Participant>> _handlers = new(SymbolEqualityComparer.Default);
        private readonly Dictionary<ITypeSymbol, List<Participant>> _validators = new(SymbolEqualityComparer.Default);
        private readonly Dictionary<ITypeSymbol, List<Participant>> _sliceValidators = new(SymbolEqualityComparer.Default);

        internal UseCaseParticipants(CSharpCompilation compilation, IEnumerable<INamedTypeSymbol> types, ApplicationSymbols symbols)
        {
            _compilation = compilation;
            foreach (var type in types)
            {
                IndexContracts(_handlers, type, symbols.RequestHandlers(type));
                if (ApplicationSymbols.IsConcreteClass(type))
                {
                    IndexContracts(_validators, type, ApplicationSymbols.Contracts(type, symbols.Validator));
                }

                if (symbols.SliceValidatorRequest(type) is { } request)
                {
                    Index(_sliceValidators, type, request);
                }
            }
        }

        internal (bool UsesAbstractOrOpenTypes, INamedTypeSymbol[] Handlers, INamedTypeSymbol[] Validators) ForSlice(
            INamedTypeSymbol request, ApplicationSymbols symbols)
        {
            var handlers = Find(_handlers, request);
            var sliceValidators = Find(_sliceValidators, request);
            var localHandlers = handlers.Where(HasNamespace).ToArray();
            var localValidators = sliceValidators.Where(HasNamespace).ToArray();
            var isAbstractOrOpen = IsAbstractOrOpen;
            if (IsAbstractOrOpen(request) || localHandlers.Any(isAbstractOrOpen) || localValidators.Any(isAbstractOrOpen))
            {
                return (true, localHandlers, localValidators);
            }

            return (false, handlers.Where(ApplicationSymbols.IsConcreteClass).ToArray(),
                Validators(request).Where(type => symbols.SliceValidatorRequest(type) is not null).ToArray());
        }

        internal INamedTypeSymbol[] Validators(ITypeSymbol request)
        {
            return Find(_validators, request);
        }

        internal bool HasOpenRequestValidator(ITypeSymbol request, ApplicationSymbols symbols)
        {
            return _validators.Where(entry => entry.Key is ITypeParameterSymbol
                    || SymbolEqualityComparer.Default.Equals(entry.Key, request.OriginalDefinition))
                .SelectMany(entry => entry.Value)
                .Any(participant => !participant.Type.ContainingNamespace.IsGlobalNamespace
                    && !symbols.IsSortingValidator(participant.Type)
                    && RequestTypeMatcher.MatchesOpen(_compilation, participant.Type, participant.Request, request));
        }

        private INamedTypeSymbol[] Find(Dictionary<ITypeSymbol, List<Participant>> index, ITypeSymbol request)
        {
            if (!index.TryGetValue(request.OriginalDefinition, out var participants))
            {
                return [];
            }

            return
            [
                .. participants.Where(participant => RequestTypeMatcher.Matches(_compilation, participant.Request, request))
                    .Select(participant => participant.Type).Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default)
            ];
        }

        private static bool HasNamespace(INamedTypeSymbol type)
        {
            return !type.ContainingNamespace.IsGlobalNamespace;
        }

        private static bool IsAbstractOrOpen(INamedTypeSymbol type)
        {
            return type.IsAbstract || type.TypeKind == TypeKind.Interface || RequestTypeMatcher.HasUnboundParameters(type);
        }

        private static void IndexContracts(Dictionary<ITypeSymbol, List<Participant>> index, INamedTypeSymbol type,
            IEnumerable<INamedTypeSymbol> contracts)
        {
            foreach (var request in contracts.Select(contract => contract.TypeArguments[0]).Distinct<ITypeSymbol>(SymbolEqualityComparer.Default))
            {
                Index(index, type, request);
            }
        }

        private static void Index(Dictionary<ITypeSymbol, List<Participant>> index, INamedTypeSymbol type, ITypeSymbol request)
        {
            var definition = request.OriginalDefinition;
            if (!index.TryGetValue(definition, out var participants))
            {
                participants = [];
                index.Add(definition, participants);
            }

            participants.Add(new Participant(request, type));
        }

        private sealed class Participant(ITypeSymbol request, INamedTypeSymbol type)
        {
            internal ITypeSymbol Request { get; } = request;
            internal INamedTypeSymbol Type { get; } = type;
        }
    }
}
