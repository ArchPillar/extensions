using System.Reflection;

namespace ArchPillar.Extensions.Commands;

public class ICommandTests
{
    // A covariant TResult would let SendAsync<object>(command) compile for an
    // ICommand<string>: the handler would run, a wrapping transaction commit,
    // and only then the dispatcher throw while changing the result's type.
    [Fact]
    public void ICommandOfTResult_ResultTypeIsInvariant()
    {
        Type result = typeof(ICommand<>).GetGenericArguments()[0];

        Assert.Equal(GenericParameterAttributes.None, result.GenericParameterAttributes & GenericParameterAttributes.VarianceMask);
    }
}
