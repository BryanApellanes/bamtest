using Bam.Console;

namespace Bam.Test.Runner.Tests
{
    class Program
    {
        static void Main(string[] args)
        {
            // Run as a misbehaving test process for TestProjectResultShould's real-runner cases (bamtest#13).
            string? mode = Environment.GetEnvironmentVariable(RunnerFixture.ModeVariable);
            if (!string.IsNullOrEmpty(mode))
            {
                Environment.Exit(RunnerFixture.Run(mode));
            }
            BamConsoleContext.StaticMain(args);
        }
    }
}
