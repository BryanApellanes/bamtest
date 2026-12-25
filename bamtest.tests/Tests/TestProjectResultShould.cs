using System.IO;
using Bam.DependencyInjection;
using Bam.Test;
using BamTest;

namespace Bam.Test.Runner.Tests;

/// <summary>
/// Covers bamtest#13: a FAIL with 0 failed tests says why (the exit code, whether the "Test Summary" line came, the
/// last test line and, when the summary never came, the last line of output). Lines are fed to
/// <see cref="TestOutputTracker"/> exactly as the runners feed it from a test process.
/// </summary>
[UnitTestMenu("Test project result should", Selector = "tpres")]
public class TestProjectResultShould : UnitTestMenuContainer
{
    private const string SummaryLine = "[Time(12/22/2026 5:15:27 PM ms 587)]Thread=#1(1)~~App=x.tests~~PID=1~~Utc=12/22/2026::11:15 PM~~Local=12/22/2026::5:15 PM~~Test Summary: 52 passed, 0 failed, 0 skipped";
    private const string LastTest = "Testing when a Widget parses an empty name passed";

    public TestProjectResultShould(ServiceRegistry serviceRegistry) : base(serviceRegistry)
    {
    }

    [UnitTest]
    public void NameTheExitCodeWhenEveryTestPassedButTheProcessFailed()
    {
        After.Setup(reg => reg.Set(new TrackedRun(new[] { LastTest, SummaryLine }, new string[0], 3)))
        .When<TrackedRun>("runs a project whose tests all pass and whose process exits 3", (run, reg) => Track(run))
        .TheTest
        .ShouldPass<DescribedOutcome>((because, outcome) =>
        {
            because.ItsTrue("the counts come from the summary line", outcome.Result.Passed == 52 && outcome.Result.Failed == 0);
            because.ItsTrue("the summary line was seen", outcome.Result.SummarySeen);
            because.ItsTrue("the report says FAIL and exit 3, got " + outcome.Line,
                outcome.Line == "x.tests: [FAIL] 52 passed, 0 failed (0.0s) (exit 3; last test: \"" + LastTest + "\")");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void NameTheLastTestAndOutputWhenTheProcessDiedMidRun()
    {
        After.Setup(reg => reg.Set(new TrackedRun(
            new[] { "Testing when a Widget saves passed", LastTest },
            new[] { "Unhandled exception. System.StackOverflowException" },
            -1073741571)))
        .When<TrackedRun>("runs a project that crashes after two tests, before the summary", (run, reg) => Track(run))
        .TheTest
        .ShouldPass<DescribedOutcome>((because, outcome) =>
        {
            because.ItsTrue("no summary line was seen", !outcome.Result.SummarySeen);
            because.ItsTrue("the last test line is the second test", outcome.Result.LastTestLine == LastTest);
            because.ItsTrue("the report names the exit code, the missing summary, the last test and the crash, got " + outcome.Line,
                outcome.Line == "x.tests: [FAIL] 0 passed, 0 failed (0.0s) (exit -1073741571; no Test Summary line; last test: \"" + LastTest
                + "\"; last error: \"Unhandled exception. System.StackOverflowException\")");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void SayNoTestLineWhenTheProcessPrintedNothing()
    {
        After.Setup(reg => reg.Set(new TrackedRun(new string[0], new string[0], 1)))
        .When<TrackedRun>("runs a project that exits 1 without printing", (run, reg) => Track(run))
        .TheTest
        .ShouldPass<DescribedOutcome>((because, outcome) =>
        {
            because.ItsTrue("got " + outcome.Line, outcome.Line == "x.tests: [FAIL] 0 passed, 0 failed (0.0s) (exit 1; no Test Summary line; no test line printed)");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void FailAProcessThatExits0WithoutASummary()
    {
        After.Setup(reg => reg.Set(new TrackedRun(new string[0], new string[0], 0)))
        .When<TrackedRun>("runs a project that exits 0 without printing anything", (run, reg) =>
        {
            DescribedOutcome silent = Track(run);
            DescribedOutcome testLineOnly = Track(new TrackedRun(new[] { LastTest }, new string[0], 0));
            return new SilentOutcome(silent, testLineOnly);
        })
        .TheTest
        .ShouldPass<SilentOutcome>((because, outcome) =>
        {
            because.ItsTrue("a silent exit 0 is a FAIL that names the missing summary, got " + outcome.Silent.Line,
                outcome.Silent.Line == "x.tests: [FAIL] 0 passed, 0 failed (0.0s) (no Test Summary line; no test line printed)");
            because.ItsTrue("so is a test line with no summary after it, got " + outcome.TestLineOnly.Line,
                outcome.TestLineOnly.Line == "x.tests: [FAIL] 0 passed, 0 failed (0.0s) (no Test Summary line; last test: \"" + LastTest + "\")");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void AddNothingToAPassOrAnOrdinaryFailure()
    {
        After.Setup(reg => reg.Set(new TrackedRun(new[] { LastTest, SummaryLine.Replace("52 passed, 0 failed", "50 passed, 2 failed") }, new string[0], 1)))
        .When<TrackedRun>("runs one project that passes and one with two failed tests", (run, reg) =>
        {
            DescribedOutcome failed = Track(run);
            DescribedOutcome passed = Track(new TrackedRun(new[] { LastTest, SummaryLine }, new string[0], 0));
            return new PairOutcome(passed, failed);
        })
        .TheTest
        .ShouldPass<PairOutcome>((because, outcome) =>
        {
            because.ItsTrue("a pass has no explanation, got " + outcome.Passed.Line, outcome.Passed.Line == "x.tests: [PASS] 52 passed, 0 failed (0.0s)");
            because.ItsTrue("a failed count already says why, got " + outcome.Failed.Line, outcome.Failed.Line == "x.tests: [FAIL] 50 passed, 2 failed (0.0s)");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void ShortenALongQuotedLine()
    {
        After.Setup(reg => reg.Set(new TrackedRun(new[] { "Testing " + new string('x', 300) + " passed" }, new string[0], 2)))
        .When<TrackedRun>("runs a project whose last test line is 300 characters long", (run, reg) => Track(run))
        .TheTest
        .ShouldPass<DescribedOutcome>((because, outcome) =>
        {
            string? why = outcome.Result.Explanation;
            because.ItsTrue("the quoted line is cut at 200 characters and marked, got " + why,
                why is not null && why.Contains("\"Testing " + new string('x', 192) + "...\"") && !why.Contains(new string('x', 193)));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void KeepTheLastTestLineWhileOutputAndErrorArriveTogether()
    {
        After.Setup(reg => reg.Set(new TrackedRun(new string[0], new string[0], 0)))
        .When<TrackedRun>("feeds 2,000 test lines and 2,000 error lines from two threads", (run, reg) =>
        {
            TestProjectResult result = new TestProjectResult { ProjectName = "x.tests" };
            TestOutputTracker tracker = new TestOutputTracker(result);
            Thread output = new Thread(() => { for (int i = 0; i < 2000; i++) { tracker.Output("Testing number " + i + " passed"); } });
            Thread error = new Thread(() => { for (int i = 0; i < 2000; i++) { tracker.Error("warning " + i); } });
            output.Start();
            error.Start();
            output.Join();
            error.Join();
            tracker.Output(SummaryLine);
            return new DescribedOutcome(result, result.Describe(result.ProjectName));
        })
        .TheTest
        .ShouldPass<DescribedOutcome>((because, outcome) =>
        {
            because.ItsTrue("the last test line is the last one the output thread wrote, got " + outcome.Result.LastTestLine,
                outcome.Result.LastTestLine == "Testing number 1999 passed");
            because.ItsTrue("the summary still counts", outcome.Result.SummarySeen && outcome.Result.Passed == 52);
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void NameTheLastOutputWhenTheProcessWentOnAfterTheSummary()
    {
        After.Setup(reg => reg.Set(new TrackedRun(new[] { LastTest, SummaryLine, "Disposing the host" }, new[] { "Unhandled exception. System.ObjectDisposedException" }, 134)))
        .When<TrackedRun>("runs a project that prints its summary, more output, and then crashes", (run, reg) => Track(run))
        .TheTest
        .ShouldPass<DescribedOutcome>((because, outcome) =>
        {
            because.ItsTrue("output followed the summary", outcome.Result.OutputAfterSummary);
            because.ItsTrue("the report names the output after the summary and the crash, got " + outcome.Line,
                outcome.Line == "x.tests: [FAIL] 52 passed, 0 failed (0.0s) (exit 134; last test: \"" + LastTest
                + "\"; last output: \"Disposing the host\"; last error: \"Unhandled exception. System.ObjectDisposedException\")");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void NameTheCrashEvenWhenStandardErrorArrivesFirst()
    {
        After.Setup(reg => reg.Set(new TrackedRun(new[] { LastTest, SummaryLine }, new[] { "Unhandled exception. System.ObjectDisposedException" }, 134)))
        .When<TrackedRun>("reads a crash on standard error before the test and summary lines on standard output", (run, reg) =>
        {
            // A real process's two streams are read on different threads; a crash on standard error can be handled before
            // the standard output lines printed ahead of it, as the RunnerFixture runs showed.
            TestProjectResult result = new TestProjectResult { ProjectName = "x.tests" };
            TestOutputTracker tracker = new TestOutputTracker(result);
            foreach (string line in run.Error)
            {
                tracker.Error(line);
            }
            foreach (string line in run.Output)
            {
                tracker.Output(line);
            }
            result.ExitCode = run.ExitCode;
            return new DescribedOutcome(result, result.Describe(result.ProjectName));
        })
        .TheTest
        .ShouldPass<DescribedOutcome>((because, outcome) =>
        {
            because.ItsTrue("the report still names the crash, got " + outcome.Line,
                outcome.Line == "x.tests: [FAIL] 52 passed, 0 failed (0.0s) (exit 134; last test: \"" + LastTest
                + "\"; last error: \"Unhandled exception. System.ObjectDisposedException\")");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void LeaveStandardErrorOutOfAPassingRun()
    {
        After.Setup(reg => reg.Set(new TrackedRun(new[] { LastTest, SummaryLine }, new[] { "warning: a deprecated API" }, 0)))
        .When<TrackedRun>("runs a project that passes but writes a warning to standard error", (run, reg) => Track(run))
        .TheTest
        .ShouldPass<DescribedOutcome>((because, outcome) =>
        {
            because.ItsTrue("a passing run's report carries no explanation, got " + outcome.Line,
                outcome.Line == "x.tests: [PASS] 52 passed, 0 failed (0.0s)");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void TurnControlCharactersInQuotedOutputIntoSpaces()
    {
        After.Setup(reg => reg.Set(new TrackedRun(new[] { "Testing \u001b[2Kwhen\ra::error::x passed" }, new string[0], 1)))
        .When<TrackedRun>("runs a project whose last test line holds an escape sequence and a carriage return", (run, reg) => Track(run))
        .TheTest
        .ShouldPass<DescribedOutcome>((because, outcome) =>
        {
            because.ItsTrue("no control character reaches the report line, got " + outcome.Line,
                !outcome.Line.Any(char.IsControl) && outcome.Line.Contains("last test: \"Testing  [2Kwhen a::error::x passed\""));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void ExplainARealProcessThatPassedAndExited3()
    {
        After.Setup(reg => reg.Set(new FixtureRun(RunnerFixture.PassThenExit3)))
        .When<FixtureRun>("runs a real test process that passes its one test and exits 3", (run, reg) => RunFixture(run))
        .TheTest
        .ShouldPass<TestProjectResult>((because, result) =>
        {
            string line = result.Describe("fx");
            because.ItsTrue("the runner read the exit code and the summary, got " + line,
                result.ExitCode == 3 && result.SummarySeen && result.Passed == 1 && result.Failed == 0);
            because.ItsTrue("the report line says why, got " + line,
                line.StartsWith("fx: [FAIL] 1 passed, 0 failed (", StringComparison.Ordinal)
                && line.EndsWith("(exit 3; last test: \"" + RunnerFixture.TestLine + "\")", StringComparison.Ordinal));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void FailARealProcessThatExits0WithoutRunningTests()
    {
        After.Setup(reg => reg.Set(new FixtureRun(RunnerFixture.SilentExit0)))
        .When<FixtureRun>("runs a real test process that prints nothing and exits 0", (run, reg) => RunFixture(run))
        .TheTest
        .ShouldPass<TestProjectResult>((because, result) =>
        {
            string line = result.Describe("fx");
            because.ItsTrue("the runner read a clean exit with no summary, got " + line, result.ExitCode == 0 && !result.SummarySeen);
            because.ItsTrue("and it isn't a pass, got " + line, !result.Success
                && line.StartsWith("fx: [FAIL] 0 passed, 0 failed (", StringComparison.Ordinal)
                && line.EndsWith("(no Test Summary line; no test line printed)", StringComparison.Ordinal));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void ExplainARealProcessThatCrashedMidRun()
    {
        After.Setup(reg => reg.Set(new FixtureRun(RunnerFixture.CrashMidRun)))
        .When<FixtureRun>("runs a real test process that crashes after one test, before the summary", (run, reg) => RunFixture(run))
        .TheTest
        .ShouldPass<TestProjectResult>((because, result) =>
        {
            string line = result.Describe("fx");
            because.ItsTrue("the report names the exit code, the missing summary, the last test and the crash line from stderr, got " + line,
                line.EndsWith("(exit 134; no Test Summary line; last test: \"" + RunnerFixture.TestLine + "\"; last error: \"" + RunnerFixture.CrashLine + "\")", StringComparison.Ordinal));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void ExplainARealProcessThatCrashedAfterItsSummary()
    {
        After.Setup(reg => reg.Set(new FixtureRun(RunnerFixture.CrashAfterSummary)))
        .When<FixtureRun>("runs a real test process that prints its summary and then crashes", (run, reg) => RunFixture(run))
        .TheTest
        .ShouldPass<TestProjectResult>((because, result) =>
        {
            string line = result.Describe("fx");
            because.ItsTrue("the report names the crash from standard error, whichever order the streams arrived in, got " + line,
                result.SummarySeen && line.EndsWith("(exit 134; last test: \"" + RunnerFixture.TestLine + "\"; last error: \"" + RunnerFixture.CrashLine + "\")", StringComparison.Ordinal));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    // Runs this test assembly through the real TestAssemblyRunner as a child process in the given fixture mode. The
    // child inherits the variable; it's restored afterwards.
    private static TestProjectResult RunFixture(FixtureRun run)
    {
        string? before = Environment.GetEnvironmentVariable(RunnerFixture.ModeVariable);
        // The runner echoes the fixture process's output and prints its own report line. Capture both so the fixture's
        // "Test Summary", "Unhandled exception" and "[FAIL]" lines don't land in this suite's output, where a runner
        // reading it could take them for this suite's own.
        TextWriter output = System.Console.Out;
        TextWriter error = System.Console.Error;
        try
        {
            System.Console.SetOut(new StringWriter());
            System.Console.SetError(new StringWriter());
            Environment.SetEnvironmentVariable(RunnerFixture.ModeVariable, run.Mode);
            return new TestAssemblyRunner().Run(typeof(RunnerFixture).Assembly.Location, "ut");
        }
        finally
        {
            Environment.SetEnvironmentVariable(RunnerFixture.ModeVariable, before);
            System.Console.SetOut(output);
            System.Console.SetError(error);
        }
    }

    [UnitTest]
    public void NameTheTestInFlightWhenTheProcessCrashedDuringIt()
    {
        After.Setup(reg => reg.Set(new TrackedRun(
            new[] { "Starting: Bam.Fixture.WidgetShould.Save", "Testing when a Widget saves passed", "Starting: Bam.Fixture.WidgetShould.Load" },
            new[] { "Unhandled exception. System.StackOverflowException" },
            -1073741571)))
        .When<TrackedRun>("runs a project that finishes one test, starts a second and crashes in it", (run, reg) => Track(run))
        .TheTest
        .ShouldPass<DescribedOutcome>((because, outcome) =>
        {
            because.ItsTrue("the second test is in flight, got " + outcome.Result.TestInFlight, outcome.Result.TestInFlight == "Bam.Fixture.WidgetShould.Load");
            because.ItsTrue("the report names it once, without repeating its start line as the last output, got " + outcome.Line,
                outcome.Line == "x.tests: [FAIL] 0 passed, 0 failed (0.0s) (exit -1073741571; no Test Summary line; last test: \"Testing when a Widget saves passed\""
                + "; test in flight: \"Bam.Fixture.WidgetShould.Load\"; last error: \"Unhandled exception. System.StackOverflowException\")");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void LeaveNoTestInFlightOnceItsResultLineCame()
    {
        After.Setup(reg => reg.Set(new TrackedRun(new[] { "Starting: Bam.Fixture.WidgetShould.Save", LastTest, SummaryLine }, new string[0], 3)))
        .When<TrackedRun>("runs a project whose one test starts and passes, then exits 3", (run, reg) => Track(run))
        .TheTest
        .ShouldPass<DescribedOutcome>((because, outcome) =>
        {
            because.ItsTrue("nothing is in flight", outcome.Result.TestInFlight is null);
            because.ItsTrue("the report is unchanged by the start line, got " + outcome.Line,
                outcome.Line == "x.tests: [FAIL] 52 passed, 0 failed (0.0s) (exit 3; last test: \"" + LastTest + "\")");
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void LeaveNoTestInFlightOnceTheSummaryCame()
    {
        // A test that checks by throwing prints no "Testing ..." line; the summary still proves it finished.
        After.Setup(reg => reg.Set(new TrackedRun(new[] { "Starting: Bam.Fixture.WidgetShould.Throws", "PASSED: widget round trip", SummaryLine }, new string[0], 3)))
        .When<TrackedRun>("runs a project whose last test prints no result line, then the summary, then exits 3", (run, reg) => Track(run))
        .TheTest
        .ShouldPass<DescribedOutcome>((because, outcome) =>
        {
            because.ItsTrue("nothing is in flight after the summary, got " + outcome.Result.TestInFlight, outcome.Result.TestInFlight is null);
            because.ItsTrue("the report blames no test, got " + outcome.Line, !outcome.Line.Contains("test in flight"));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void KeepTheLastOutputWhenAFailedCountHidesTheTestInFlight()
    {
        // Failed > 0, exit 0, and output after the summary that ends in a start line: "test in flight" isn't shown, so
        // the last output must be.
        After.Setup(reg => reg.Set(new TrackedRun(new[] { LastTest, SummaryLine.Replace("52 passed, 0 failed", "50 passed, 2 failed"), "Starting: Bam.Fixture.WidgetShould.Cleanup" }, new string[0], 0)))
        .When<TrackedRun>("runs a project with two failed tests that exits 0 and starts another test after the summary", (run, reg) => Track(run))
        .TheTest
        .ShouldPass<DescribedOutcome>((because, outcome) =>
        {
            because.ItsTrue("the report still names the last output, got " + outcome.Line,
                outcome.Line.Contains("last output: \"Starting: Bam.Fixture.WidgetShould.Cleanup\""));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void IgnoreLinesThatOnlyLookLikeAStartLine()
    {
        After.Setup(reg => reg.Set(new TrackedRun(new[]
        {
            "Starting: Bam.Fixture.WidgetShould.Save", LastTest,
            "Starting: the server on port 5000",
            "Starting: Bam.Fixture.WidgetShould.Load now",
            "\tStarting: Bam.Fixture.WidgetShould.Indented",
            "Starting: NoDotHere",
            "Starting: Bam.Fixture.WidgetShould.",
        }, new string[0], 1)))
        .When<TrackedRun>("runs a project whose test prints lines that begin like bam.test's start line but aren't one", (run, reg) => Track(run))
        .TheTest
        .ShouldPass<DescribedOutcome>((because, outcome) =>
        {
            because.ItsTrue("no look-alike is taken for a start line, got " + outcome.Result.TestInFlight, outcome.Result.TestInFlight is null);
            because.ItsTrue("the report names no test in flight, got " + outcome.Line, !outcome.Line.Contains("test in flight"));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    [UnitTest]
    public void NameTheTestInFlightInARealProcessThatCrashedDuringIt()
    {
        After.Setup(reg => reg.Set(new FixtureRun(RunnerFixture.CrashInTest)))
        .When<FixtureRun>("runs a real test process that finishes one test and crashes in the second", (run, reg) => RunFixture(run))
        .TheTest
        .ShouldPass<TestProjectResult>((because, result) =>
        {
            string line = result.Describe("fx");
            because.ItsTrue("the runner tracked the second test as in flight, got " + result.TestInFlight, result.TestInFlight == RunnerFixture.InFlightTest);
            because.ItsTrue("the report line names it, got " + line,
                line.EndsWith("(exit 134; no Test Summary line; last test: \"" + RunnerFixture.TestLine + "\"; test in flight: \""
                    + RunnerFixture.InFlightTest + "\"; last error: \"" + RunnerFixture.CrashLine + "\")", StringComparison.Ordinal));
        })
        .SoBeHappy()
        .UnlessItFailed();
    }

    private static DescribedOutcome Track(TrackedRun run)
    {
        TestProjectResult result = new TestProjectResult { ProjectName = "x.tests" };
        TestOutputTracker tracker = new TestOutputTracker(result);
        foreach (string line in run.Output)
        {
            tracker.Output(line);
        }
        foreach (string line in run.Error)
        {
            tracker.Error(line);
        }
        result.ExitCode = run.ExitCode;
        return new DescribedOutcome(result, result.Describe(result.ProjectName));
    }

    private sealed record FixtureRun(string Mode);

    private sealed record TrackedRun(string[] Output, string[] Error, int ExitCode);

    private sealed record DescribedOutcome(TestProjectResult Result, string Line);

    private sealed record PairOutcome(DescribedOutcome Passed, DescribedOutcome Failed);

    private sealed record SilentOutcome(DescribedOutcome Silent, DescribedOutcome TestLineOnly);
}
