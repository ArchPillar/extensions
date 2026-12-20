namespace ArchPillar.Extensions.Commands.Internal;

public class CommandRegistryTests
{
    [Fact]
    public void TryGet_FirstCall_LooksUpTheRegistrationThenCachesIt()
    {
        List<CommandRegistration> registrations = [];
        var registry = new CommandRegistry(registrations, []);

        // Added after the registry was built: only a lookup at the first call finds it.
        var registered = new CommandHandlerRegistration<CancelOrder>();
        registrations.Add(registered);

        registry.TryGet(typeof(CancelOrder), out CommandRegistration? first);

        // A later registration wins a fresh lookup, so finding the first again means the result was cached.
        registrations.Add(new CommandHandlerRegistration<CancelOrder>());
        registry.TryGet(typeof(CancelOrder), out CommandRegistration? second);

        Assert.Same(registered, first);
        Assert.Same(registered, second);
    }
}
