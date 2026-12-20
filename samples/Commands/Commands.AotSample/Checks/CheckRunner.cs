using ArchPillar.Extensions.Commands;
using Microsoft.Extensions.DependencyInjection;

namespace Commands.AotSample.Checks;

// Runs each check in its own scope, as a request would, and prints OK or BROKEN.
// A check passes by returning; any exception breaks it, so one broken check
// never stops the others.
internal sealed class CheckRunner(IServiceProvider services)
{
    private int _run;
    private int _broken;

    public async Task RunAsync(string name, Func<ICommandDispatcher, Task> check)
    {
        _run++;
        try
        {
            await using AsyncServiceScope scope = services.CreateAsyncScope();
            await check(scope.ServiceProvider.GetRequiredService<ICommandDispatcher>());
            Console.WriteLine($"OK      {name}");
        }
        catch (CheckFailedException exception)
        {
            Broken(name, exception.Message);
        }
        catch (Exception exception)
        {
            Broken(name, $"{exception.GetType().Name}: {exception.Message}");
        }
    }

    // Prints the verdict and returns the process exit code: 0 only when every
    // check passed, so CI fails on any regression.
    public int Summarize()
    {
        Console.WriteLine(_broken == 0 ? $"AOT OK: {_run} checks passed" : $"AOT BROKEN: {_broken} of {_run} checks failed");
        return _broken == 0 ? 0 : 1;
    }

    private void Broken(string name, string reason)
    {
        _broken++;
        Console.WriteLine($"BROKEN  {name}: {reason}");
    }
}
