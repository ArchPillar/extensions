using Microsoft.Extensions.DependencyInjection;

namespace ArchPillar.Extensions.Commands.Testing;

/// <summary>
/// Dispatches through a service provider the way a request or a message
/// handler does: in a scope of its own.
/// </summary>
public static class ServiceProviderDispatchExtensions
{
    /// <summary>
    /// Creates a scope, resolves its <see cref="ICommandDispatcher"/>, runs
    /// <paramref name="send"/>, and disposes the scope.
    /// </summary>
    /// <typeparam name="TResult">The dispatch's result type.</typeparam>
    /// <param name="services">The root provider: a test host's <c>Services</c>, or <c>WebApplicationFactory.Services</c>.</param>
    /// <param name="send">The dispatch to run, for example <c>dispatcher =&gt; dispatcher.SendAsync(command)</c>.</param>
    /// <returns>The dispatch's result.</returns>
    public static async Task<TResult> DispatchAsync<TResult>(
        this IServiceProvider services,
        Func<ICommandDispatcher, Task<TResult>> send)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(send);

        await using AsyncServiceScope scope = services.CreateAsyncScope();
        return await send(scope.ServiceProvider.GetRequiredService<ICommandDispatcher>()).ConfigureAwait(false);
    }
}
