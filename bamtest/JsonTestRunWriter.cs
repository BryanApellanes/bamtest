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
        /// is copied into an image.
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
                .Select(p => RelativePath(recordDirectory, p!))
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
                    Explanation = r.Explanation
                }).ToList(),
                Failures = list.SelectMany(r => r.Failures).ToList(),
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
        /// text goes to a temporary file beside it first and is then moved into place, so a reader never sees half a record.
        /// </summary>
        /// <param name="run">The record.</param>
        /// <param name="path">The file to write.</param>
        public async Task WriteAsync(TestRunRecord run, string path)
        {
            string fullPath = Path.GetFullPath(path);
            string directory = Path.GetDirectoryName(fullPath)!;
            Directory.CreateDirectory(directory);
            string temporary = fullPath + ".tmp";
            await File.WriteAllTextAsync(temporary, Serialize(run), new UTF8Encoding(false));
            File.Move(temporary, fullPath, true);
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

        private static string RelativePath(string directory, string path)
        {
            string relative = Path.GetRelativePath(Path.GetFullPath(directory), Path.GetFullPath(path));
            return relative.Replace('\\', '/');
        }
    }
}
