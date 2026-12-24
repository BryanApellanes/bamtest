using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Bam.Console;
using Bam.Logging;
using Bam.Test;

namespace BamTest
{
    /// <summary>
    /// Custom ITestSwitchExecutor that runs tests across multiple projects out-of-process,
    /// rather than running tests in the current assembly.
    /// </summary>
    public class BamTestSwitchExecutor : ITestSwitchExecutor
    {
        public bool ExecuteTestSwitches(Assembly assembly, ILogger logger, IParsedArguments arguments)
        {
            CoverageOptions? coverage = CoverageOptions.FromArguments(arguments);
            if (coverage != null && !CoverageOptions.IsToolInstalled())
            {
                logger.Error("{0} is not installed. Install with: dotnet tool install --global {0}", CoverageOptions.ToolName, CoverageOptions.ToolName);
                BamConsoleContext.Exit(1);
            }

            bool executed = false;
            bool failed = false;
            List<TestProjectResult> results = new List<TestProjectResult>();
            string? mergedCoverage = null;
            string? slnPath = null;
            string? dirPath = null;
            string? assemblyDir = null;
            string[] testSwitches = { "ut", "spec", "it" };

            foreach (string sw in testSwitches)
            {
                if (arguments.Contains(sw))
                {
                    BamTestRunner runner = new BamTestRunner();

                    slnPath = null;
                    dirPath = null;
                    assemblyDir = null;

                    if (arguments.Contains("sln", out string? slnVal))
                    {
                        slnPath = slnVal;
                    }
                    if (arguments.Contains("dir", out string? dirVal))
                    {
                        dirPath = dirVal;
                    }
                    if (arguments.Contains("assemblyDir", out string? asmVal))
                    {
                        assemblyDir = asmVal;
                    }

                    BamTestSummary summary = runner.RunAll(sw, slnPath, dirPath, assemblyDir, coverage);
                    executed = true;
                    results.AddRange(summary.Results);
                    mergedCoverage = summary.MergedCoverageOutputPath ?? mergedCoverage;

                    if (!summary.AllPassed)
                    {
                        // As before, a failing switch stops the run: later switches don't run.
                        failed = true;
                        break;
                    }
                }
            }

            if (executed && arguments.Contains("record", out string? recordValue))
            {
                WriteRecord(results, mergedCoverage, recordValue, TestRunIdentity.IdentityDirectory(slnPath, dirPath, assemblyDir, Environment.CurrentDirectory), arguments, logger);
            }

            if (failed)
            {
                BamConsoleContext.Exit(1);
            }

            return executed;
        }

        /// <summary>
        /// Writes the run's <c>bam-test-run/1</c> record (bamtest#10), naming the repository and commit found by git in
        /// <paramref name="identityDirectory"/> (the tested code's location) unless the <c>--record-*</c> values say otherwise. A record that can't be written is reported but
        /// doesn't change the run's result: the tests themselves already passed or failed.
        /// </summary>
        private static void WriteRecord(List<TestProjectResult> results, string? mergedCoverage, string? recordValue, string identityDirectory, IParsedArguments arguments, ILogger logger)
        {
            try
            {
                string path = JsonTestRunWriter.ResolvePath(recordValue);
                arguments.Contains("record-repo", out string? repo);
                arguments.Contains("record-commit", out string? commit);
                arguments.Contains("record-framework-commit", out string? frameworkCommit);
                TestRunIdentity identity = TestRunIdentity.Resolve(identityDirectory, repo, commit, frameworkCommit);
                TestRunRecord record = JsonTestRunWriter.Build(results, identity, DateTimeOffset.UtcNow, Path.GetDirectoryName(path)!, mergedCoverage);
                new JsonTestRunWriter().WriteAsync(record, path).GetAwaiter().GetResult();
                System.Console.WriteLine($"Test run record: {path} for {identity.Describe()}");
            }
            catch (Exception ex)
            {
                logger.Error("Couldn't write the test run record: {0}", ex.Message);
            }
        }
    }
}
