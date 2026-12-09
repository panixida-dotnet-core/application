using PANiXiDA.Core.Domain.AggregateRoots;

namespace PANiXiDA.Core.Application.UnitTests.Messaging.Mediator.Behaviors.Fakes;

internal sealed class TestAggregateRoot(TestAggregateRootId id) : AggregateRoot<TestAggregateRootId>(id)
{
    public TestDomainEvent Raise()
    {
        var domainEvent = new TestDomainEvent();
        AddDomainEvent(domainEvent);
        return domainEvent;
    }
}
