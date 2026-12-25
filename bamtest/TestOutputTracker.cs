using System;
using System.Globalization;
using System.Text.RegularExpressions;
using Bam.Test;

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
            @"Test Summary:\s*(\d+)\s*passed,\s*(\d+)\s*failed(?:,\s*(\d+)\s*skipped)?",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // bam.test prints "Testing when a <type> <description> passed" (or failed) as each unit test ends.
        private const string TestLinePrefix = "Testing ";

        // bam.test prints "Starting: <Type>.<Method>" before each unit test runs (TestStartLine, bam.test#32). Only that
        // exact shape counts: a dotted name ending in a method name, with nothing after it, so a test's own output that
        // happens to begin "Starting: " isn't taken for one (bamtest#13).
        private static readonly Regex StartLineRegex = new Regex(
            @"^" + Regex.Escape(TestStartLine.Prefix) + @"(?<name>[\p{L}_][\p{L}\p{N}_.+`]*\.[\p{L}_][\p{L}\p{N}_]*)$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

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
                    _result.Skipped = match.Groups[3].Success
                        && int.TryParse(match.Groups[3].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int skipped) ? skipped : 0;
                    _result.SummarySeen = true;
                    _result.OutputAfterSummary = false;
                    // Every test has finished once the counts print, including one that reports by throwing and so never
                    // prints a "Testing ..." line.
                    _result.TestInFlight = null;
                    _result.LastOutputLine = Strip(line);
                    return;
                }
                Remember(line);
                TestRunFailure? failure = ParseFailure(line, _result.ProjectName, _result.Kind);
                if (failure is not null)
                {
                    _result.Failures.Add(failure);
                }
                string trimmed = Strip(line);
                if (trimmed.StartsWith(TestLinePrefix, StringComparison.Ordinal))
                {
                    _result.LastTestLine = trimmed;
                    // The test that started has reported its result, so nothing is in flight. Any "Testing " line clears
                    // it, including a test's own output that begins that way: a look-alike can only make bamtest report
                    // nothing in flight, never blame the wrong test.
                    _result.TestInFlight = null;
                    return;
                }
                // Matched against the line as printed: bam.test writes it flush left, so an indented look-alike in a test's
                // own output doesn't count.
                Match start = StartLineRegex.Match(line.TrimEnd());
                if (start.Success)
                {
                    _result.TestInFlight = start.Groups["name"].Value;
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

        /// <summary>
        /// Reads one of bam.test's <c>Failed: &lt;Type&gt;.&lt;Method&gt;: &lt;ExceptionType&gt;: &lt;message&gt;</c> lines
        /// (<see cref="FailedTest.SummaryLine"/>) into a failure, or returns null for any other line. The prefix must start
        /// the line: an assertion's text that merely quotes such a line is indented and is not a failure. The test name runs
        /// to the first <c>": "</c>, which a <see cref="TestNames"/> name never contains; the rest is the message.
        /// </summary>
        /// <param name="line">A line of the process's standard output.</param>
        /// <param name="project">The project the process is running.</param>
        /// <param name="kind">The kind of tests the process is running.</param>
        /// <returns>The failure, or null.</returns>
        public static TestRunFailure? ParseFailure(string line, string project, TestRunKind kind)
        {
            if (line is null || !line.StartsWith(FailedTest.SummaryPrefix, StringComparison.Ordinal))
            {
                return null;
            }
            string rest = line.Substring(FailedTest.SummaryPrefix.Length).TrimEnd();
            int separator = rest.IndexOf(": ", StringComparison.Ordinal);
            string test = separator < 0 ? rest : rest.Substring(0, separator);
            string message = separator < 0 ? string.Empty : rest.Substring(separator + 2);
            if (test.Length == 0)
            {
                return null;
            }
            return new TestRunFailure { Project = project, Kind = kind, Test = test, Message = message };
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
