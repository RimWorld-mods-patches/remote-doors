namespace LiveTests.Runner;

// Remote Doors' suites. Without --suite the runner runs the first.
internal static partial class Suites
{
    static partial void RegisterCasePack(List<SuiteDefinition> suites) => suites.Add(RemoteDoorsSuite.Definition);
}
