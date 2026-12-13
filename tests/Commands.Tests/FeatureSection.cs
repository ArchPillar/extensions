namespace ArchPillar.Extensions.Commands;

internal sealed record FeatureSection(string Heading, IReadOnlyList<FeatureRow> Rows);
