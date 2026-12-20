namespace ArchPillar.Extensions.Commands;

// The feature map (docs/commands/internals/feature-tests.md) names, for every
// promise of the feature guide, the test or the NativeAOT sample check that
// proves it. These tests fail when the map and the code drift apart. The three
// files are copied into the test output by the project file.
public class FeatureMapTests
{
    private static readonly string _folder = Path.Combine(AppContext.BaseDirectory, "FeatureMap");

    [Fact]
    public void FeatureMap_EveryNamedTest_IsATestInThisAssembly()
    {
        HashSet<string> tests = [.. typeof(FeatureMapTests).Assembly.GetTypes()
            .SelectMany(type => type.GetMethods()
                .Where(method => method.IsDefined(typeof(FactAttribute), inherit: true))
                .Select(method => $"{type.Name}.{method.Name}"))];

        string[] missing = [.. Rows(ReadMap()).SelectMany(row => row.Tests).Where(test => !tests.Contains(test)).Distinct()];

        Assert.Empty(missing);
    }

    [Fact]
    public void FeatureMap_EveryAotCheck_IsRunByTheSample()
    {
        var sample = File.ReadAllText(Path.Combine(_folder, "AotSample.Program.cs"));

        string[] missing = [.. Rows(ReadMap())
            .SelectMany(row => row.AotChecks)
            .Where(check => !sample.Contains($"RunAsync(\"{check}\"", StringComparison.Ordinal))
            .Distinct()];

        Assert.Empty(missing);
    }

    [Fact]
    public void FeatureMap_EveryFeatureSection_IsMappedAndProved()
    {
        FeatureMap map = ReadMap();

        IReadOnlyList<string> guideHeadings = FeatureMap.Headings(File.ReadAllText(Path.Combine(_folder, "features.md")));

        Assert.Equal(guideHeadings, map.Sections.Select(section => section.Heading));
        Assert.Empty(map.Sections.Where(section => section.Rows.Count == 0).Select(section => section.Heading));
        Assert.Empty(Rows(map).Where(row => row.Tests.Count == 0 && row.AotChecks.Count == 0).Select(row => row.Promise));
    }

    private static FeatureMap ReadMap()
    {
        return FeatureMap.Parse(File.ReadAllText(Path.Combine(_folder, "feature-tests.md")));
    }

    private static IEnumerable<FeatureRow> Rows(FeatureMap map)
    {
        return map.Sections.SelectMany(section => section.Rows);
    }
}
