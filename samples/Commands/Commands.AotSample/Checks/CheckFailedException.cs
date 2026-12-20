namespace Commands.AotSample.Checks;

// A failed expectation: the runner prints just its message, where any other
// exception is printed with its type.
internal sealed class CheckFailedException(string message) : Exception(message);
