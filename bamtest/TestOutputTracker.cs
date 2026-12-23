using System;
using System.Text.RegularExpressions;

namespace BamTest
{
    /// <summary>
    /// Reads a test process's output as it streams and records what bamtest reports about the run: the counts from the
    /// "Test Summary" line, whether that line was seen, the last test line, and the last line of any output
    /// (bamtest#13). One instance per process. Output and error lines arrive on different threads, so every member locks.
    /// </summary>
    public class TestOutputTracker
    {
        private static readonly Regex SummaryRegex = new Regex(
            @"Test Summary:\s*(\d+)\s*passed,\s*(\d+)\s*failed",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // bam.test prints "Testing when a <type> <description> passed" (or failed) as each unit test ends.
        private const string TestLinePrefix = "Testing ";

        private readonly object _sync = new object();
        private readonly TestProjectResult _result;

        public TestOutputTracker(TestProjectResult result)
        {
            _result = result ?? throw new ArgumentNullException(nameof(result));
        }

        /// <summary>
        /// Records one line of the process's standard output.
        /// </summary>
        public void Output(string? line)
        {
            if (line is null)
            {
                return;
            }
            lock (_sync)
            {
                Remember(line);
                Match match = SummaryRegex.Match(line);
                if (match.Success)
                {
                    _result.Passed = int.Parse(match.Groups[1].Value);
                    _result.Failed = int.Parse(match.Groups[2].Value);
                    _result.SummarySeen = true;
                }
                string trimmed = Strip(line);
                if (trimmed.StartsWith(TestLinePrefix, StringComparison.Ordinal))
                {
                    _result.LastTestLine = trimmed;
                }
            }
        }

        /// <summary>
        /// Records one line of the process's standard error. Only the last-output-line record uses it: a crash usually
        /// ends on standard error.
        /// </summary>
        public void Error(string? line)
        {
            if (line is null)
            {
                return;
            }
            lock (_sync)
            {
                Remember(line);
            }
        }

        private void Remember(string line)
        {
            string trimmed = Strip(line);
            if (trimmed.Length > 0)
            {
                _result.LastOutputLine = trimmed;
            }
        }

        // bam.test's logger prefixes a line with "[Time(...)]Thread=...~~"; keep what follows the last "~~".
        private static string Strip(string line)
        {
            int marker = line.LastIndexOf("~~", StringComparison.Ordinal);
            string text = marker >= 0 ? line.Substring(marker + 2) : line;
            return text.Trim();
        }
    }
}
