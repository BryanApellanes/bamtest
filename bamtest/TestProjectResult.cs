using System;
using System.Collections.Generic;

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
        public TimeSpan Duration { get; set; }
        public string? CoverageOutputPath { get; set; }
        public bool Success => ExitCode == 0 && Failed == 0;

        /// <summary>
        /// True once the process printed bam.test's "Test Summary" line. A run that crashed or hung never prints it.
        /// </summary>
        public bool SummarySeen { get; set; }

        /// <summary>
        /// The last "Testing ..." line the process printed (bam.test prints one as each unit test ends), or null.
        /// </summary>
        public string? LastTestLine { get; set; }

        /// <summary>
        /// The last non-empty line on standard output or standard error, or null.
        /// </summary>
        public string? LastOutputLine { get; set; }

        /// <summary>
        /// Why a failed result failed, for the report line (bamtest#13), or null when the result passed or its failed
        /// count already says why. A FAIL with 0 failed tests names the exit code, whether the "Test Summary" line was
        /// seen, the last test line, and, when the summary never came, the last line of output.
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
                    parts.Add($"exit {ExitCode}");
                }
                if (!SummarySeen)
                {
                    parts.Add("no Test Summary line");
                }
                if (Failed == 0)
                {
                    parts.Add(LastTestLine is null ? "no test line printed" : $"last test: {Quote(LastTestLine)}");
                }
                if (!SummarySeen && LastOutputLine is not null && LastOutputLine != LastTestLine)
                {
                    parts.Add($"last output: {Quote(LastOutputLine)}");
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
            string line = $"{name}: [{status}] {Passed} passed, {Failed} failed ({Duration.TotalSeconds:F1}s)";
            string? why = Explanation;
            return why is null ? line : $"{line} ({why})";
        }

        private static string Quote(string text)
        {
            string shown = text.Length <= MaxQuotedLength ? text : text.Substring(0, MaxQuotedLength) + "...";
            return "\"" + shown + "\"";
        }
    }
}
