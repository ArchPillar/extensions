# Commands.AotSample

Proves ArchPillar.Extensions.Commands works in a NativeAOT app: it runs every AOT-sensitive dispatch path and checks the outcome.

## What it shows
- Typed, runtime-typed and nested dispatch; a command with no handler.
- Validation and validate-only, for one command and for a batch (by a batch handler and item by item).
- Batches with and without a batch handler, with value- and reference-type results, typed and runtime-typed.
- A custom middleware, an exception becoming a 500, and cancellation.
- Registration checks: a command type implementing both command shapes is rejected; startup validation passes.
- Telemetry: the span, the duration measurement and the log lines, observed in-process.

## Running
```bash
dotnet run --project samples/Commands/Commands.AotSample
```
Prints `OK` or `BROKEN` for each check, then the verdict (`AOT OK: 23 checks passed`); the exit code is 0 only when every check passed. Under `dotnet run` the code runs on the JIT, so the verdict proves AOT only when it comes from the published native binary:

```bash
dotnet publish samples/Commands/Commands.AotSample -c Release -r linux-x64 -o artifacts/commands-aot
./artifacts/commands-aot/Commands.AotSample
```
CI does exactly this on every push to `main` and every pull request into it.

## Notes
- A trim or AOT warning fails the publish: Release turns warnings into errors, and the NativeAOT compiler honours that. Never add IL warning codes to the project's `NoWarn`.
- Publishing NativeAOT needs the platform's native toolchain: clang on Linux, the Visual Studio C++ tools on Windows. If a Windows publish fails at the link step with `'vswhere.exe' is not recognized`, add `C:\Program Files (x86)\Microsoft Visual Studio\Installer` to `PATH`: Visual Studio's `vcvarsall.bat` calls `vswhere.exe` by name, and the Visual Studio installer normally puts that folder on `PATH`.
- The data is in memory and every check seeds what it needs, so the checks are independent of each other and of their order.
