using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

using PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Contracts;
using PANiXiDA.Core.Application.Shared;

using FieldSlot = (object Receiver, Microsoft.CodeAnalysis.ISymbol Member);
using Origins = System.Collections.Immutable.ImmutableHashSet<object>;

namespace PANiXiDA.Core.Application.Analyzers.Querying.Pagination.Flow;

internal sealed partial class PageState
{
    private readonly Dictionary<FieldSlot, Origins> fields = [];

    private bool StoresInputs(ITypeSymbol type)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            if (current.GetMembers().OfType<IFieldSymbol>().Any(field => !field.IsStatic && ApplicationSymbolFacts.Same(field.Type, expected)))
            {
                return true;
            }
        }

        return false;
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

    private static Origins FieldTargets(IMemberReferenceOperation member, Origins? source)
    {
        return Origins.Empty.Union(Receivers(member, source).Select(receiver => (object)new FieldSlot(receiver, member.Member)));
    }

    private Origins? ReadFieldSlot(FieldSlot slot) => fields.TryGetValue(slot, out var value) ? value : null;

    private Origins? ReadField(IMemberReferenceOperation member, Origins? source)
    {
        if (member.Instance is not null && member.Instance.Type!.IsValueType)
        {
            return tuples.Get(source, MemberIndex(member));
        }

        var values = FieldTargets(member, source).OfType<FieldSlot>().Select(ReadFieldSlot);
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

        WriteFields(FieldTargets(member, source), value);
    }

    private void WriteFields(Origins targets, Origins? value)
    {
        foreach (var key in targets.OfType<FieldSlot>())
        {
            if (targets.Count == 1 || value is null)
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
