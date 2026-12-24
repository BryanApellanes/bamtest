using System.IO;
using System.Text;
using System.Text.Json;
using Bam.Test;
using BamTest;

namespace Bam.Test.Runner.Tests;

/// <summary>
/// Covers bamtest#10: bamtest writes a <c>bam-test-run/1</c> record of a run. Its JSON is pinned by a golden file; a real
/// failing test process's failure, message and skipped count reach the record; unit and integration runs are told apart;
/// and the identity, switch mapping and output path follow their documented rules.
/// </summary>
[UnitTestMenu("Json test run writer should", Selector = "jtrw")]
public class JsonTestRunWriterShould : UnitTestMenuContainer
{
    private const string GoldenFile = "bam-test-run.golden.json";

    [UnitTest]
    public void WriteTheGoldenRecord()
    {
        When.A<JsonTestRunWriter>("serializes a fixed run",
            new JsonTestRunWriter(),
            (writer) => new GoldenOutcome(writer.Serialize(GoldenRecord()), File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Golden", GoldenFile)).Replace("\r\n", "\n")))
        .TheTest
        .ShouldPass<GoldenOutcome>((because, _, outcome) =>
        {
            because.ItsTrue($"the JSON matches Golden/{GoldenFile} (on a mismatch, diff it against JsonTestRunWriter.Serialize(GoldenRecord()))", outcome.Json == outcome.Golden);
            because.ItsTrue("the JSON uses \\n line endings only", !outcome.Json.Contains('\r'));
            because.ItsTrue("the JSON names the schema", outcome.Json.Contains("\"Schema\": \"bam-test-run/1\""));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void WriteTheFileAtomicallyAsUtf8WithoutABom()
    {
        When.A<JsonTestRunWriter>("writes a record into a new directory",
            new JsonTestRunWriter(),
            (writer) =>
            {
                string directory = Path.Combine(Path.GetTempPath(), "bamtest-record-" + Guid.NewGuid().ToString("N"));
                try
                {
                    string path = Path.Combine(directory, "nested", JsonTestRunWriter.DefaultFileName);
                    TestRunRecord record = GoldenRecord();
                    writer.WriteAsync(record, path).GetAwaiter().GetResult();
                    byte[] bytes = File.ReadAllBytes(path);
                    TestRunRecord read = JsonSerializer.Deserialize<TestRunRecord>(bytes)!;
                    return new WrittenOutcome(bytes, writer.Serialize(record), read, File.Exists(path + ".tmp"));
                }
                finally
                {
                    if (Directory.Exists(directory))
                    {
                        Directory.Delete(directory, true);
                    }
                }
            })
        .TheTest
        .ShouldPass<WrittenOutcome>((because, _, outcome) =>
        {
            because.ItsTrue("the file starts with '{', with no byte-order mark", outcome.Bytes.Length > 0 && outcome.Bytes[0] == (byte)'{');
            because.ItsTrue("the file holds exactly the serialized text", Encoding.UTF8.GetString(outcome.Bytes) == outcome.Expected);
            because.ItsTrue("the file reads back as the same run", outcome.Read.Commit == "0123456789abcdef0123456789abcdef01234567" && outcome.Read.Failures.Count == 1 && outcome.Read.Projects.Count == 2);
            because.ItsTrue("no temporary file is left behind", !outcome.TemporaryLeft);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void RecordARealFailingProcessAndTellUnitFromIntegration()
    {
        When.A<FixtureRuns>("runs a real test process that fails one test, once as --ut and once as --it",
            new FixtureRuns(),
            (runs) =>
            {
                TestProjectResult unit = RunFixture("ut");
                TestProjectResult integration = RunFixture("it");
                TestRunRecord record = JsonTestRunWriter.Build(new[] { unit, integration }, new TestRunIdentity("o/r", "c", null), DateTimeOffset.UnixEpoch, AppContext.BaseDirectory);
                return new FixtureOutcome(unit, integration, record);
            })
        .TheTest
        .ShouldPass<FixtureOutcome>((because, _, outcome) =>
        {
            TestRunRecord record = outcome.Record;
            because.ItsTrue("the --ut run is recorded as Unit", record.Projects[0].Kind == TestRunKind.Unit);
            because.ItsTrue("the --it run is recorded as Integration", record.Projects[1].Kind == TestRunKind.Integration);
            because.ItsTrue("the counts come from the summary line, skipped included", record.Projects[0].Passed == 1 && record.Projects[0].Failed == 1 && record.Projects[0].Skipped == 2);
            because.ItsTrue("the exit code is kept", record.Projects[0].ExitCode == 1);
            because.ItsTrue($"each run records exactly its one Failed: line, not the indented quote ({string.Join(" | ", record.Failures.Select(f => f.Test))})", record.Failures.Count == 2 && record.Failures.All(f => f.Test == "Bam.Fixture.WidgetShould.ParseAName"));
            because.ItsTrue("the failing test's message is recorded", record.Failures[0].Message == "System.InvalidOperationException: expected Widget but was null");
            because.ItsTrue("each failure names its project", record.Failures.All(f => f.Project == outcome.Unit.ProjectName));
            because.ItsTrue("each failure names the kind of run it failed in, so it matches exactly one project entry",
                record.Failures[0].Kind == TestRunKind.Unit && record.Failures[1].Kind == TestRunKind.Integration
                && record.Failures.All(f => record.Projects.Count(p => p.Name == f.Project && p.Kind == f.Kind) == 1));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void ReadOnlyFailedLinesThatStartTheLine()
    {
        When.A<string>("parses Failed: lines and others",
            "lines",
            (_) => new ParsedOutcome(new[]
            {
                TestOutputTracker.ParseFailure("Failed: A.B: System.Exception: x: y", "p", TestRunKind.Spec),
                TestOutputTracker.ParseFailure("Failed: <unknown test>: System.Exception: bad", "p", TestRunKind.Spec),
                TestOutputTracker.ParseFailure("Failed: A.B", "p", TestRunKind.Spec),
                TestOutputTracker.ParseFailure("\tand (Failed: A.B: System.Exception: x)", "p", TestRunKind.Spec),
                TestOutputTracker.ParseFailure("Failed: ", "p", TestRunKind.Spec),
                TestOutputTracker.ParseFailure("Testing when a thing passed", "p", TestRunKind.Spec),
            }))
        .TheTest
        .ShouldPass<ParsedOutcome>((because, _, outcome) =>
        {
            TestRunFailure?[] f = outcome.Failures;
            because.ItsTrue("the name runs to the first ': ' and the rest is the message", f[0] is { Test: "A.B", Message: "System.Exception: x: y", Project: "p", Kind: TestRunKind.Spec });
            because.ItsTrue("a failure with no test keeps bam.test's placeholder name", f[1] is { Test: "<unknown test>", Message: "System.Exception: bad" });
            because.ItsTrue("a line with no message gives an empty message", f[2] is { Test: "A.B", Message: "" });
            because.ItsTrue("an indented line that quotes a Failed: line is not a failure", f[3] is null);
            because.ItsTrue("a Failed: prefix with no name is not a failure", f[4] is null);
            because.ItsTrue("another line is not a failure", f[5] is null);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void MapSwitchesRemotesAndPaths()
    {
        When.A<string>("maps test switches, remote URLs and --record values",
            "inputs",
            (_) => new MappingOutcome(
                new[] { TestRunKinds.FromSwitch("ut"), TestRunKinds.FromSwitch("--SPEC"), TestRunKinds.FromSwitch("/it"), TestRunKinds.FromSwitch("x"), TestRunKinds.FromSwitch(null) },
                new[]
                {
                    TestRunIdentity.RepoFromRemote("https://github.com/BryanApellanes/bamtk.git"),
                    TestRunIdentity.RepoFromRemote("git@github.com:BryanApellanes/bam.test.git"),
                    TestRunIdentity.RepoFromRemote("https://x-access-token:secret@github.com/BryanApellanes/bambot"),
                    TestRunIdentity.RepoFromRemote("https://github.com/bamtk"),
                    TestRunIdentity.RepoFromRemote(""),
                },
                new[]
                {
                    JsonTestRunWriter.ResolvePath(null),
                    JsonTestRunWriter.ResolvePath("true"),
                    JsonTestRunWriter.ResolvePath("out" + Path.DirectorySeparatorChar),
                    JsonTestRunWriter.ResolvePath("status/run.json"),
                }))
        .TheTest
        .ShouldPass<MappingOutcome>((because, _, outcome) =>
        {
            because.ItsTrue("ut, --SPEC, /it map to Unit, Spec, Integration; others to Unknown",
                outcome.Kinds.SequenceEqual(new[] { TestRunKind.Unit, TestRunKind.Spec, TestRunKind.Integration, TestRunKind.Unknown, TestRunKind.Unknown }));
            because.ItsTrue("an https remote gives owner/name", outcome.Repos[0] == "BryanApellanes/bamtk");
            because.ItsTrue("an ssh remote gives owner/name", outcome.Repos[1] == "BryanApellanes/bam.test");
            because.ItsTrue("a remote with credentials gives owner/name and never the token", outcome.Repos[2] == "BryanApellanes/bambot");
            because.ItsTrue("a URL with no owner gives empty", outcome.Repos[3] == string.Empty);
            because.ItsTrue("an empty URL gives empty", outcome.Repos[4] == string.Empty);
            because.ItsTrue("no value or 'true' writes ./bam-test-run.json", outcome.Paths[0] == Path.GetFullPath(JsonTestRunWriter.DefaultFileName) && outcome.Paths[1] == outcome.Paths[0]);
            because.ItsTrue("a value ending in a separator is a directory", outcome.Paths[2] == Path.GetFullPath(Path.Combine("out", JsonTestRunWriter.DefaultFileName)));
            because.ItsTrue("any other value is the file", outcome.Paths[3] == Path.GetFullPath("status/run.json"));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    /// <summary>
    /// The fixed run the golden file pins: two projects of different kinds, one failure, per-project and merged coverage
    /// files relative to the record's directory, a framework commit, a non-UTC completion time, a failure whose count
    /// explains it (no explanation) and a crash that needs one.
    /// </summary>
    private static TestRunRecord GoldenRecord()
    {
        string directory = Path.Combine(Path.GetTempPath(), "bamtest-golden");
        TestProjectResult data = new TestProjectResult
        {
            ProjectName = "bam.data.tests",
            Kind = TestRunKind.Unit,
            Passed = 40,
            Failed = 1,
            Skipped = 2,
            ExitCode = 1,
            SummarySeen = true,
            Duration = TimeSpan.FromMilliseconds(1234.9),
            CoverageOutputPath = Path.Combine(directory, "bam.data.tests.coverage.cobertura.xml"),
            Failures = { new TestRunFailure { Project = "bam.data.tests", Kind = TestRunKind.Unit, Test = "Bam.Data.Tests.QueryFilterShould.IncludeBothBounds", Message = "System.Exception: 9 is NOT 10 <inclusive>" } },
        };
        TestProjectResult protocol = new TestProjectResult
        {
            ProjectName = "bam.protocol.tests",
            Kind = TestRunKind.Integration,
            Passed = 0,
            Failed = 0,
            ExitCode = 134,
            Duration = TimeSpan.FromSeconds(2),
            CoverageOutputPath = Path.Combine(directory, "cov", "bam.protocol.tests.coverage.cobertura.xml"),
        };
        return JsonTestRunWriter.Build(
            new[] { data, protocol },
            new TestRunIdentity("BryanApellanes/bambot", "0123456789abcdef0123456789abcdef01234567", "fedcba9876543210fedcba9876543210fedcba98"),
            new DateTimeOffset(2026, 12, 23, 17, 30, 5, TimeSpan.FromHours(-6)),
            directory,
            Path.Combine(directory, "bamtk.coverage.cobertura.xml"));
    }

    // Runs bamtest.tests itself as a failing fixture process (see RunnerFixture), as TestProjectResultShould does.
    private static TestProjectResult RunFixture(string testSwitch)
    {
        string? before = Environment.GetEnvironmentVariable(RunnerFixture.ModeVariable);
        TextWriter output = System.Console.Out;
        TextWriter error = System.Console.Error;
        try
        {
            System.Console.SetOut(new StringWriter());
            System.Console.SetError(new StringWriter());
            Environment.SetEnvironmentVariable(RunnerFixture.ModeVariable, RunnerFixture.FailOne);
            return new TestAssemblyRunner().Run(typeof(RunnerFixture).Assembly.Location, testSwitch);
        }
        finally
        {
            Environment.SetEnvironmentVariable(RunnerFixture.ModeVariable, before);
            System.Console.SetOut(output);
            System.Console.SetError(error);
        }
    }

    private sealed record GoldenOutcome(string Json, string Golden);

    private sealed record WrittenOutcome(byte[] Bytes, string Expected, TestRunRecord Read, bool TemporaryLeft);

    private sealed class FixtureRuns
    {
    }

    private sealed record FixtureOutcome(TestProjectResult Unit, TestProjectResult Integration, TestRunRecord Record);

    private sealed record ParsedOutcome(TestRunFailure?[] Failures);

    private sealed record MappingOutcome(TestRunKind[] Kinds, string[] Repos, string[] Paths);
}
