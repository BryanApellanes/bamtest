using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Bam.Test;

namespace BamTest
{
    /// <summary>
    /// Writes a bamtest run as a <c>bam-test-run/1</c> JSON record (<see cref="TestRunRecord"/>) beside the console
    /// summary and the coverage files (bamtest#10). An admin page's test status section reads the record from inside the
    /// deployed image (threeheadz-tracker#69).
    /// </summary>
    public class JsonTestRunWriter
    {
        /// <summary>
        /// The record's file name when <c>--record</c> names a directory or nothing.
        /// </summary>
        public const string DefaultFileName = "bam-test-run.json";

        /// <summary>
        /// The serializer settings every record is written with: indented, with <c>\n</c> line endings on every platform so
        /// a record is byte-for-byte the same wherever it was written. Property names are the record's own (PascalCase);
        /// <see cref="TestRunKind"/> writes itself as its name.
        /// </summary>
        public static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            WriteIndented = true,
            NewLine = "\n"
        };

        /// <summary>
        /// Builds the record for a run: one <see cref="TestProjectRun"/> per result in order, every result's failures in
        /// order, and the coverage files (each result's, then the merged report) as paths relative to
        /// <paramref name="recordDirectory"/> with <c>/</c> separators, so the record still points at them once the folder
        /// is copied into an image. A coverage file outside the record's directory (or on another drive) is recorded by its
        /// bare file name, with a warning: tracker#69 Q7 copies the coverage next to the record, and a record never carries
        /// a <c>..</c> or absolute build-host path. Failure names, messages and explanations pass through
        /// <see cref="FailureTextRedactor"/>.
        /// </summary>
        /// <param name="results">The run's results, across every test switch it ran.</param>
        /// <param name="identity">What was tested.</param>
        /// <param name="completedAt">When the run finished.</param>
        /// <param name="recordDirectory">The directory the record is written to.</param>
        /// <param name="mergedCoveragePath">The merged coverage report, or null.</param>
        /// <returns>The record.</returns>
        public static TestRunRecord Build(IEnumerable<TestProjectResult> results, TestRunIdentity identity, DateTimeOffset completedAt, string recordDirectory, string? mergedCoveragePath = null)
        {
            List<TestProjectResult> list = results.ToList();
            List<string> coverage = list
                .Select(r => r.CoverageOutputPath)
                .Append(mergedCoveragePath)
                .Where(p => !string.IsNullOrEmpty(p))
                .Select(p => CoveragePath(recordDirectory, p!))
                .Distinct(StringComparer.Ordinal)
                .ToList();

            return new TestRunRecord
            {
                Repo = identity.Repo,
                Commit = identity.Commit,
                FrameworkCommit = identity.FrameworkCommit,
                CompletedAt = completedAt,
                Projects = list.Select(r => new TestProjectRun
                {
                    Name = r.ProjectName,
                    Kind = r.Kind,
                    Passed = r.Passed,
                    Failed = r.Failed,
                    Skipped = r.Skipped,
                    ExitCode = r.ExitCode,
                    DurationMilliseconds = (long)r.Duration.TotalMilliseconds,
                    Explanation = FailureTextRedactor.Redact(r.Explanation),
                    // A no-summary exit 0 has clean counts but didn't pass (bam.test#36, bamtest#21).
                    Succeeded = r.Success
                }).ToList(),
                Failures = list.SelectMany(r => r.Failures).Select(f => f with { Test = FailureTextRedactor.Redact(f.Test) ?? string.Empty, Message = FailureTextRedactor.Redact(f.Message) ?? string.Empty }).ToList(),
                Coverage = coverage
            };
        }

        /// <summary>
        /// The record as JSON text, ending in a newline.
        /// </summary>
        /// <param name="run">The record.</param>
        /// <returns>The JSON.</returns>
        public string Serialize(TestRunRecord run)
        {
            return JsonSerializer.Serialize(run, Options) + "\n";
        }

        /// <summary>
        /// Writes the record to <paramref name="path"/> as UTF-8 without a byte-order mark, creating its directory. The
        /// text goes to a uniquely named temporary file beside it first and is then moved into place, so a reader never sees
        /// half a record and two runs never share a temporary file; the temporary file is removed if the write fails.
        /// </summary>
        /// <param name="run">The record.</param>
        /// <param name="path">The file to write.</param>
        public async Task WriteAsync(TestRunRecord run, string path)
        {
            string fullPath = Path.GetFullPath(path);
            string directory = Path.GetDirectoryName(fullPath)!;
            Directory.CreateDirectory(directory);
            string temporary = Path.Combine(directory, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
            try
            {
                await File.WriteAllTextAsync(temporary, Serialize(run), new UTF8Encoding(false));
                File.Move(temporary, fullPath, true);
            }
            finally
            {
                if (File.Exists(temporary))
                {
                    File.Delete(temporary);
                }
            }
        }

        /// <summary>
        /// Where the record goes for a <c>--record</c> value: the default file name in the current directory when the value
        /// is empty, the default file name inside it when the value is an existing directory or ends in a separator, and
        /// the value itself otherwise.
        /// </summary>
        /// <param name="recordArgument">The <c>--record</c> value, or null.</param>
        /// <returns>The record's full path.</returns>
        public static string ResolvePath(string? recordArgument)
        {
            string value = (recordArgument ?? string.Empty).Trim();
            if (value.Length == 0 || value.Equals("true", StringComparison.OrdinalIgnoreCase))
            {
                return Path.GetFullPath(DefaultFileName);
            }
            if (Directory.Exists(value) || value.EndsWith('/') || value.EndsWith('\\'))
            {
                return Path.GetFullPath(Path.Combine(value, DefaultFileName));
            }
            return Path.GetFullPath(value);
        }

        /// <summary>
        /// The path a record lists for a coverage file: relative to the record's directory with <c>/</c> separators when
        /// the file is inside it, else the bare file name (with a warning on standard error).
        /// </summary>
        /// <param name="directory">The record's directory.</param>
        /// <param name="path">The coverage file.</param>
        /// <returns>The listed path.</returns>
        public static string CoveragePath(string directory, string path)
        {
            string relative = Path.GetRelativePath(Path.GetFullPath(directory), Path.GetFullPath(path)).Replace('\\', '/');
            if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith("../", StringComparison.Ordinal))
            {
                string name = Path.GetFileName(path);
                System.Console.Error.WriteLine($"Test run record: coverage file {path} is outside the record's directory; listing it as {name}. Copy it next to the record.");
                return name;
            }
            return relative;
        }
    }
}
