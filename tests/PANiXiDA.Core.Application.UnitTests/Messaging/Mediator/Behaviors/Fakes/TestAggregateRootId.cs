using PANiXiDA.Core.Domain.Identifiers;

namespace PANiXiDA.Core.Application.UnitTests.Messaging.Mediator.Behaviors.Fakes;

internal readonly record struct TestAggregateRootId : IStronglyTypedId
{
    private TestAggregateRootId(Guid value)
    {
        Value = value;
    }

    public Guid Value { get; }

    public static TestAggregateRootId New()
    {
        return new TestAggregateRootId(Guid.NewGuid());
    }
}
