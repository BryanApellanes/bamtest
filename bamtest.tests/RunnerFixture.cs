namespace Bam.Test.Runner.Tests;

/// <summary>
/// A stand-in test process for bamtest#13's real-runner cases: when <see cref="ModeVariable"/> is set, bamtest.tests
/// prints what a misbehaving bam.test process prints and exits with the given code, without running any tests.
/// </summary>
public static class RunnerFixture
{
    public const string ModeVariable = "BAMTEST_RUNNER_FIXTURE";

    public const string PassThenExit3 = "pass-exit-3";
    public const string CrashMidRun = "crash-mid-run";
    public const string CrashAfterSummary = "crash-after-summary";

    public const string TestLine = "Testing when a RunnerFixture runs its one test passed";
    public const string CrashLine = "Unhandled exception. System.InvalidOperationException: fixture crash";
    public const string SummaryLine = "Test Summary: 1 passed, 0 failed, 0 skipped";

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
            default:
                System.Console.Error.WriteLine("unknown fixture mode " + mode);
                return 2;
        }
    }
}
