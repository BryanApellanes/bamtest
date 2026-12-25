using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Bam.Test;

namespace BamTest
{
    public class TestProjectResult
    {
        private const int MaxQuotedLength = 200;

        public string ProjectPath { get; set; } = string.Empty;
        public string ProjectName { get; set; } = string.Empty;
        public int ExitCode { get; set; }
        public int Passed { get; set; }
        public int Failed { get; set; }

        /// <summary>
        /// How many tests bam.test's "Test Summary" line reported skipped (bamtest#10).
        /// </summary>
        public int Skipped { get; set; }

        /// <summary>
        /// Which kind of tests this result ran, from the test switch (bamtest#10).
        /// </summary>
        public TestRunKind Kind { get; set; }

        /// <summary>
        /// Each failing test the process reported on a <c>Failed: </c> line (<see cref="FailedTest.SummaryLine"/>), in the
        /// order it reported them (bamtest#10).
        /// </summary>
        public List<TestRunFailure> Failures { get; set; } = new List<TestRunFailure>();
        public TimeSpan Duration { get; set; }
        public string? CoverageOutputPath { get; set; }
        /// <summary>
        /// True when the process exited 0, reported no failed test, and printed bam.test's "Test Summary" line. bam.test
        /// prints that line for every switch it runs, even one that finds no tests, so a process that exits 0 without it
        /// never got as far as reporting (a switch it didn't run, a Main that returned early) and fails (bamtest#15). A run
        /// that prints a "0 passed, 0 failed" summary still passes; refusing those is bam.test#13's question.
        /// </summary>
        public bool Success => ExitCode == 0 && Failed == 0 && SummarySeen;

        /// <summary>
        /// True once the process printed bam.test's "Test Summary" line. A run that crashed or hung never prints it.
        /// </summary>
        public bool SummarySeen { get; set; }

        /// <summary>
        /// The last "Testing ..." line the process printed (bam.test prints one as each unit test ends), or null.
        /// </summary>
        public string? LastTestLine { get; set; }

        /// <summary>
        /// The test that printed bam.test's <c>Starting: &lt;Type&gt;.&lt;Method&gt;</c> line and hasn't yet printed its
        /// "Testing ..." result line, or null (bamtest#13). When the process crashes or hangs, this names the test that
        /// was running. Strictly it's the last test started: a test that checks by throwing prints no result line, so it
        /// stays here until the next start line or the "Test Summary" line, which clears it.
        /// </summary>
        public string? TestInFlight { get; set; }

        /// <summary>
        /// The last non-empty line on standard output, or null.
        /// </summary>
        public string? LastOutputLine { get; set; }

        /// <summary>
        /// The last non-empty line on standard error, or null. A crash's "Unhandled exception" line usually lands here.
        /// It's kept apart from <see cref="LastOutputLine"/> because the two streams' relative order isn't reliable.
        /// </summary>
        public string? LastErrorLine { get; set; }

        /// <summary>
        /// True when a non-empty standard output line came after the "Test Summary" line: the process went on (and
        /// perhaps crashed or hung) after reporting, so the summary isn't the last word.
        /// </summary>
        public bool OutputAfterSummary { get; set; }

        /// <summary>
        /// Why a failed result failed, for the report line (bamtest#13), or null when the result passed or its failed
        /// count already says why. A FAIL with 0 failed tests names the exit code, whether the "Test Summary" line was
        /// seen, the last test line, the test still in flight (started but with no result line), the last line of
        /// standard output when the summary never came or more output followed it, and, for a non-zero exit, the last
        /// line of standard error.
        /// </summary>
        public string? Explanation
        {
            get
            {
                if (Success || (Failed > 0 && ExitCode != 0 && SummarySeen))
                {
                    return null;
                }
                List<string> parts = new List<string>();
                if (ExitCode != 0)
                {
                    parts.Add("exit " + ExitCode.ToString(CultureInfo.InvariantCulture));
                }
                if (!SummarySeen)
                {
                    parts.Add("no Test Summary line");
                }
                if (Failed == 0)
                {
                    parts.Add(LastTestLine is null ? "no test line printed" : $"last test: {Quote(LastTestLine)}");
                    if (TestInFlight is not null)
                    {
                        parts.Add($"test in flight: {Quote(TestInFlight)}");
                    }
                }
                // The last output is left out when it only repeats the in-flight test's start line, and only when that
                // test is shown above (Failed == 0).
                if ((!SummarySeen || OutputAfterSummary) && LastOutputLine is not null && LastOutputLine != LastTestLine
                    && !(Failed == 0 && TestInFlight is not null && LastOutputLine == TestStartLine.Prefix + TestInFlight))
                {
                    parts.Add($"last output: {Quote(LastOutputLine)}");
                }
                if (ExitCode != 0 && LastErrorLine is not null)
                {
                    parts.Add($"last error: {Quote(LastErrorLine)}");
                }
                return parts.Count == 0 ? null : string.Join("; ", parts);
            }
        }

        /// <summary>
        /// The report line bamtest prints for this result, without the surrounding dashes.
        /// </summary>
        public string Describe(string name)
        {
            string status = Success ? "PASS" : "FAIL";
            string line = FormattableString.Invariant($"{name}: [{status}] {Passed} passed, {Failed} failed ({Duration.TotalSeconds:F1}s)");
            string? why = Explanation;
            return why is null ? line : $"{line} ({why})";
        }

        // Quoted output is the test process's text: control characters (escape sequences, carriage returns) become spaces
        // so a quoted line can't redraw or split the report line.
        private static string Quote(string text)
        {
            StringBuilder clean = new StringBuilder(text.Length);
            foreach (char c in text)
            {
                clean.Append(char.IsControl(c) ? ' ' : c);
            }
            string plain = clean.ToString();
            string shown = plain.Length <= MaxQuotedLength ? plain : plain.Substring(0, MaxQuotedLength) + "...";
            return "\"" + shown + "\"";
        }
    }
}
