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
                + "\"; last output: \"Unhandled exception. System.StackOverflowException\")");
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

    private sealed record TrackedRun(string[] Output, string[] Error, int ExitCode);

    private sealed record DescribedOutcome(TestProjectResult Result, string Line);

    private sealed record PairOutcome(DescribedOutcome Passed, DescribedOutcome Failed);
}
