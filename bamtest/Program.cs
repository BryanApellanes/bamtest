using Bam.Console;
using BamTest;

namespace Bam.Application
{
    class Program
    {
        static void Main(string[] args)
        {
            BamConsoleContext.Current.AddValidArgument("sln", description: "Path to solution file for test project discovery.");
            BamConsoleContext.Current.AddValidArgument("dir", description: "Directory to scan for *.tests.csproj files.");
            BamConsoleContext.Current.AddValidArgument("assemblyDir", false, true, description: "Directory to scan for pre-built *tests.dll assemblies.");
            BamConsoleContext.Current.AddValidArgument("record", true, description: "Write a bam-test-run/1 JSON record of the run (bamtest#10): a file path, a directory, or nothing for ./bam-test-run.json.", valueExample: "test-status/bam-test-run.json");
            BamConsoleContext.Current.AddValidArgument("record-repo", false, description: "The repository the record names, as owner/name. Defaults to the origin remote.", valueExample: "BryanApellanes/bamtk");
            BamConsoleContext.Current.AddValidArgument("record-commit", false, description: "The commit the record names. Defaults to git rev-parse HEAD.");
            BamConsoleContext.Current.AddValidArgument("record-framework-commit", false, description: "The bamtk commit the record names. Defaults to the .bam/submodules/bamtk gitlink, if any.");

            // Override the default TestSwitchExecutor (from bam.test) with one that
            // runs tests across multiple projects out-of-process.
            BamConsoleContext.Current.ServiceRegistry.Set<ITestSwitchExecutor>(new BamTestSwitchExecutor());

            BamConsoleContext.Current.Main(args);
        }
    }
}
