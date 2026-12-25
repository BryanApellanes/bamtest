namespace Bam.Test.Runner.Tests;

/// <summary>
/// A stand-in test process for bamtest#13's real-runner cases: when <see cref="ModeVariable"/> is set, bamtest.tests
/// prints what a misbehaving (or failing, bamtest#10) bam.test process prints and exits with the given code, without running any tests.
/// </summary>
public static class RunnerFixture
{
    public const string ModeVariable = "BAMTEST_RUNNER_FIXTURE";

    public const string PassThenExit3 = "pass-exit-3";
    public const string CrashMidRun = "crash-mid-run";
    public const string CrashAfterSummary = "crash-after-summary";
    public const string FailOne = "fail-one";
    public const string SilentExit0 = "silent-exit-0";
    public const string CrashInTest = "crash-in-test";

    public const string TestLine = "Testing when a RunnerFixture runs its one test passed";
    public const string CrashLine = "Unhandled exception. System.InvalidOperationException: fixture crash";
    public const string SummaryLine = "Test Summary: 1 passed, 0 failed, 0 skipped";
    public const string FailedLine = "Failed: Bam.Fixture.WidgetShould.ParseAName: System.InvalidOperationException: expected Widget but was null";
    public const string QuotedFailedLine = "\tand the line is named (Failed: Bam.Fixture.Other.Quoted: System.Exception: only quoted)";
    public const string FailOneSummaryLine = "Test Summary: 1 passed, 1 failed, 2 skipped";
    public const string FirstStartLine = "Starting: Bam.Fixture.RunnerFixtureShould.RunItsOneTest";
    public const string InFlightTest = "Bam.Fixture.RunnerFixtureShould.CrashInTheSecond";

    public static int Run(string mode)
    {
        switch (mode)
        {
            case PassThenExit3:
                System.Console.Out.WriteLine(TestLine);
                System.Console.Out.WriteLine(SummaryLine);
                return 3;
            case CrashMidRun:
                System.Console.Out.WriteLine(TestLine);
                System.Console.Error.WriteLine(CrashLine);
                return 134;
            case CrashAfterSummary:
                System.Console.Out.WriteLine(TestLine);
                System.Console.Out.WriteLine(SummaryLine);
                System.Console.Error.WriteLine(CrashLine);
                return 134;
            case FailOne:
                System.Console.Out.WriteLine(TestLine);
                System.Console.Out.WriteLine(QuotedFailedLine);
                // bam.test prints the summary first, then one Failed: line per failure (TestSwitchExecutor.LogSummary).
                System.Console.Out.WriteLine(FailOneSummaryLine);
                System.Console.Out.WriteLine(FailedLine);
                return 1;
            case CrashInTest:
                // bam.test's start line before each test (bam.test#32): the first test finishes, the second crashes.
                System.Console.Out.WriteLine(FirstStartLine);
                System.Console.Out.WriteLine(TestLine);
                System.Console.Out.WriteLine("Starting: " + InFlightTest);
                System.Console.Error.WriteLine(CrashLine);
                return 134;
            case SilentExit0:
                // A process whose tests never ran: no test line, no summary, and a clean exit (bamtest#15).
                return 0;
            default:
                System.Console.Error.WriteLine("unknown fixture mode " + mode);
                return 2;
        }
    }
}
