using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Shared;

using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination;

internal sealed partial class PageState
{
    private readonly Dictionary<(object Receiver, ISymbol Member), Origins> fields = [];

    private bool StoresInputs(ITypeSymbol type)
    {
        return type.GetMembers().OfType<IFieldSymbol>()
            .Any(field => !field.IsStatic && ApplicationSymbolFacts.Same(field.Type, expected));
    }

    private bool IsStorageProperty(IPropertyReferenceOperation property)
    {
        var type = property.Property.ContainingType;
        return !type.IsAnonymousType && !PageSources.IsQuery(type, query)
            && ApplicationSymbolFacts.Same(property.Type, expected)
            && type.GetMembers().OfType<IFieldSymbol>().Any(field => SymbolEqualityComparer.Default.Equals(field.AssociatedSymbol, property.Property));
    }

    private static Origins Receivers(IMemberReferenceOperation member, Origins? source)
    {
        if (source is not null)
        {
            return source;
        }

        return member.Instance is null or IInstanceReferenceOperation ? Origins.Empty.Add(member.Member) : Origins.Empty;
    }

    private static int MemberIndex(IMemberReferenceOperation member)
    {
        return member.Member.ContainingType.GetMembers().TakeWhile(symbol =>
            !SymbolEqualityComparer.Default.Equals(symbol, member.Member)).Count();
    }

    private Origins? ReadField(IMemberReferenceOperation member, Origins? source)
    {
        if (member.Instance is not null && member.Instance.Type!.IsValueType)
        {
            return tuples.Get(source, MemberIndex(member));
        }

        var values = Receivers(member, source).Select(receiver => fields.TryGetValue((receiver, member.Member), out var value) ? value : null);
        return MergeValues(values.DefaultIfEmpty());
    }

    private void WriteField(IMemberReferenceOperation member, Origins? value)
    {
        var source = Origin(member.Instance);
        if (member.Instance is not null && member.Instance.Type!.IsValueType)
        {
            Write(member.Instance, tuples.Set(source, MemberIndex(member), value));
            return;
        }

        var receivers = Receivers(member, source);
        foreach (var receiver in receivers)
        {
            var key = (receiver, member.Member);
            if (receivers.Count == 1 || value is null)
            {
                Set(fields, key, value);
            }
            else if (fields.TryGetValue(key, out var previous))
            {
                fields[key] = previous.Union(value);
            }
        }
    }
}
