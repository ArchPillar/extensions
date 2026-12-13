namespace ArchPillar.Extensions.Commands;

internal sealed record FeatureRow(string Promise, IReadOnlyList<string> Tests, IReadOnlyList<string> AotChecks);
