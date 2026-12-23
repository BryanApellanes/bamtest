using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace BamTest
{
    /// <summary>
    /// Reads a test process's output as it streams and records what bamtest reports about the run: the counts from the
    /// "Test Summary" line, whether that line was seen, the last test line, the last line of standard output and the
    /// last line of standard error (bamtest#13). The two streams are kept apart because their relative order isn't
    /// reliable: they're read on different threads, so a crash written to standard error can arrive before the
    /// standard output lines printed ahead of it. One instance per process. Output and error lines arrive on different threads, so every member locks.
    /// The runners read the result without the lock, after <c>Process.WaitForExit()</c> with no timeout: that overload
    /// returns only once both redirected streams have reached end of file and their handlers have run. A timeout would
    /// break that, so a runner that adds one must read the result under this tracker's lock.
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
                Match match = SummaryRegex.Match(line);
                // A count too large for an int is left as it was rather than thrown from the output handler.
                if (match.Success
                    && int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int passed)
                    && int.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int failed))
                {
                    _result.Passed = passed;
                    _result.Failed = failed;
                    _result.SummarySeen = true;
                    _result.OutputAfterSummary = false;
                    _result.LastOutputLine = Strip(line);
                    return;
                }
                Remember(line);
                string trimmed = Strip(line);
                if (trimmed.StartsWith(TestLinePrefix, StringComparison.Ordinal))
                {
                    _result.LastTestLine = trimmed;
                }
            }
        }

        /// <summary>
        /// Records one line of the process's standard error, where a crash usually ends up. It's kept as the last error
        /// line, apart from standard output: its order against standard output isn't reliable.
        /// </summary>
        public void Error(string? line)
        {
            if (line is null)
            {
                return;
            }
            lock (_sync)
            {
                string trimmed = Strip(line);
                if (trimmed.Length > 0)
                {
                    _result.LastErrorLine = trimmed;
                }
            }
        }

        private void Remember(string line)
        {
            string trimmed = Strip(line);
            if (trimmed.Length > 0)
            {
                _result.LastOutputLine = trimmed;
                if (_result.SummarySeen)
                {
                    _result.OutputAfterSummary = true;
                }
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
