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
    public void WriteWhetherEachProjectSucceeded()
    {
        When.A<JsonTestRunWriter>("builds the golden run, which has a failure, a crash and a no-summary exit 0 (bamtest#21)",
            new JsonTestRunWriter(),
            (writer) => GoldenRecord())
        .TheTest
        .ShouldPass<TestRunRecord>((because, _, record) =>
        {
            TestProjectRun noSummary = record.Projects.Single(p => p.Name == "bam.base.tests");
            because.ItsTrue("every project carries Succeeded", record.Projects.All(p => p.Succeeded is not null));
            because.ItsTrue("the failing and crashed projects didn't succeed", record.Projects.Where(p => p.Name != "bam.base.tests").All(p => p.Succeeded == false && !p.Passes));
            because.ItsTrue($"the no-summary exit 0 has clean counts but didn't succeed, and reads as a failure ({noSummary.Explanation})",
                noSummary.ExitCode == 0 && noSummary.Failed == 0 && noSummary.Succeeded == false && !noSummary.Passes);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void MarkAPassingProjectSucceeded()
    {
        When.A<JsonTestRunWriter>("builds a run whose one project passed (bamtest#21)",
            new JsonTestRunWriter(),
            (writer) => JsonTestRunWriter.Build(
                new[] { new TestProjectResult { ProjectName = "bam.ok.tests", Kind = TestRunKind.Unit, Passed = 5, ExitCode = 0, SummarySeen = true, Duration = TimeSpan.FromSeconds(1) } },
                new TestRunIdentity("BryanApellanes/bamtest", "0123456789abcdef0123456789abcdef01234567", null),
                new DateTimeOffset(2026, 12, 26, 0, 0, 0, TimeSpan.Zero),
                Path.GetTempPath(),
                null))
        .TheTest
        .ShouldPass<TestRunRecord>((because, _, record) =>
        {
            because.ItsTrue("a passing project is written as succeeded and reads as a pass", record.Projects[0].Succeeded == true && record.Projects[0].Passes);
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
                    return new WrittenOutcome(bytes, writer.Serialize(record), read, Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp").Length > 0);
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
            because.ItsTrue("the file reads back as the same run", outcome.Read.Commit == "0123456789abcdef0123456789abcdef01234567" && outcome.Read.Failures.Count == 1 && outcome.Read.Projects.Count == 3);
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
                    TestRunIdentity.RepoFromRemote("https://github.com/o/n.git?access_token=ghp_abc123"),
                    TestRunIdentity.RepoFromRemote("C:/src/repos/bamtk"),
                    TestRunIdentity.RepoFromRemote("file:///srv/git/x"),
                    TestRunIdentity.RepoFromRemote("ssh://git@github.com/o/n.git#frag"),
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
            because.ItsTrue("a query-string credential is dropped, never returned", outcome.Repos[5] == "o/n");
            because.ItsTrue("a local-path remote gives empty, not a guessed name", outcome.Repos[6] == string.Empty);
            because.ItsTrue("a file:// remote gives empty", outcome.Repos[7] == string.Empty);
            because.ItsTrue("an ssh:// remote with a fragment gives owner/name", outcome.Repos[8] == "o/n");
            because.ItsTrue("no value or 'true' writes ./bam-test-run.json", outcome.Paths[0] == Path.GetFullPath(JsonTestRunWriter.DefaultFileName) && outcome.Paths[1] == outcome.Paths[0]);
            because.ItsTrue("a value ending in a separator is a directory", outcome.Paths[2] == Path.GetFullPath(Path.Combine("out", JsonTestRunWriter.DefaultFileName)));
            because.ItsTrue("any other value is the file", outcome.Paths[3] == Path.GetFullPath("status/run.json"));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void RedactCredentialsFromFailureText()
    {
        string[] inputs = new[]
        {
            "HttpRequestException: GET https://user:p4ss@host.example/x failed",
            "GET https://ghtoken@github.com/o/n failed",
            "GET https://api.example/v1?a=1&access_token=abc123&b=2 failed",
            "open failed: Host=db;Username=app;Password=s3cr3t;Database=x",
            "Server=db;Pwd='a b';",
            "401 for Authorization: Bearer eyJhbGciOi.payload.sig",
            "retry with Bearer abcdefgh12345678 failed",
            "keys ghp_ABCdef0123456789ABCdef01 sk_live_51Hxyz0123456 whsec_abcdef0123 github_pat_11AAbbCCddEEffGGhhII_jj",
            "token response eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTYifQ.SflKxwRJSMeKKF2QT4fwpM failed",
            "body {\"password\":\"hunter2\",\"token\":\"abc123\"}",
            "POST client_secret=xyz789&grant_type=client_credentials",
            "header Basic dXNlcjpwYXNzd29yZA== rejected",
            "key sk-ant-api03-ABCDEFGHIJKLMNOPQRST rejected",
            "aws AKIAIOSFODNN7EXAMPLE denied",
            "DefaultEndpointsProtocol=https;AccountName=a;AccountKey=abc123==;EndpointSuffix=core",
            "GET https://blob.example/c?sv=2020&sig=abc%2Fdef failed",
            "Password: hunter2",
            "-----BEGIN RSA PRIVATE KEY-----\nMIIEowIBAAKCAQEA\n-----END RSA PRIVATE KEY-----",
            "shopify shpat_0123456789abcdef0123 refused",
            "run --password hunter2 --api-key=abc123 failed",
            "curl -u deploy:pw https://x.example failed",
            "curl --cookie session=abc https://x.example failed",
            "System.Exception: 9 is NOT 10",
        };
        string[] expected = new[]
        {
            "HttpRequestException: GET https://[redacted]@host.example/x failed",
            "GET https://[redacted]@github.com/o/n failed",
            "GET https://api.example/v1?a=1&access_token=[redacted]&b=2 failed",
            "open failed: Host=db;Username=app;Password=[redacted];Database=x",
            "Server=db;Pwd=[redacted];",
            "401 for Authorization: [redacted]",
            "retry with Bearer [redacted] failed",
            "keys [redacted] [redacted] [redacted] [redacted]",
            "token response [redacted] failed",
            "body {\"password\":[redacted],\"token\":[redacted]}",
            "POST client_secret=[redacted]&grant_type=client_credentials",
            "header Basic [redacted] rejected",
            "key [redacted] rejected",
            "aws [redacted] denied",
            "DefaultEndpointsProtocol=https;AccountName=a;AccountKey=[redacted];EndpointSuffix=core",
            "GET https://blob.example/c?sv=2020&sig=[redacted] failed",
            "Password: [redacted]",
            "[redacted]",
            "shopify [redacted] refused",
            "run --password [redacted] --api-key=[redacted] failed",
            "curl -u [redacted] https://x.example failed",
            "curl --cookie [redacted] https://x.example failed",
            "System.Exception: 9 is NOT 10",
        };

        When.A<string>("redacts each credential form, in a message and through Build",
            "texts",
            (_) =>
            {
                string[] redacted = inputs.Select(i => FailureTextRedactor.Redact(i)!).ToArray();
                TestProjectResult result = new TestProjectResult
                {
                    ProjectName = "p",
                    Kind = TestRunKind.Integration,
                    ExitCode = 134,
                    LastErrorLine = "Unhandled exception: connect https://u:pw@db.example failed",
                    Failures = { new TestRunFailure { Project = "p", Kind = TestRunKind.Integration, Test = "T.M https://u:pw@x", Message = "System.Exception: key sk_test_abc1234567 rejected" } },
                };
                TestRunRecord record = JsonTestRunWriter.Build(new[] { result }, new TestRunIdentity("o/n", "c", null), DateTimeOffset.UnixEpoch, AppContext.BaseDirectory);
                string longText = new string('a', FailureTextRedactor.MaxLength + 500);
                return new RedactedOutcome(redacted, record, FailureTextRedactor.Redact(null), FailureTextRedactor.Redact(longText)!.Length);
            })
        .TheTest
        .ShouldPass<RedactedOutcome>((because, _, outcome) =>
        {
            for (int i = 0; i < expected.Length; i++)
            {
                because.ItsTrue($"case {i} is redacted to the expected text ({outcome.Texts[i]})", outcome.Texts[i] == expected[i]);
            }
            because.ItsTrue("null stays null", outcome.NullResult is null);
            because.ItsTrue($"text longer than MaxLength is cut before the scan ({outcome.LongLength})", outcome.LongLength == FailureTextRedactor.MaxLength);
            because.ItsTrue($"Build redacts a failure's message ({outcome.Record.Failures[0].Message})", outcome.Record.Failures[0].Message == "System.Exception: key [redacted] rejected");
            because.ItsTrue($"Build redacts a failure's test name ({outcome.Record.Failures[0].Test})", outcome.Record.Failures[0].Test == "T.M https://[redacted]@x");
            because.ItsTrue($"Build redacts a project's explanation ({outcome.Record.Projects[0].Explanation})", outcome.Record.Projects[0].Explanation is not null && !outcome.Record.Projects[0].Explanation!.Contains("pw@") && outcome.Record.Projects[0].Explanation!.Contains("https://[redacted]@db.example"));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void NeverListACoveragePathOutsideTheRecordsDirectory()
    {
        When.A<string>("lists coverage files inside, above, and on another root from the record's directory",
            "paths",
            (_) =>
            {
                string root = Path.GetPathRoot(Path.GetTempPath())!;
                string directory = Path.Combine(Path.GetTempPath(), "bamtest-cov", "test-status");
                string otherRoot = OperatingSystem.IsWindows()
                    ? (char.ToUpperInvariant(root[0]) == 'Z' ? "Y:\\" : "Z:\\")
                    : "/opt/elsewhere/";
                return new CoverageOutcome(new[]
                {
                    JsonTestRunWriter.CoveragePath(directory, Path.Combine(directory, "cov", "a.coverage.cobertura.xml")),
                    JsonTestRunWriter.CoveragePath(directory, Path.Combine(directory, "..", "b.coverage.cobertura.xml")),
                    JsonTestRunWriter.CoveragePath(directory, Path.Combine(otherRoot, "c.coverage.cobertura.xml")),
                });
            })
        .TheTest
        .ShouldPass<CoverageOutcome>((because, _, outcome) =>
        {
            because.ItsTrue($"a file inside is listed relative with / ({outcome.Paths[0]})", outcome.Paths[0] == "cov/a.coverage.cobertura.xml");
            because.ItsTrue($"a file above is listed by its bare name, not ../ ({outcome.Paths[1]})", outcome.Paths[1] == "b.coverage.cobertura.xml");
            because.ItsTrue($"a file on another root is listed by its bare name, not an absolute path ({outcome.Paths[2]})", outcome.Paths[2] == "c.coverage.cobertura.xml");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void ResolveTheIdentityFromTheTestedCodeNotTheCurrentDirectory()
    {
        When.A<string>("resolves the identity of a git repository that is not the current directory",
            "identity",
            (_) =>
            {
                string repository = Path.Combine(Path.GetTempPath(), "bamtest-identity-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(repository);
                try
                {
                    Git(repository, "init -q");
                    Git(repository, "remote add origin https://github.com/BryanApellanes/identity-fixture.git");
                    Git(repository, "-c user.name=bamtest -c user.email=bamtest@example.invalid commit -q --allow-empty -m fixture");
                    string head = Git(repository, "rev-parse HEAD");
                    string sln = Path.Combine(repository, "x.sln");
                    string chosenFromSln = TestRunIdentity.IdentityDirectory(sln, null, null, AppContext.BaseDirectory);
                    string chosenFromDir = TestRunIdentity.IdentityDirectory(null, repository, Path.GetTempPath(), AppContext.BaseDirectory);
                    string chosenFromAssemblies = TestRunIdentity.IdentityDirectory(null, null, repository, AppContext.BaseDirectory);
                    string chosenByDefault = TestRunIdentity.IdentityDirectory(null, null, null, AppContext.BaseDirectory);
                    TestRunIdentity resolved = TestRunIdentity.Resolve(chosenFromSln, null, null, null);
                    TestRunIdentity overridden = TestRunIdentity.Resolve(chosenFromSln, "o/n", "abc", "def");
                    TestRunIdentity missing = TestRunIdentity.Resolve(Path.Combine(repository, "no-such-directory"), null, null, null);
                    return new IdentityOutcome(repository, head, chosenFromSln, chosenFromDir, chosenFromAssemblies, chosenByDefault, resolved, overridden, missing);
                }
                finally
                {
                    DeleteTree(repository);
                }
            })
        .TheTest
        .ShouldPass<IdentityOutcome>((because, _, outcome) =>
        {
            string expected = Path.GetFullPath(outcome.Repository);
            because.ItsTrue("--sln picks the solution's directory", outcome.FromSln == expected);
            because.ItsTrue("--dir is preferred over --assemblyDir", outcome.FromDir == expected);
            because.ItsTrue("--assemblyDir is used when it is the only location", outcome.FromAssemblies == expected);
            because.ItsTrue("with no location the current directory is used", outcome.ByDefault == Path.GetFullPath(AppContext.BaseDirectory));
            because.ItsTrue($"the commit is that repository's HEAD ({outcome.Resolved.Commit})", outcome.Head.Length == 40 && outcome.Resolved.Commit == outcome.Head);
            because.ItsTrue($"the repo comes from that repository's origin ({outcome.Resolved.Repo})", outcome.Resolved.Repo == "BryanApellanes/identity-fixture");
            because.ItsTrue("a repository with no bamtk gitlink has a null framework commit", outcome.Resolved.FrameworkCommit is null);
            because.ItsTrue("explicit values win over git", outcome.Overridden == new TestRunIdentity("o/n", "abc", "def"));
            because.ItsTrue("Describe names repo@commit and the framework commit", outcome.Overridden.Describe() == "o/n@abc (bamtk def)");
            because.ItsTrue("a missing directory gives no identity, not the current directory's", outcome.Missing == new TestRunIdentity(string.Empty, string.Empty, null));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    private static string Git(string directory, string arguments)
    {
        System.Diagnostics.ProcessStartInfo startInfo = new System.Diagnostics.ProcessStartInfo("git", arguments)
        {
            WorkingDirectory = directory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        using System.Diagnostics.Process process = System.Diagnostics.Process.Start(startInfo)!;
        Task<string> output = process.StandardOutput.ReadToEndAsync();
        Task<string> error = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {arguments} failed: {error.Result}");
        }
        return output.Result.Trim();
    }

    private static void DeleteTree(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return;
        }
        foreach (string file in Directory.GetFiles(directory, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }
        Directory.Delete(directory, true);
    }

    /// <summary>
    /// The fixed run the golden file pins: two projects of different kinds, one failure, per-project and merged coverage
    /// files relative to the record's directory, a framework commit, a non-UTC completion time, a failure whose count
    /// explains it (no explanation), a crash that needs one, and a project that exited 0 without its "Test Summary" line,
    /// whose counts look clean but which didn't pass (bamtest#21).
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
        TestProjectResult noSummary = new TestProjectResult
        {
            ProjectName = "bam.base.tests",
            Kind = TestRunKind.Unit,
            Passed = 3,
            Failed = 0,
            ExitCode = 0,
            SummarySeen = false,
            LastTestLine = "Passed: Bam.Base.Tests.ConfigShould.Load",
            Duration = TimeSpan.FromMilliseconds(500),
        };
        return JsonTestRunWriter.Build(
            new[] { data, protocol, noSummary },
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

    private sealed record RedactedOutcome(string[] Texts, TestRunRecord Record, string? NullResult, int LongLength);

    private sealed record CoverageOutcome(string[] Paths);

    private sealed record IdentityOutcome(string Repository, string Head, string FromSln, string FromDir, string FromAssemblies, string ByDefault, TestRunIdentity Resolved, TestRunIdentity Overridden, TestRunIdentity Missing);
}
